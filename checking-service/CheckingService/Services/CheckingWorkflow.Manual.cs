using System.Data;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Services;

public record ManualSubmissionResult(Submission Submission, CheckRequest Check);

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
        return (bytes, extension);
    }

    public async Task<ManualSubmissionResult> CreateManual(ManualSubmissionRequest input, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(input.TeamId) || string.IsNullOrWhiteSpace(input.Answer))
            throw Bad("TeamId и ответ обязательны.");
        var team = input.TeamId.Trim();
        var issued = await IssuedForms(cancellationToken: cancellationToken);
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
