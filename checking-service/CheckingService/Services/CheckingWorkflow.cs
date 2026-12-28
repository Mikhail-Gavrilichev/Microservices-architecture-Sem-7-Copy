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
    ILogger<CheckingWorkflow> logger, TimeProvider? timeProvider = null, AssignmentTiming? timing = null)
{
    // Серверные часы для сроков назначения/начала проверки. В тестах подменяется
    // управляемый TimeProvider, чтобы не ждать реальные 10 минут.
    private DateTime ClockNow() => (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
    private AssignmentTiming Timing => timing ?? AssignmentTiming.Default;

    private static BusinessException Bad(string message) => new(400, message);
    private static BusinessException Missing(string name) => new(404, $"{name} не найден(а).");
    private static BusinessException Conflict(string message) => new(409, message);

    // Ресурсоёмкое декодирование фото ограничиваем числом параллельных операций в процессе:
    // растр на 25 млн пикселей — это десятки МБ, и без лимита параллельные загрузки
    // создавали бы неконтролируемую нагрузку. Очереди и инфраструктуры ради этого не вводим.
    private static readonly SemaphoreSlim PhotoDecodeGate = new(2, 2);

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


    public object JudgeView(CheckRequest c)
    {
        // Действующий срок стадии отдаём, пока у работы есть назначение у судьи:
        // для ещё не начатой проверки это дедлайн начала, для Accepted — дедлайн завершения.
        // ServerNow берётся из тех же серверных часов (ClockNow), что и дедлайны:
        // клиент по этой паре калибрует обратный отсчёт, а не доверяет только часам браузера.
        // Для старых строк срок выводится из AssignedAt/AcceptedAt. AssignmentTimeoutMinutes —
        // длительность стадии из серверной конфигурации: клиентский fallback берёт её оттуда,
        // а не держит вторую копию константы.
        var hasStageDeadline = AssignmentTiming.HasStageDeadline(c.Status, c.JudgeId);
        return new
        {
            c.Id, c.SubmissionId, c.JudgeId, c.Status, c.CreatedAt, c.AssignedAt, c.AcceptedAt, c.CompletedAt,
            c.ModeratorComment, c.Attempt, c.LastExpiredJudgeId,
            StartDeadlineAt = hasStageDeadline ? Timing.EffectiveDeadline(c) : null,
            ServerNow = ClockNow(),
            AssignmentTimeoutMinutes = Timing.StartTimeout.TotalMinutes,
            c.Submission.GameName, c.Submission.GameId, c.Submission.FormId, c.Submission.TaskId,
            c.Submission.TaskCondition, c.Submission.Answer, c.Submission.CorrectAnswer,
            c.Submission.IsManual, c.Submission.ManualNote,
            PhotoUrl = c.Submission.PhotoPath == null ? null : $"/api/checks/{c.Id}/photo"
        };
    }

    public Task<IssuedForm[]> IssuedForms(int? id = null, string? teamId = null, int? gameId = null,
        int? taskId = null, CancellationToken cancellationToken = default) =>
        forms.IssuedForms(id, teamId, gameId, taskId, cancellationToken);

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
        var form = (await IssuedForms(input.FormId, input.TeamId.Trim(), input.GameId, input.TaskId, cancellationToken)).SingleOrDefault();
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
        // Фаза 1 (без блокировки строки и транзакции): предварительный просмотр, чтение файла
        // и декодирование изображения под PhotoDecodeGate. Раньше это выполнялось при открытой
        // транзакции и заблокированной строке решения, удерживая их на всё время декодирования.
        // Нарушения, помечающие фото как недействительное, только запоминаются: фактическая
        // пометка выполняется в фазе 2 после повторной проверки состояния под блокировкой,
        // поэтому семантика ответов и переходов статусов прежние.
        var peek = await db.Submissions.AsNoTracking().Where(s => s.Id == id)
            .Select(s => new { s.FormId }).FirstOrDefaultAsync() ?? throw Missing("Решение");
        string? rejectMessage = null;
        var rejectMarksInvalid = true;
        byte[]? bytes = null;
        var extension = "";
        if (input.PhotoFormId != peek.FormId)
        {
            rejectMessage = "Указанный на фотографии FormId не соответствует форме решения.";
        }
        else if (input.File == null)
        {
            rejectMessage = "Передайте файл фотографии.";
            rejectMarksInvalid = false; // как и раньше: отсутствие файла не помечает решение
        }
        else if (input.File.Length is < 1 or > 8_000_000)
        {
            rejectMessage = "Размер фотографии должен быть от 1 байта до 8 МБ.";
        }
        else
        {
            extension = Path.GetExtension(input.File.FileName).ToLowerInvariant();
            if (extension is not (".jpg" or ".jpeg" or ".png"))
            {
                rejectMessage = "Допустимы только JPEG и PNG.";
            }
            else
            {
                await using var source = input.File.OpenReadStream();
                using var buffer = new MemoryStream();
                await source.CopyToAsync(buffer);
                bytes = buffer.ToArray();
                await PhotoDecodeGate.WaitAsync();
                try
                {
                    if (!photos.IsValid(bytes, extension))
                        rejectMessage = "Файл повреждён или его формат не совпадает с расширением JPEG/PNG.";
                }
                catch (BusinessException ex)
                {
                    rejectMessage = ex.Message;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    rejectMessage = "Фотографию не удалось открыть как изображение JPEG/PNG.";
                }
                finally
                {
                    PhotoDecodeGate.Release();
                }
            }
        }

        // Фаза 2 (под блокировкой): актуальное состояние проверяется заново — оно могло
        // измениться, пока шло декодирование в фазе 1.
        Submission submission;
        string? previous;
        var obsoleteFiles = new List<string>();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            submission = await db.LockSubmission(id) ?? throw Missing("Решение");
            if (submission.Status is not (SubmissionStatus.Created or SubmissionStatus.PhotoInvalid or SubmissionStatus.PhotoAttached))
                throw Conflict("Фотографию можно заменить только до принятия решения на проверку.");
            if (rejectMessage != null)
            {
                if (rejectMarksInvalid)
                {
                    submission.Status = SubmissionStatus.PhotoInvalid;
                    await db.SaveChangesAsync();
                    await tx.CommitAsync();
                }
                throw Bad(rejectMessage);
            }

            previous = submission.PhotoPath;
            var filename = photos.Save(bytes!, extension); // GUID-файл одновременно служит идентификатором версии фото.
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

    /// <summary>
    /// Периодическая сверка файлов и БД после аварийного завершения: файл мог остаться
    /// незакоммиченным (запись версии не зафиксирована) или, наоборот, старый файл мог
    /// не удалиться после commit. Удаляются только файлы, не представленные ни в PhotoPath,
    /// ни в истории версий, и старше grace-периода — свежие файлы параллельных загрузок не трогаем.
    /// Повторный вызов безопасен (идемпотентно).
    /// </summary>
    public async Task<int> CleanupOrphanPhotos(TimeSpan grace, CancellationToken cancellationToken = default)
    {
        var referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        referenced.UnionWith(await db.Submissions.AsNoTracking()
            .Where(s => s.PhotoPath != null).Select(s => s.PhotoPath!).ToListAsync(cancellationToken));
        referenced.UnionWith(await db.SubmissionPhotoVersions.AsNoTracking()
            .Select(v => v.FileName).ToListAsync(cancellationToken));
        var cutoff = DateTime.UtcNow - grace;
        var deleted = 0;
        foreach (var file in photos.ListFiles())
        {
            if (referenced.Contains(file.FileName)) continue;
            if (file.LastWriteUtc > cutoff) continue; // ещё может идти параллельная загрузка
            photos.TryDelete(file.FileName);
            deleted++;
        }
        return deleted;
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
