using CheckingService.Models;

namespace CheckingService.Services;

/// <summary>
/// Единые правила сроков стадий работы у проверяющего и длительности одной стадии.
/// Стадии две: ожидание начала проверки (Assigned, у старшего — назначенный Escalated)
/// и ожидание завершения после Accept (Accepted). У каждой стадии свой дедлайн
/// (StartDeadlineAt: сначала AssignedAt + таймаут, после Accept — AcceptedAt + таймаут),
/// поэтому принятая, но не завершённая работа (например, complete не дошёл из-за сети
/// или восстановление стоимости задачи ещё не выполнено) не висит на судье вечно:
/// по истечении дедлайна стадии она так же автоматически освобождается, а присутствующий
/// проверяющий может продлить дедлайн стадии кнопкой в интерфейсе. Открытие страницы,
/// GET списка работ и загрузка фотографии стадию не меняют и началом не считаются.
/// Длительность стадии настраивается конфигурацией AssignmentStartTimeoutMinutes
/// (по умолчанию 10; регистрируется в Program как singleton) и отдаётся клиенту в JudgeView,
/// чтобы клиентский fallback не держал свою копию константы.
/// </summary>
public sealed class AssignmentTiming(TimeSpan startTimeout)
{
    /// <summary>Длительность одной стадии по умолчанию — 10 минут (AssignmentStartTimeoutMinutes).</summary>
    public static AssignmentTiming Default { get; } = new(TimeSpan.FromMinutes(10));

    public TimeSpan StartTimeout { get; } = startTimeout;

    /// <summary>Работа назначена конкретному судье, но проверка ещё не началась.</summary>
    public static bool AwaitingStart(CheckStatus status, int? judgeId) =>
        judgeId.HasValue && status is CheckStatus.Assigned or CheckStatus.Escalated;

    /// <summary>У работы есть ограниченная сроком стадия: ожидание начала или ожидания завершения.</summary>
    public static bool HasStageDeadline(CheckStatus status, int? judgeId) =>
        judgeId.HasValue && status is CheckStatus.Assigned or CheckStatus.Escalated or CheckStatus.Accepted;

    /// <summary>
    /// Действующий дедлайн текущей стадии. Для строк, созданных до появления полей,
    /// дедлайн выводится из дат начала стадий: ожидание начала — AssignedAt + таймаут,
    /// ожидание завершения — AcceptedAt + таймаут (у совсем старых Accepted без AcceptedAt —
    /// AssignedAt + два таймаута: окна обеих стадий).
    /// </summary>
    public DateTime? EffectiveDeadline(DateTime? assignedAt, DateTime? startDeadlineAt) =>
        startDeadlineAt ?? assignedAt?.Add(StartTimeout);

    public DateTime? EffectiveDeadline(CheckRequest check)
    {
        if (check.Status == CheckStatus.Accepted)
            return check.StartDeadlineAt
                ?? check.AcceptedAt?.Add(StartTimeout)
                ?? check.AssignedAt?.Add(StartTimeout + StartTimeout);
        return EffectiveDeadline(check.AssignedAt, check.StartDeadlineAt);
    }
}
