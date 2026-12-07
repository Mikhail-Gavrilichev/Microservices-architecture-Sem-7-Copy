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
public record CompleteRequest([Range(1, int.MaxValue)] int JudgeId, [Required] bool? IsCorrect, string? Comment);
public record SetJudgeAvailabilityRequest(bool IsAvailable);
public record CreateJudgeRequest([Required, StringLength(150)] string Name, JudgeRole Role, bool IsAvailable = true);
// Points — историческая стоимость задачи, которую явно указывает организатор (источник восстановления).
public record RepairLegacyPointsRequest([Range(1, int.MaxValue)] int TaskId, [Range(1, 10000)] int Points);
