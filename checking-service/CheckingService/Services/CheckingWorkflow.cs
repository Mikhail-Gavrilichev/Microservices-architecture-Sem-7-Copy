using System.Data;
using CheckingService.Data;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CheckingService.Services;

public class BusinessException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

// Бизнес-логика проверки работ. Файлы, HTTP к сервису форм и очередь жюри вынесены
// в IPhotoStorage, IGameFormsClient и ICheckDispatcher.
public partial class CheckingWorkflow(AppDbContext db, IPhotoStorage photos, IGameFormsClient forms, ICheckDispatcher dispatcher,
    ILogger<CheckingWorkflow> logger)
{
    private static BusinessException Bad(string message) => new(400, message);
    private static BusinessException Missing(string name) => new(404, $"{name} не найден(а).");
    private static BusinessException Conflict(string message) => new(409, message);

    // Диспетчер вызывается уже после commit основной операции. Если он исчерпал повторы,
    // возвращать ошибку клиенту нельзя: операция зафиксирована. Ошибка логируется, а очередь
    // возобновляет QueueRecoveryService.
    private async Task DispatchQuietly()
    {
        try { await dispatcher.Dispatch(); }
        catch (Exception ex)
        {
            logger.LogError(ex, "Диспетчер не выполнил назначение после фиксации операции; очередь возобновит QueueRecoveryService.");
        }
    }

    public static object SubmissionView(Submission s) => new
    {
        s.Id, s.TeamId, s.GameId, s.FormId, s.TaskId, s.Answer, s.PhotoPath,
        s.PhotoFormId, s.TaskCondition, s.IsManual, s.Status, s.CreatedAt
    };


    public static object JudgeView(CheckRequest c) => new
    {
        c.Id, c.SubmissionId, c.JudgeId, c.Status, c.CreatedAt, c.AssignedAt, c.CompletedAt,
        c.ModeratorComment, c.Attempt,
        c.Submission.GameName, c.Submission.GameId, c.Submission.FormId, c.Submission.TaskId,
        c.Submission.TaskCondition, c.Submission.Answer, c.Submission.CorrectAnswer,
        c.Submission.IsManual, c.Submission.ManualNote,
        PhotoUrl = c.Submission.PhotoPath == null ? null : $"/api/checks/{c.Id}/photo"
    };

    public Task<IssuedForm[]> IssuedForms(int? id = null, CancellationToken cancellationToken = default) => forms.IssuedForms(id, cancellationToken);

    public async Task<int> TaskPointsForTask(int taskId)
    {
        var task = await forms.GetTask(taskId);
        if (task.Points is < 1 or > 10000)
            throw new BusinessException(502, "Сервис форм вернул некорректную стоимость задачи.");
        return task.Points;
    }

    /// <summary>
    /// Восстановление баллов записей, сохранённых до появления снимка стоимости (TaskPointsCaptured = false):
    /// завершённых результатов и ещё незавершённых принятых решений (AcceptedForChecking без CheckResults).
    /// Источник исторической стоимости — значение, явно переданное организатором; «Листок» не вызывается.
    /// Обрабатываются только ещё не восстановленные записи, поэтому повторный вызов ничего не меняет.
    /// </summary>
    public async Task<int> RepairLegacyPoints(int taskId, int points)
    {
        if (points is < 1 or > 10000) throw Bad("Стоимость задачи должна быть от 1 до 10000.");
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        // FOR UPDATE: параллельный повтор дождётся commit и уже не увидит восстановленные строки.
        var submissions = await db.Submissions.FromSqlInterpolated($"""
            SELECT s.* FROM "Submissions" s
            WHERE s."TaskId" = {taskId} AND NOT s."TaskPointsCaptured"
              AND (s."Status" = 'AcceptedForChecking'
                   OR EXISTS (SELECT 1 FROM "CheckRequests" c WHERE c."SubmissionId" = s."Id"))
            FOR UPDATE OF s
            """).ToListAsync();
        var ids = submissions.Select(s => s.Id).ToList();
        var results = await db.CheckResults.Where(r => ids.Contains(r.CheckRequest.SubmissionId)).ToListAsync();
        foreach (var submission in submissions)
        {
            submission.TaskPoints = points;
            submission.TaskPointsCaptured = true;
        }
        foreach (var result in results) result.PointsAwarded = result.IsCorrect ? points : 0;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return submissions.Count;
    }

    public async Task<Submission> Submit(SubmitRequest input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.TeamId) || string.IsNullOrWhiteSpace(input.Answer))
            throw Bad("TeamId и ответ обязательны.");
        var existing = await db.Submissions.AsNoTracking().SingleOrDefaultAsync(
            s => s.FormId == input.FormId && s.GameName != null, cancellationToken);
        if (existing != null)
        {
            if (existing.TeamId == input.TeamId.Trim() && existing.GameId == input.GameId
                && existing.TaskId == input.TaskId && existing.Answer == input.Answer.Trim())
                return existing;
            throw Conflict("Решение по этой форме уже существует с другими данными.");
        }
        var form = (await IssuedForms(input.FormId, cancellationToken)).SingleOrDefault();
        if (form == null || form.GameId != input.GameId || form.TaskId != input.TaskId || form.TeamId != input.TeamId.Trim())
            throw Bad("Форма не выдана указанной команде, игре или задаче.");
        var task = await forms.GetTask(form.TaskId, cancellationToken);
        if (task.Points is < 1 or > 10000)
            throw new BusinessException(502, "Сервис форм вернул некорректную стоимость задачи.");
        var submission = new Submission
        {
            TeamId = form.TeamId, GameName = form.GameName, GameId = form.GameId, FormId = input.FormId, TaskId = input.TaskId,
            Answer = input.Answer.Trim(), TaskCondition = task.Condition, CorrectAnswer = task.CorrectAnswer,
            TaskPoints = task.Points, TaskPointsCaptured = true
        };
        db.Submissions.Add(submission);
        await db.SaveChangesAsync(cancellationToken);
        return submission;
    }

    public async Task<Submission> UploadPhoto(int id, UploadPhotoRequest input)
    {
        Submission submission;
        string? previous;
        var obsoleteFiles = new List<string>();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            submission = await db.LockSubmission(id) ?? throw Missing("Решение");
            if (submission.Status is not (SubmissionStatus.Created or SubmissionStatus.PhotoInvalid or SubmissionStatus.PhotoAttached))
                throw Conflict("Фотографию можно заменить только до принятия решения на проверку.");
            if (input.PhotoFormId != submission.FormId)
            {
                submission.Status = SubmissionStatus.PhotoInvalid;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                throw Bad("Указанный на фотографии FormId не соответствует форме решения.");
            }
            var file = input.File ?? throw Bad("Передайте файл фотографии.");
            if (file.Length is < 1 or > 8_000_000)
            {
                submission.Status = SubmissionStatus.PhotoInvalid;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                throw Bad("Размер фотографии должен быть от 1 байта до 8 МБ.");
            }
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (extension is not (".jpg" or ".jpeg" or ".png"))
            {
                submission.Status = SubmissionStatus.PhotoInvalid;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                throw Bad("Допустимы только JPEG и PNG.");
            }

            // Декодируем всё изображение, не доверяя имени файла и Content-Type клиента.
            await using var source = file.OpenReadStream();
            using var buffer = new MemoryStream();
            await source.CopyToAsync(buffer);
            var bytes = buffer.ToArray();
            try
            {
                if (!photos.IsValid(bytes, extension))
                    throw Bad("Файл повреждён или его формат не совпадает с расширением JPEG/PNG.");
            }
            catch (BusinessException)
            {
                submission.Status = SubmissionStatus.PhotoInvalid;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                throw;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                submission.Status = SubmissionStatus.PhotoInvalid;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                throw Bad("Фотографию не удалось открыть как изображение JPEG/PNG.");
            }

            previous = submission.PhotoPath;
            var filename = photos.Save(bytes, extension); // GUID-файл одновременно служит идентификатором версии фото.
            try
            {
                if (previous != null && !await db.SubmissionPhotoVersions.AnyAsync(v =>
                    v.SubmissionId == id && v.FileName == previous))
                    db.SubmissionPhotoVersions.Add(new SubmissionPhotoVersion
                    {
                        SubmissionId = id, FileName = previous, CreatedAt = submission.CreatedAt
                    });
                db.SubmissionPhotoVersions.Add(new SubmissionPhotoVersion
                {
                    SubmissionId = id, FileName = filename, CreatedAt = DateTime.UtcNow
                });
                submission.PhotoPath = filename;
                submission.PhotoFormId = input.PhotoFormId;
                submission.Status = SubmissionStatus.PhotoAttached;
                await db.SaveChangesAsync();

                // В истории остаются только 3 последние версии; более старые файлы удаляем после commit.
                var versions = await db.SubmissionPhotoVersions.Where(v => v.SubmissionId == id)
                    .OrderByDescending(v => v.Id).ToListAsync();
                var excess = versions.Skip(3).ToList();
                if (excess.Count > 0)
                {
                    obsoleteFiles.AddRange(excess.Select(v => v.FileName));
                    db.SubmissionPhotoVersions.RemoveRange(excess);
                    await db.SaveChangesAsync();
                }
                await tx.CommitAsync();
            }
            catch
            {
                photos.TryDelete(filename); // не скрываем исходную ошибку
                throw;
            }
        }
        foreach (var file in obsoleteFiles) photos.TryDelete(file);
        return submission;
    }

    public async Task<Submission> ValidatePhoto(int id, ValidatePhotoRequest input)
    {
        Submission submission;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            submission = await db.LockSubmission(id) ?? throw Missing("Решение");
            if (submission.Status != SubmissionStatus.PhotoAttached) throw Conflict("Сначала прикрепите фотографию.");
            if (string.IsNullOrWhiteSpace(input.PhotoVersion)
                || !string.Equals(input.PhotoVersion, submission.PhotoPath, StringComparison.Ordinal))
                throw Conflict("Фото уже изменилось. Обновите список и подтвердите актуальную версию.");

            var photo = photos.Open(submission.PhotoPath);
            var fileExists = photo != null;
            var matchesForm = submission.PhotoFormId == submission.FormId;
            if (!fileExists || !matchesForm || string.IsNullOrWhiteSpace(submission.Answer)
                || input.IsPhotoReadable != true || input.IsAnswerVisible != true)
            {
                submission.Status = SubmissionStatus.PhotoInvalid;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                throw Bad("Фото отклонено: проверьте файл, FormId, ответ, читаемость и видимость ответа. Исправьте и отправьте повторно.");
            }
            // Проверяем именно версию PhotoPath, зафиксированную блокировкой строки.
            bool valid;
            try { valid = photos.IsValid(photo!.Content, Path.GetExtension(submission.PhotoPath!).ToLowerInvariant()); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { valid = false; }
            if (!valid)
            {
                submission.Status = SubmissionStatus.PhotoInvalid;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
                throw Bad("Сохранённая фотография повреждена. Отправьте новое изображение.");
            }
            submission.Status = SubmissionStatus.AcceptedForChecking;
            db.CheckRequests.Add(new CheckRequest { SubmissionId = id });
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        await DispatchQuietly();
        return submission;
    }

    public async Task<Submission> Resubmit(int id, ResubmitRequest input)
    {
        Submission submission;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            submission = await db.LockSubmission(id) ?? throw Missing("Решение");
            if (submission.Status != SubmissionStatus.PhotoInvalid) throw Conflict("Повторная отправка возможна только после отклонения фото.");
            if (string.IsNullOrWhiteSpace(input.Answer)) throw Bad("Ответ не может быть пустым.");
            submission.Answer = input.Answer.Trim(); submission.PhotoPath = null; submission.PhotoFormId = null; submission.Status = SubmissionStatus.Created;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        return submission;
    }

    // Предпросмотр для участника отдаётся только по той версии, которая будет подтверждена (PhotoVersion).
    public async Task<PhotoFile> PhotoForSubmission(int id, string? version)
    {
        var submission = await db.Submissions.AsNoTracking().Where(s => s.Id == id).Select(s => new { s.PhotoPath })
            .FirstOrDefaultAsync() ?? throw Missing("Решение");
        if (string.IsNullOrWhiteSpace(version) || !string.Equals(version, submission.PhotoPath, StringComparison.Ordinal))
            throw Conflict("Фото уже изменилось. Обновите список и подтвердите актуальную версию.");
        return photos.Open(submission.PhotoPath) ?? throw Missing("Фотография");
    }
}
