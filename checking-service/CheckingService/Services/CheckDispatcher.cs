using CheckingService.Data;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CheckingService.Services;

/// <summary>Назначение проверок свободным членам жюри.</summary>
public interface ICheckDispatcher
{
    Task Dispatch();
}

public class CheckDispatcher(AppDbContext db) : ICheckDispatcher
{
    public async Task Dispatch()
    {
        // Конкурирующие диспетчеры пересчитывают очередь после кратких уникальных/serialization conflicts.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await DispatchOnce();
                return;
            }
            catch (Exception ex) when (attempt < 4 && IsRetryableDatabaseConflict(ex))
            {
                await Task.Delay(20 * (attempt + 1));
            }
        }
    }

    private async Task DispatchOnce()
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
        var judges = await db.Judges.AsNoTracking().Where(j => j.IsAvailable).OrderBy(j => j.Id)
            .Select(j => new { j.Id, j.Role }).ToListAsync();
        var busy = (await db.CheckRequests.AsNoTracking().Where(c => c.JudgeId != null &&
            (c.Status == CheckStatus.Assigned || c.Status == CheckStatus.Accepted || c.Status == CheckStatus.Escalated))
            .Select(c => c.JudgeId!.Value).ToListAsync()).ToHashSet();
        var waiting = await db.CheckRequests.AsNoTracking().Where(c => c.Status == CheckStatus.Queued ||
            (c.Status == CheckStatus.Escalated && c.JudgeId == null))
            .OrderBy(c => c.Status == CheckStatus.Escalated ? 0 : 1).ThenBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Status }).ToListAsync();

        foreach (var work in waiting)
        {
            var role = work.Status == CheckStatus.Escalated ? JudgeRole.SeniorJudge : JudgeRole.Judge;
            foreach (var candidate in judges.Where(j => j.Role == role && !busy.Contains(j.Id)))
            {
                // Синхронизируем назначение и изменение доступности через короткую блокировку выбранного судьи.
                var judge = await db.LockJudge(candidate.Id);
                if (judge == null || !judge.IsAvailable || judge.Role != role)
                {
                    busy.Add(candidate.Id);
                    continue;
                }
                if (await db.CheckRequests.AsNoTracking().AnyAsync(c => c.JudgeId == judge.Id &&
                    (c.Status == CheckStatus.Assigned || c.Status == CheckStatus.Accepted || c.Status == CheckStatus.Escalated)))
                {
                    busy.Add(judge.Id);
                    continue;
                }

                var assignedAt = DateTime.UtcNow;
                var affected = await db.CheckRequests.Where(c => c.Id == work.Id &&
                    ((work.Status == CheckStatus.Queued && c.Status == CheckStatus.Queued && c.JudgeId == null)
                     || (work.Status == CheckStatus.Escalated && c.Status == CheckStatus.Escalated && c.JudgeId == null)))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.JudgeId, judge.Id)
                        .SetProperty(c => c.AssignedAt, assignedAt)
                        .SetProperty(c => c.Status, c => c.Status == CheckStatus.Queued ? CheckStatus.Assigned : c.Status));
                if (affected == 1)
                {
                    busy.Add(judge.Id);
                    break;
                }
            }
        }
        await tx.CommitAsync();
    }

    private static bool IsRetryableDatabaseConflict(Exception exception)
    {
        for (var current = exception; current != null; current = current.InnerException!)
        {
            if (current is PostgresException postgres && postgres.SqlState is "40001" or "23505" or "40P01")
                return true;
            if (current.InnerException == null) break;
        }
        return false;
    }
}

/// <summary>
/// Независимое возобновление назначения. Подтверждение фото фиксирует заявку и затем вызывает диспетчер;
/// если процесс остановился после commit или диспетчер исчерпал повторы, заявка остаётся в БД.
/// Служба вызывает тот же диспетчер при старте процесса и затем периодически, без участия пользователя.
/// Интервал — QueueRecoveryIntervalSeconds (по умолчанию 30 с).
/// </summary>
public class QueueRecoveryService(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<QueueRecoveryService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, configuration.GetValue("QueueRecoveryIntervalSeconds", 30)));
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Заявки остаются в БД без изменений; следующий проход повторит назначение.
                logger.LogError(ex, "Не удалось возобновить назначение очереди жюри.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
