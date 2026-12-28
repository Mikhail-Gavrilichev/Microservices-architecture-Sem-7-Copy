using System.Data;
using CheckingService.Data;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CheckingService.Services;

/// <summary>Автоматическое освобождение назначений, по которым проверяющий не уложился в срок стадии.</summary>
public interface IAssignmentExpiryService
{
    /// <summary>
    /// Освобождает просроченные назначения одним проходом (ограниченная выборка кандидатов;
    /// следующий периодический проход обработает остальные). Возвращает число освобождённых работ.
    /// Под срок попадают обе стадии: ожидание начала проверки (Assigned / назначенный Escalated)
    /// и ожидание завершения после Accept (Accepted — иначе принятая, но не завершённая работа,
    /// например при оборвавшемся complete, висела бы на судье вечно). Работа возвращается
    /// в очередь: обычному жюри — Queued, старшему — Escalated без судьи; прежний судья
    /// запоминается в LastExpiredJudgeId, чтобы диспетчер не назначил ему её тут же снова.
    /// Сбой одного кандидата (в том числе после исчерпания ретраев) логируется и не прерывает
    /// обработку остальных кандидатов пачки.
    /// </summary>
    Task<int> ReleaseExpiredAssignments(CancellationToken cancellationToken = default);
}

/// <summary>
/// Серверный «таймер» без привязки к процессу: дедлайн стадии лежит в БД (StartDeadlineAt,
/// для старых строк — производные от AssignedAt/AcceptedAt), а освобождение выполняет
/// периодический QueueRecoveryService и при старте процесса. Поэтому закрытие вкладки,
/// отключение сети и перезапуск сервиса на корректность не влияют, а несколько реплик
/// безопасно конкурируют за одну работу.
///
/// Конкурентность: кандидат выбирается снимком (Id + JudgeId + статус + действующий дедлайн),
/// затем в отдельной транзакции сначала блокируется строка судьи (тот же порядок блокировок
/// «судья → проверка», что в Owned/Accept/диспетчере), и только после этого одним условным
/// ExecuteUpdate снимается назначение — обновление сработает, лишь если снимок всё ещё актуален:
/// тот же судья, тот же статус и тот же дедлайн. Запоздалый проход другой реплики,
/// продление, Accept, Complete или переназначение делают снимок неактуальным, и обновление
/// затрагивает 0 строк: единственное актуальное назначение не меняется.
/// </summary>
public class AssignmentExpiryService(AppDbContext db, TimeProvider? timeProvider = null,
    ILogger<AssignmentExpiryService>? logger = null, AssignmentTiming? timing = null) : IAssignmentExpiryService
{
    private const int BatchSize = 200;

    private AssignmentTiming Timing => timing ?? AssignmentTiming.Default;
    private DateTime ClockNow() => (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;

    private sealed record ExpiredCandidate(int Id, int JudgeId, CheckStatus Status,
        DateTime? AssignedAt, DateTime? AcceptedAt, DateTime? StartDeadlineAt);

    public async Task<int> ReleaseExpiredAssignments(CancellationToken cancellationToken = default)
    {
        var now = ClockNow();
        var timeout = Timing.StartTimeout;
        var legacyCutoff = now.Subtract(timeout);                    // ожидание начала у старых строк
        var legacyAcceptedCutoff = now.Subtract(timeout + timeout);  // совсем старые Accepted без AcceptedAt: обе стадии
        var candidates = await db.CheckRequests.AsNoTracking()
            .Where(c => c.JudgeId != null
                && (c.Status == CheckStatus.Assigned || c.Status == CheckStatus.Escalated
                    || c.Status == CheckStatus.Accepted)
                && ((c.StartDeadlineAt != null && c.StartDeadlineAt <= now)
                    || (c.StartDeadlineAt == null && c.Status != CheckStatus.Accepted
                        && c.AssignedAt != null && c.AssignedAt <= legacyCutoff)
                    || (c.StartDeadlineAt == null && c.Status == CheckStatus.Accepted
                        && c.AcceptedAt != null && c.AcceptedAt <= legacyCutoff)
                    || (c.StartDeadlineAt == null && c.Status == CheckStatus.Accepted
                        && c.AcceptedAt == null && c.AssignedAt != null && c.AssignedAt <= legacyAcceptedCutoff)))
            .OrderBy(c => c.Id)
            .Take(BatchSize)
            .Select(c => new ExpiredCandidate(c.Id, c.JudgeId!.Value, c.Status,
                c.AssignedAt, c.AcceptedAt, c.StartDeadlineAt))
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
        // (Accept/Extend/Decline под той же блокировкой судьи) сериализуются, а блокировки не
        // удерживаются на весь проход. При конфликте сериализации повторяем тот же снимок —
        // условное обновление ниже само решит, актуален он ещё или нет. Если все повторы
        // исчерпаны (или встретилась непредвиденная ошибка), кандидат пропускается с логом:
        // дедлайн остаётся в БД, следующий периодический проход повторит обработку,
        // а остальные кандидаты пачки уже обработаны.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                // Та же блокировка строки судьи, что и у Accept/Extend/Decline; заодно по роли
                // заблокированного судьи определяется очередь возврата для принятой работы.
                var judge = await db.LockJudge(candidate.JudgeId);
                if (judge == null)
                {
                    await tx.CommitAsync(cancellationToken);
                    return 0;
                }
                var targetStatus = candidate.Status switch
                {
                    CheckStatus.Assigned => CheckStatus.Queued,
                    CheckStatus.Escalated => CheckStatus.Escalated,
                    // Принятая работа возвращается в очередь по роли прежнего проверяющего:
                    // обычному — в общую, старшему — в очередь эскалации.
                    CheckStatus.Accepted => judge.Role == JudgeRole.SeniorJudge
                        ? CheckStatus.Escalated : CheckStatus.Queued,
                    _ => candidate.Status
                };

                var query = db.CheckRequests.Where(c => c.Id == candidate.Id
                    && c.JudgeId == candidate.JudgeId
                    && c.Status == candidate.Status
                    && ((candidate.StartDeadlineAt != null && c.StartDeadlineAt == candidate.StartDeadlineAt)
                        || (candidate.StartDeadlineAt == null && c.StartDeadlineAt == null
                            && c.AcceptedAt == candidate.AcceptedAt
                            && c.AssignedAt == candidate.AssignedAt)));
                var affected = await query.ExecuteUpdateAsync(setters => setters
                    .SetProperty(c => c.Status, targetStatus)
                    .SetProperty(c => c.JudgeId, (int?)null)
                    .SetProperty(c => c.AssignedAt, (DateTime?)null)
                    .SetProperty(c => c.AcceptedAt, (DateTime?)null)
                    .SetProperty(c => c.StartDeadlineAt, (DateTime?)null)
                    .SetProperty(c => c.LastExpiredJudgeId, candidate.JudgeId), cancellationToken);
                await tx.CommitAsync(cancellationToken);
                return affected;
            }
            catch (Exception ex) when (attempt < 3 && IsRetryableDatabaseConflict(ex))
            {
                await Task.Delay(20 * (attempt + 1), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogError(ex,
                    "Не удалось освободить просроченное назначение {CheckId} после повторов; назначение будет обработано следующим проходом.",
                    candidate.Id);
                return 0;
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
