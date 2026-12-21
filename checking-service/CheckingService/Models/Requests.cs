using System.ComponentModel.DataAnnotations;

namespace CheckingService.Models;

public record SubmitRequest(
    [Required, StringLength(100)] string TeamId,
    [Range(1, int.MaxValue)] int GameId,
    [Range(1, int.MaxValue)] int FormId,
    [Range(1, int.MaxValue)] int TaskId,
    [Required] string Answer);

public class UploadPhotoRequest
{
    [Required] public IFormFile? File { get; set; }
    [Range(1, int.MaxValue)] public int PhotoFormId { get; set; }
}

// PhotoVersion проверяется в CheckingWorkflow: пустое или устаревшее значение даёт понятный 409.
public record ValidatePhotoRequest(string? PhotoVersion, [Required] bool? IsPhotoReadable, [Required] bool? IsAnswerVisible);
public record ResubmitRequest([Required] string Answer);
public record CreateCheckRequest([Range(1, int.MaxValue)] int SubmissionId);
public record AssignRequest([Required, Range(1, int.MaxValue)] int? JudgeId);
public record JudgeActionRequest([Range(1, int.MaxValue)] int JudgeId);
public record RecheckRequest([Required] string? ModeratorComment);
public record RecheckTaskRequest([Range(1, int.MaxValue)] int TaskId, [Required] string? ModeratorComment);
public record CompleteRequest([Range(1, int.MaxValue)] int JudgeId, [Required] bool? IsCorrect, string? Comment);
public record SetJudgeAvailabilityRequest(bool IsAvailable);
public record CreateJudgeRequest([Required, StringLength(150)] string Name, JudgeRole Role, bool IsAvailable = true);

// Ручной ввод нечитаемого бланка: организатор указывает команду, игру, задачу, ответ и фото.
public class ManualSubmissionRequest
{
    [Required, StringLength(100)] public string? TeamId { get; set; }
    [Range(1, int.MaxValue)] public int GameId { get; set; }
    [Range(1, int.MaxValue)] public int TaskId { get; set; }
    [Required] public string? Answer { get; set; }
    [StringLength(1000)] public string? Note { get; set; }
    [StringLength(100)] public string? IdempotencyKey { get; set; }
    public IFormFile? Photo { get; set; }
}
// Points — историческая стоимость задачи, которую явно указывает организатор (источник восстановления).
public record RepairLegacyPointsRequest([Range(1, int.MaxValue)] int TaskId, [Range(1, 10000)] int Points);
