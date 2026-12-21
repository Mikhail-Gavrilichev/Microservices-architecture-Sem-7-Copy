using System.Data;
using System.Security.Cryptography;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Services;

public record ManualSubmissionResult(Submission Submission, CheckRequest Check, bool IsReplay = false);

public partial class CheckingWorkflow
{
    private async Task<(byte[] Bytes, string Extension)> ReadManualPhoto(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length is < 1 or > 8_000_000)
            throw Bad("Размер фотографии должен быть от 1 байта до 8 МБ.");
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (extension is not (".jpg" or ".jpeg" or ".png"))
            throw Bad("Допустимы только JPEG и PNG.");
        await using var source = file.OpenReadStream();
        using var buffer = new MemoryStream();
        await source.CopyToAsync(buffer, cancellationToken);
        var bytes = buffer.ToArray();
        await PhotoDecodeGate.WaitAsync(cancellationToken);
        try
        {
            if (!photos.IsValid(bytes, extension))
                throw Bad("Файл повреждён или его формат не совпадает с расширением JPEG/PNG.");
        }
        catch (BusinessException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw Bad("Фотографию не удалось открыть как изображение JPEG/PNG.");
        }
        finally
        {
            PhotoDecodeGate.Release();
        }
        return (bytes, extension);
    }

    public async Task<ManualSubmissionResult> CreateManual(ManualSubmissionRequest input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.TeamId) || string.IsNullOrWhiteSpace(input.Answer))
            throw Bad("TeamId и ответ обязательны.");
        var team = input.TeamId.Trim();
        var idempotencyKey = string.IsNullOrWhiteSpace(input.IdempotencyKey) ? null : input.IdempotencyKey.Trim();
        string? photoHash = null;
        if (idempotencyKey != null)
        {
            // Повтор после потери ответа: квитанция уже в БД, к «Листку» не обращаемся.
            var replayed = await db.Submissions.AsNoTracking()
                .SingleOrDefaultAsync(s => s.ManualIdempotencyKey == idempotencyKey, cancellationToken);
            if (replayed != null)
            {
                if (input.Photo != null)
                {
                    await using var source = input.Photo.OpenReadStream();
                    using var sha = SHA256.Create();
                    photoHash = Convert.ToHexString(await sha.ComputeHashAsync(source, cancellationToken)).ToLowerInvariant();
                }
                var sameOperation = replayed.TeamId == team && replayed.GameId == input.GameId
                    && replayed.TaskId == input.TaskId && replayed.Answer == input.Answer.Trim()
                    && replayed.ManualNote == (input.Note?.Trim() ?? "")
                    && replayed.ManualPhotoHash == photoHash;
                if (!sameOperation)
                    throw Conflict("Ключ идемпотентности уже использован для другой операции ручного ввода.");
                var existingCheck = await db.CheckRequests.AsNoTracking().OrderBy(c => c.Id)
                    .FirstOrDefaultAsync(c => c.SubmissionId == replayed.Id, cancellationToken)
                    ?? throw Conflict("Для сохранённой ручной работы не найдена проверка.");
                return new ManualSubmissionResult(replayed, existingCheck, IsReplay: true);
            }
        }
        // Ручной поиск ограничивается командой, игрой и задачей ещё в «Листке», а не в памяти.
        var issued = await IssuedForms(null, team, input.GameId, input.TaskId, cancellationToken);
        var matches = issued.Where(f => f.TeamId == team && f.GameId == input.GameId && f.TaskId == input.TaskId).Take(2).ToList();
        if (matches.Count == 0)
            throw Bad("Выданная форма для указанной команды, игры и задачи не найдена.");
        if (matches.Count > 1)
            throw Bad("Найдено несколько выданных форм; ручной ввод неоднозначен.");
        var form = matches[0];

        if (await db.Submissions.AsNoTracking().AnyAsync(s =>
            s.FormId == form.FormId && s.GameName != null, cancellationToken))
            throw Conflict("Решение по этой форме уже существует.");

        var task = await forms.GetTask(form.TaskId, cancellationToken);
        if (task.Points is < 1 or > 10000)
            throw new BusinessException(502, "Сервис форм вернул некорректную стоимость задачи.");

        string? filename = null;
        if (input.Photo != null)
        {
            var (bytes, extension) = await ReadManualPhoto(input.Photo, cancellationToken);
            photoHash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            filename = photos.Save(bytes, extension);
        }

        Submission submission;
        CheckRequest check;
        try
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            submission = new Submission
            {
                TeamId = form.TeamId, GameName = form.GameName, GameId = form.GameId, FormId = form.FormId,
                TaskId = form.TaskId, Answer = input.Answer.Trim(),
                TaskCondition = task.Condition, CorrectAnswer = task.CorrectAnswer,
                TaskPoints = task.Points, TaskPointsCaptured = true,
                IsManual = true, ManualNote = input.Note?.Trim() ?? "",
                ManualIdempotencyKey = idempotencyKey, ManualPhotoHash = photoHash,
                PhotoPath = filename, PhotoFormId = filename == null ? null : form.FormId,
                Status = SubmissionStatus.AcceptedForChecking
            };
            db.Submissions.Add(submission);
            await db.SaveChangesAsync(cancellationToken);
            if (filename != null)
                db.SubmissionPhotoVersions.Add(new SubmissionPhotoVersion
                {
                    SubmissionId = submission.Id, FileName = filename, CreatedAt = DateTime.UtcNow
                });
            check = new CheckRequest { SubmissionId = submission.Id, Status = CheckStatus.Queued };
            db.CheckRequests.Add(check);
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        catch
        {
            if (filename != null) photos.TryDelete(filename);
            throw;
        }
        await DispatchQuietly();
        return new ManualSubmissionResult(submission, check);
    }
}
