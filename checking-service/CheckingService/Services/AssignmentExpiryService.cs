using System.Data;
using CheckingService.Data;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CheckingService.Services;

/// <summary>Автоматическое освобождение назначений, по которым проверяющий не начал проверку в срок.</summary>
public interface IAssignmentExpiryService
{
    /// <summary>
    /// Освобождает просроченные назначения одним проходом (ограниченная выборка кандидатов;
    /// следующий периодический проход обработает остальные). Возвращает число освобождённых работ.
    /// Сама работа возвращается в очередь: Assigned → Queued, назначенная старшему Escalated →
    /// Escalated без судьи; JudgeId/AssignedAt/StartDeadlineAt очищаются, после чего обычный
    /// диспетчер может назначить её другому свободному проверяющему подходящей роли.
    /// </summary>
    Task<int> ReleaseExpiredAssignments(CancellationToken cancellationToken = default);
}

/// <summary>
/// Серверный «таймер» без привязки к процессу: дедлайн лежит в БД (StartDeadlineAt, для старых
/// строк — AssignedAt + 10 минут), а освобождение выполняет периодический QueueRecoveryService
/// и при старте процесса. Поэтому закрытие вкладки, отключение сети и перезапуск сервиса
/// на корректность не влияют, а несколько реплик безопасно конкурируют за одну работу.
///
/// Конкурентность: кандидат выбирается снимком (Id + JudgeId + статус + действующий дедлайн),
/// затем в отдельной транзакции сначала блокируется строка судьи (тот же порядок блокировок
/// «судья → проверка», что в Owned/Accept/диспетчере), и только после этого одним условным
/// ExecuteUpdate снимается назначение — обновление сработает, лишь если снимок всё ещё актуален:
/// тот же судья, тот же статус ожидания и тот же дедлайн. Запоздалый проход другой реплики,
/// продление, Accept или переназначение делают снимок неактуальным, и обновление затрагивает
/// 0 строк: единственное актуальное назначение не меняется.
/// </summary>
public class AssignmentExpiryService(AppDbContext db, TimeProvider? timeProvider = null,
    ILogger<AssignmentExpiryService>? logger = null) : IAssignmentExpiryService
{
    private const int BatchSize = 200;

    private DateTime ClockNow() => (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    private sealed record ExpiredCandidate(int Id, int JudgeId, CheckStatus Status,
        DateTime? AssignedAt, DateTime? StartDeadlineAt);

    public async Task<int> ReleaseExpiredAssignments(CancellationToken cancellationToken = default)
    {
        var now = ClockNow();
        var legacyCutoff = now.Subtract(AssignmentTiming.StartTimeout);
        var candidates = await db.CheckRequests.AsNoTracking()
            .Where(c => c.JudgeId != null
                && (c.Status == CheckStatus.Assigned || c.Status == CheckStatus.Escalated)
                && ((c.StartDeadlineAt != null && c.StartDeadlineAt <= now)
                    || (c.StartDeadlineAt == null && c.AssignedAt != null && c.AssignedAt <= legacyCutoff)))
            .OrderBy(c => c.Id)
            .Take(BatchSize)
            .Select(c => new ExpiredCandidate(c.Id, c.JudgeId!.Value, c.Status, c.AssignedAt, c.StartDeadlineAt))
            .ToListAsync(cancellationToken);

        var released = 0;
        foreach (var candidate in candidates)
            released += await ReleaseOne(candidate, cancellationToken);
        if (released > 0)
            logger?.LogInformation("Автоматически освобождено просроченных назначений: {Count}.", released);
        return released;
    }

    private async Task<int> ReleaseOne(ExpiredCandidate candidate, CancellationToken cancellationToken)
    {
        // Короткие транзакции на каждое назначение: параллельные реплики и операции судьи
        // (Accept/Extend под той же блокировкой судьи) сериализуются, а блокировки не
        // удерживаются на весь проход. При конфликте сериализации повторяем тот же снимок —
        // условное обновление ниже само решит, актуален он ещё или нет.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                // Та же блокировка строки судьи, что и у Accept/Extend/Decline: операции
                // одного назначения не могут выполниться одновременно в двух транзакциях.
                if (await db.LockJudge(candidate.JudgeId) == null)
                {
                    await tx.CommitAsync(cancellationToken);
                    return 0;
                }

                var query = db.CheckRequests.Where(c => c.Id == candidate.Id
                    && c.JudgeId == candidate.JudgeId
                    && c.Status == candidate.Status
                    && ((candidate.StartDeadlineAt != null && c.StartDeadlineAt == candidate.StartDeadlineAt)
                        || (candidate.StartDeadlineAt == null && c.StartDeadlineAt == null
                            && c.AssignedAt == candidate.AssignedAt)));
                var affected = candidate.Status == CheckStatus.Assigned
                    ? await query.ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.Status, CheckStatus.Queued)
                        .SetProperty(c => c.JudgeId, (int?)null)
                        .SetProperty(c => c.AssignedAt, (DateTime?)null)
                        .SetProperty(c => c.StartDeadlineAt, (DateTime?)null), cancellationToken)
                    : await query.ExecuteUpdateAsync(setters => setters
                        .SetProperty(c => c.JudgeId, (int?)null)
                        .SetProperty(c => c.AssignedAt, (DateTime?)null)
                        .SetProperty(c => c.StartDeadlineAt, (DateTime?)null), cancellationToken);
                await tx.CommitAsync(cancellationToken);
                return affected;
            }
            catch (Exception ex) when (attempt < 3 && IsRetryableDatabaseConflict(ex))
            {
                await Task.Delay(20 * (attempt + 1), cancellationToken);
            }
        }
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
