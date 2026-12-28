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

public class CheckDispatcher(AppDbContext db, TimeProvider? timeProvider = null, AssignmentTiming? timing = null) : ICheckDispatcher
{
    private AssignmentTiming Timing => timing ?? AssignmentTiming.Default;
    private DateTime ClockNow() => (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    public async Task Dispatch()
    {
        // Конкурирующие диспетчеры пересчитывают очередь после кратких уникальных/serialization conflicts
        // или если выбранную с LIMIT заявку успела забрать параллельная транзакция при наличии свободного судьи.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!await DispatchOnce() || attempt >= 4) return;
            }
            catch (Exception ex) when (attempt < 4 && IsRetryableDatabaseConflict(ex))
            {
                await Task.Delay(20 * (attempt + 1));
            }
        }
    }

    private async Task<bool> DispatchOnce()
    {
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
        var judges = await db.Judges.AsNoTracking().Where(j => j.IsAvailable).OrderBy(j => j.Id)
            .Select(j => new { j.Id, j.Role }).ToListAsync();
        var busy = (await db.CheckRequests.AsNoTracking().Where(c => c.JudgeId != null &&
            (c.Status == CheckStatus.Assigned || c.Status == CheckStatus.Accepted || c.Status == CheckStatus.Escalated))
            .Select(c => c.JudgeId!.Value).ToListAsync()).ToHashSet();
        // Каждой работе нужен один судья подходящей роли: при отсутствии свободных судей очередь
        // не читается вовсе, иначе выборка ограничивается LIMIT по числу свободных судей каждой роли.
        var freeSeniors = judges.Count(j => j.Role == JudgeRole.SeniorJudge && !busy.Contains(j.Id));
        var freeRegulars = judges.Count(j => j.Role == JudgeRole.Judge && !busy.Contains(j.Id));
        if (freeSeniors == 0 && freeRegulars == 0)
        {
            await tx.CommitAsync();
            return false;
        }

        var escalated = db.CheckRequests.AsNoTracking()
            .Where(c => c.Status == CheckStatus.Escalated && c.JudgeId == null)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Status, c.CreatedAt, c.LastExpiredJudgeId })
            .Take(freeSeniors);
        var queued = db.CheckRequests.AsNoTracking()
            .Where(c => c.Status == CheckStatus.Queued)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id)
            .Select(c => new { c.Id, c.Status, c.CreatedAt, c.LastExpiredJudgeId })
            .Take(freeRegulars);
        var waitingQuery = freeSeniors == 0 ? queued : freeRegulars == 0 ? escalated
            : escalated.Concat(queued)
                .OrderBy(c => c.Status == CheckStatus.Escalated ? 0 : 1).ThenBy(c => c.CreatedAt).ThenBy(c => c.Id);
        var waiting = await waitingQuery.ToListAsync();

        var racedOnWork = false;
        foreach (var work in waiting)
        {
            var role = work.Status == CheckStatus.Escalated ? JudgeRole.SeniorJudge : JudgeRole.Judge;
            foreach (var candidate in judges.Where(j => j.Role == role && !busy.Contains(j.Id)))
            {
                // Антипинг-понг: судья, по вине которого эта работа уже освобождалась по сроку,
                // не получает её снова от диспетчера. Работа останется в очереди, пока её не
                // возьмёт другой судья, организатор не назначит вручную или доступность
                // прежнего судьи не включат снова (тогда исключение снимается в workflow).
                if (work.LastExpiredJudgeId == candidate.Id) continue;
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

                var assignedAt = ClockNow();
                var affected = await db.CheckRequests.Where(c => c.Id == work.Id &&
                    ((work.Status == CheckStatus.Queued && c.Status == CheckStatus.Queued && c.JudgeId == null)
                     || (work.Status == CheckStatus.Escalated && c.Status == CheckStatus.Escalated && c.JudgeId == null)))
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.JudgeId, judge.Id)
                        .SetProperty(c => c.AssignedAt, assignedAt)
                        .SetProperty(c => c.StartDeadlineAt, assignedAt.Add(Timing.StartTimeout))
                        .SetProperty(c => c.Status, c => c.Status == CheckStatus.Queued ? CheckStatus.Assigned : c.Status));
                if (affected == 1)
                {
                    busy.Add(judge.Id);
                    break;
                }
                // Заявку забрала параллельная транзакция, а судья остался свободен — переходим к следующей заявке.
                racedOnWork = true;
                break;
            }
        }
        await tx.CommitAsync();
        return racedOnWork && judges.Any(j => !busy.Contains(j.Id) &&
            ((j.Role == JudgeRole.SeniorJudge && freeSeniors > 0) || (j.Role == JudgeRole.Judge && freeRegulars > 0)));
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
/// В каждом проходе после обычного диспетчера освобождаются просроченные назначения, по которым
/// проверяющий не начал проверку (AssignmentExpiryService: дедлайн лежит в БД, поэтому это работает
/// и после перезапуска), и диспетчер вызывается ещё раз, только если были освобождения, — вернувшиеся
/// в очередь работы сразу распределяются в том же проходе. Первый проход выполняется при старте,
/// поэтому просроченные до остановки работы обрабатываются без запроса.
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
            try
            {
                using var scope = scopes.CreateScope();
                // Просроченные назначения возвращаем в очередь; если что-то освободилось,
                // диспетчер в этом же проходе назначает работы свободным проверяющим
                // (возможно, другому). При отсутствии освобождений второй вызов не нужен.
                var released = await scope.ServiceProvider.GetRequiredService<IAssignmentExpiryService>()
                    .ReleaseExpiredAssignments(stoppingToken);
                if (released > 0)
                {
                    logger.LogInformation("Автоматически освобождено просроченных назначений: {Count}.", released);
                    using var dispatchScope = scopes.CreateScope();
                    await dispatchScope.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch();
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Дедлайны остаются в БД; следующий проход повторит освобождение и назначение.
                logger.LogError(ex, "Не удалось автоматически освободить просроченные назначения жюри.");
            }
            try
            {
                // Тот же периодический проход сверяет файлы фотографий с записями БД:
                // аварийное завершение между записью файла и commit оставляет orphan-файл.
                using var scope = scopes.CreateScope();
                var grace = TimeSpan.FromMinutes(Math.Max(0,
                    configuration.GetValue("PhotoCleanupGraceMinutes", 10.0)));
                var deleted = await scope.ServiceProvider.GetRequiredService<CheckingWorkflow>()
                    .CleanupOrphanPhotos(grace, stoppingToken);
                if (deleted > 0)
                    logger.LogInformation("Сверка фотографий: удалено незакоммиченных файлов {Count}.", deleted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Не удалось выполнить сверку файлов фотографий с БД.");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
