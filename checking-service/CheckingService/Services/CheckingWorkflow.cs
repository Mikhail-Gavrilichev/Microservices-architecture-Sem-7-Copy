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
public class CheckingWorkflow(AppDbContext db, IPhotoStorage photos, IGameFormsClient forms, ICheckDispatcher dispatcher,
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
        s.PhotoFormId, s.TaskCondition, s.Status, s.CreatedAt
    };


    public static object JudgeView(CheckRequest c) => new
    {
        c.Id, c.SubmissionId, c.JudgeId, c.Status, c.CreatedAt, c.AssignedAt, c.CompletedAt,
        c.Submission.GameName, c.Submission.GameId, c.Submission.FormId, c.Submission.TaskId,
        c.Submission.TaskCondition, c.Submission.Answer, c.Submission.CorrectAnswer,
        PhotoUrl = c.Submission.PhotoPath == null ? null : $"/api/checks/{c.Id}/photo"
    };

    public Task<IssuedForm[]> IssuedForms(int? id = null) => forms.IssuedForms(id);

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

    public async Task<Submission> Submit(SubmitRequest input)
    {
        if (string.IsNullOrWhiteSpace(input.TeamId) || string.IsNullOrWhiteSpace(input.Answer))
            throw Bad("TeamId и ответ обязательны.");
        var form = (await IssuedForms(input.FormId)).SingleOrDefault();
        if (form == null || form.GameId != input.GameId || form.TaskId != input.TaskId || form.TeamId != input.TeamId.Trim())
            throw Bad("Форма не выдана указанной команде, игре или задаче.");
        if (await db.Submissions.AnyAsync(s => s.FormId == input.FormId && s.GameName != null))
            throw Conflict("Решение по этой форме уже создано. Используйте существующее решение.");
        var task = await forms.GetTask(form.TaskId);
        if (task.Points is < 1 or > 10000)
            throw new BusinessException(502, "Сервис форм вернул некорректную стоимость задачи.");
        var submission = new Submission
        {
            TeamId = form.TeamId, GameName = form.GameName, GameId = form.GameId, FormId = input.FormId, TaskId = input.TaskId,
            Answer = input.Answer.Trim(), TaskCondition = task.Condition, CorrectAnswer = task.CorrectAnswer,
            TaskPoints = task.Points, TaskPointsCaptured = true
        };
        db.Submissions.Add(submission);
        await db.SaveChangesAsync();
        return submission;
    }

    public async Task<Submission> UploadPhoto(int id, UploadPhotoRequest input)
    {
        Submission submission;
        string? previous;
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
                submission.PhotoPath = filename;
                submission.PhotoFormId = input.PhotoFormId;
                submission.Status = SubmissionStatus.PhotoAttached;
                await db.SaveChangesAsync();
                await tx.CommitAsync();
            }
            catch
            {
                photos.TryDelete(filename); // не скрываем исходную ошибку
                throw;
            }
        }
        if (previous != null && previous != submission.PhotoPath) photos.TryDelete(previous);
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
        string? previous;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            submission = await db.LockSubmission(id) ?? throw Missing("Решение");
            if (submission.Status != SubmissionStatus.PhotoInvalid) throw Conflict("Повторная отправка возможна только после отклонения фото.");
            if (string.IsNullOrWhiteSpace(input.Answer)) throw Bad("Ответ не может быть пустым.");
            previous = submission.PhotoPath;
            submission.Answer = input.Answer.Trim(); submission.PhotoPath = null; submission.PhotoFormId = null; submission.Status = SubmissionStatus.Created;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        if (previous != null) photos.TryDelete(previous);
        return submission;
    }

    public async Task<CheckRequest> CreateCheck(int submissionId)
    {
        var submission = await db.Submissions.FindAsync(submissionId) ?? throw Missing("Решение");
        if (submission.Status != SubmissionStatus.AcceptedForChecking) throw Conflict("Проверка создаётся только после подтверждения фотографии.");
        var existing = await db.CheckRequests.FirstOrDefaultAsync(c => c.SubmissionId == submissionId);
        if (existing != null) return existing; // Идемпотентно: проверка уже создана при подтверждении фото.

        CheckRequest check;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            check = new CheckRequest { SubmissionId = submissionId };
            db.CheckRequests.Add(check);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        await DispatchQuietly();
        return check;
    }

    public async Task<Judge> CreateJudge(CreateJudgeRequest input)
    {
        if (string.IsNullOrWhiteSpace(input.Name)) throw Bad("Имя члена жюри обязательно.");
        if (!Enum.IsDefined(input.Role)) throw Bad("Неизвестная роль жюри.");
        Judge judge;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            judge = new Judge { Name = input.Name.Trim(), Role = input.Role, IsAvailable = input.IsAvailable };
            db.Judges.Add(judge);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        await DispatchQuietly();
        return judge;
    }

    private async Task<Judge> AvailableJudge(int id, bool seniorOnly)
    {
        var judge = await db.LockJudge(id) ?? throw Missing("Член жюри");
        if (!judge.IsAvailable) throw Conflict("Член жюри недоступен.");
        if (!seniorOnly && judge.Role != JudgeRole.Judge) throw Conflict("Первичная проверка назначается только обычному жюри.");
        if (seniorOnly && judge.Role != JudgeRole.SeniorJudge) throw Conflict("Переданную работу может принять только старший член жюри.");
        if (await db.CheckRequests.AnyAsync(c => c.JudgeId == id &&
            (c.Status == CheckStatus.Assigned || c.Status == CheckStatus.Accepted || c.Status == CheckStatus.Escalated)))
            throw Conflict("У члена жюри уже есть активная проверка.");
        return judge;
    }

    public async Task<Judge> SetJudgeAvailability(int id, bool isAvailable)
    {
        Judge judge;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            _ = await db.LockJudge(id) ?? throw Missing("Член жюри");
            judge = await db.Judges.FindAsync(id) ?? throw Missing("Член жюри");
            judge.IsAvailable = isAvailable;
            if (!isAvailable)
            {
                var active = await db.CheckRequests.Where(c => c.JudgeId == id &&
                    (c.Status == CheckStatus.Assigned || c.Status == CheckStatus.Accepted || c.Status == CheckStatus.Escalated))
                    .ToListAsync();
                foreach (var check in active)
                {
                    check.JudgeId = null;
                    check.AssignedAt = null;
                    check.Status = judge.Role == JudgeRole.SeniorJudge ? CheckStatus.Escalated : CheckStatus.Queued;
                }
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        await DispatchQuietly();
        return judge;
    }

    public async Task<CheckRequest> Assign(int id, int judgeId)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var check = await db.CheckRequests.FindAsync(id) ?? throw Missing("Запрос на проверку");
        if (check.Status != CheckStatus.Queued && !(check.Status == CheckStatus.Escalated && check.JudgeId == null))
            throw Conflict("Назначать можно только ожидающую или переданную старшему работу.");
        await AvailableJudge(judgeId, check.Status == CheckStatus.Escalated);
        check.JudgeId = judgeId; check.AssignedAt = DateTime.UtcNow;
        if (check.Status == CheckStatus.Queued) check.Status = CheckStatus.Assigned;
        await db.SaveChangesAsync(); await tx.CommitAsync();
        return check;
    }

    private async Task<CheckRequest> Owned(int id, int judgeId)
    {
        var judge = await db.LockJudge(judgeId) ?? throw Missing("Член жюри");
        if (!judge.IsAvailable) throw Conflict("Член жюри недоступен.");
        var check = await db.CheckRequests.FindAsync(id) ?? throw Missing("Запрос на проверку");
        if (check.JudgeId != judgeId) throw Conflict("Работа назначена другому члену жюри.");
        return check;
    }

    public async Task<CheckRequest> Accept(int id, int judgeId)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var check = await Owned(id, judgeId);
        if (check.Status != CheckStatus.Assigned && check.Status != CheckStatus.Escalated)
            throw Conflict("Принять можно только назначенную работу.");
        check.Status = CheckStatus.Accepted;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return check;
    }

    public async Task<CheckRequest> Decline(int id, int judgeId)
    {
        CheckRequest check;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            check = await Owned(id, judgeId);
            if (check.Status != CheckStatus.Assigned) throw Conflict("Отказаться можно только от назначенной работы до её принятия.");
            // После отказа работа становится Escalated и назначается свободному старшему.
            check.Status = CheckStatus.Escalated;
            check.JudgeId = null; check.AssignedAt = null;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        await DispatchQuietly();
        return check;
    }

    public async Task<CheckRequest> Escalate(int id, int? seniorId)
    {
        CheckRequest check;
        var shouldDispatch = !seniorId.HasValue;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            check = await db.CheckRequests.FindAsync(id) ?? throw Missing("Запрос на проверку");
            if (check.Status != CheckStatus.Escalated || check.JudgeId != null)
                throw Conflict("Эскалация доступна только для переданной работы, ещё не назначенной старшему.");
            if (seniorId.HasValue)
            {
                await AvailableJudge(seniorId.Value, true);
                check.JudgeId = seniorId.Value; check.AssignedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
            }
            await tx.CommitAsync();
        }
        if (shouldDispatch) await DispatchQuietly();
        return check;
    }

    public async Task<CheckResult> Complete(int id, CompleteRequest input)
    {
        var isCorrect = input.IsCorrect ?? throw Bad("Поле IsCorrect обязательно.");
        CheckResult result;
        // Сначала атомарно фиксируем решение. Очередь назначается уже после commit,
        // поэтому независимые завершения не сериализуются на чтении всей очереди.
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            var check = await Owned(id, input.JudgeId);
            if (check.Status != CheckStatus.Accepted) throw Conflict("Завершить можно только принятую работу; повторная правка результата запрещена.");
            if (await db.CheckResults.AnyAsync(r => r.CheckRequestId == id)) throw Conflict("Результат уже записан.");
            var submission = await db.Submissions.FindAsync(check.SubmissionId) ?? throw Missing("Решение");
            // Историческая стоимость берётся только из сохранённого снимка (при создании решения или
            // через RepairLegacyPoints). Текущую цену из «Листка» не подставляем: она может отличаться
            // от исторической, а завершение не должно зависеть от доступности «Листка».
            if (!submission.TaskPointsCaptured)
                throw Conflict("Стоимость задачи ещё не восстановлена. Выполните POST /api/results/legacy-points с исторической стоимостью задачи.");
            if (submission.TaskPoints is < 1 or > 10000) throw Conflict("В снимке задачи указана некорректная стоимость.");
            result = new CheckResult
            {
                CheckRequestId = id,
                IsCorrect = isCorrect,
                PointsAwarded = isCorrect ? submission.TaskPoints : 0,
                Comment = input.Comment?.Trim() ?? ""
            };
            db.CheckResults.Add(result);
            check.Status = CheckStatus.Completed; check.CompletedAt = DateTime.UtcNow;
            submission.Status = SubmissionStatus.Completed;
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        await DispatchQuietly();
        return result;
    }

    public async Task<PhotoFile> PhotoForCheck(int id)
    {
        var filename = await db.CheckRequests.Where(c => c.Id == id).Select(c => c.Submission.PhotoPath).FirstOrDefaultAsync();
        if (filename == null) throw Missing("Фотография или проверка");
        return photos.Open(filename) ?? throw Missing("Фотография");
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
