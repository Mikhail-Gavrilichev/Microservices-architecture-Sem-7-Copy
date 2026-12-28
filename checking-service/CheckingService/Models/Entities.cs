using System.ComponentModel.DataAnnotations;

namespace CheckingService.Models;

public enum SubmissionStatus { Created, PhotoAttached, PhotoInvalid, AcceptedForChecking, Completed }
public enum CheckStatus { Queued, Assigned, Accepted, Declined, Escalated, Completed }
public enum JudgeRole { Judge, SeniorJudge }

public class Submission
{
    public int Id { get; set; }
    [MaxLength(100)] public string TeamId { get; set; } = "";
    [MaxLength(200)] public string? GameName { get; set; }
    public int GameId { get; set; }
    public int FormId { get; set; }
    public int TaskId { get; set; }
    public int TaskPoints { get; set; } = 1;
    public bool TaskPointsCaptured { get; set; }
    public string Answer { get; set; } = "";
    public string? PhotoPath { get; set; }
    public int? PhotoFormId { get; set; }
    public string TaskCondition { get; set; } = "";
    public string CorrectAnswer { get; set; } = "";
    public bool IsManual { get; set; }
    public string ManualNote { get; set; } = "";
    // Идемпотентность ручного приёма: ключ операции оператора и хэш приложенного фото.
    [MaxLength(100)] public string? ManualIdempotencyKey { get; set; }
    [MaxLength(64)] public string? ManualPhotoHash { get; set; }
    public SubmissionStatus Status { get; set; } = SubmissionStatus.Created;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class SubmissionPhotoVersion
{
    public int Id { get; set; }
    public int SubmissionId { get; set; }
    public Submission Submission { get; set; } = null!;
    public string FileName { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class CheckRequest
{
    public int Id { get; set; }
    public int SubmissionId { get; set; }
    public Submission Submission { get; set; } = null!;
    public int? JudgeId { get; set; }
    public Judge? Judge { get; set; }
    public CheckStatus Status { get; set; } = CheckStatus.Queued;
    public string ModeratorComment { get; set; } = "";
    public int Attempt { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? AssignedAt { get; set; }
    // Дедлайн текущей стадии у назначенной работы: сначала начала проверки
    // (AssignedAt + таймаут при назначении), после Accept — завершения проверки
    // (AcceptedAt + таймаут: принятая, но не завершённая работа не должна висеть
    // на судье вечно, если complete не дошёл). Продление сдвигает дедлайн стадии.
    // У Completed и ещё не назначенных (Queued/Escalated без судьи) срока нет.
    // Старые строки без этого поля трактуются по AssignedAt/AcceptedAt
    // (см. AssignmentTiming.EffectiveDeadline).
    public DateTime? StartDeadlineAt { get; set; }
    // Когда проверяющий принял работу (переход в Accepted). Null до Accept и после освобождения.
    public DateTime? AcceptedAt { get; set; }
    // Судья, чьё назначение по этой работе было автоматически освобождено по истечении срока
    // в последний раз. Диспетчер не назначает ему эту же работу снова (антипинг-понг),
    // пока организатор не назначит вручную или не включит доступность судьи снова.
    public int? LastExpiredJudgeId { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public class Judge
{
    public int Id { get; set; }
    [MaxLength(150)] public string Name { get; set; } = "";
    public JudgeRole Role { get; set; } = JudgeRole.Judge;
    public bool IsAvailable { get; set; } = true;
}

public class CheckResult
{
    public int Id { get; set; }
    public int CheckRequestId { get; set; }
    public CheckRequest CheckRequest { get; set; } = null!;
    public bool IsCorrect { get; set; }
    public int PointsAwarded { get; set; }
    public string Comment { get; set; } = "";
    public bool IsSuperseded { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
