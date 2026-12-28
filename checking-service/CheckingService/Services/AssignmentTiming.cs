using CheckingService.Models;

namespace CheckingService.Services;

/// <summary>
/// Единые правила срока начала проверки после назначения.
/// «Проверка началась» по фактическому коду — это переход в Accepted
/// (POST /api/checks/{id}/accept в CheckingWorkflow.Accept): до этого момента работа
/// находится в Assigned (обычное жюри) или во всё ещё Escalated с назначенным судьёй
/// (старшее жюри, статус при назначении старшему не меняется). Открытие страницы,
/// GET списка работ и загрузка фотографии началом проверки не считаются — они статус
/// не меняют. Поэтому отдельного флага/статуса не нужно: срок действует только пока
/// работа в ожидании начала, а после Accept освобождение её больше не касается.
/// </summary>
public static class AssignmentTiming
{
    /// <summary>Сколько минут есть у назначенного проверяющего, чтобы начать проверку.</summary>
    public static readonly TimeSpan StartTimeout = TimeSpan.FromMinutes(10);

    /// <summary>Работа назначена конкретному судье, но проверка ещё не началась.</summary>
    public static bool AwaitingStart(CheckStatus status, int? judgeId) =>
        judgeId.HasValue && status is CheckStatus.Assigned or CheckStatus.Escalated;

    /// <summary>
    /// Действующий дедлайн начала проверки. Для строк, созданных до появления
    /// StartDeadlineAt, дедлайн выводится из AssignedAt + 10 минут — так существующие
    /// назначения не теряют срок и не получают его заново при миграции.
    /// </summary>
    public static DateTime? EffectiveDeadline(DateTime? assignedAt, DateTime? startDeadlineAt) =>
        startDeadlineAt ?? assignedAt?.Add(StartTimeout);

    public static DateTime? EffectiveDeadline(CheckRequest check) =>
        EffectiveDeadline(check.AssignedAt, check.StartDeadlineAt);
}
