using System.Data;
using CheckingService.Data;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Services;

public partial class CheckingWorkflow
{
    public async Task<CheckRequest> CreateCheck(int submissionId)
    {
        var submission = await db.Submissions.FindAsync(submissionId) ?? throw Missing("Решение");
        if (submission.Status != SubmissionStatus.AcceptedForChecking) throw Conflict("Проверка создаётся только после подтверждения фотографии.");
        var existing = await db.CheckRequests.OrderByDescending(c => c.Id).FirstOrDefaultAsync(c => c.SubmissionId == submissionId);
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
            if (isAvailable)
            {
                // Судью снова включили в доступные — он вернулся: снимаем исключения из-за
                // истёкших назначений, чтобы диспетчер мог снова давать ему эти работы.
                var staleExclusions = await db.CheckRequests
                    .Where(c => c.LastExpiredJudgeId == id && c.JudgeId == null)
                    .ToListAsync();
                foreach (var stale in staleExclusions) stale.LastExpiredJudgeId = null;
            }
            if (!isAvailable)
            {
                var active = await db.CheckRequests.Where(c => c.JudgeId == id &&
                    (c.Status == CheckStatus.Assigned || c.Status == CheckStatus.Accepted || c.Status == CheckStatus.Escalated))
                    .ToListAsync();
                foreach (var check in active)
                {
                    check.JudgeId = null;
                    check.AssignedAt = null;
                    check.AcceptedAt = null;
                    check.StartDeadlineAt = null;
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
        var assignedAt = ClockNow();
        check.JudgeId = judgeId; check.AssignedAt = assignedAt;
        // Ручное назначение организатора — явное решение: исключение прежнего судьи снимается.
        check.LastExpiredJudgeId = null;
        check.StartDeadlineAt = assignedAt.Add(Timing.StartTimeout);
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
        // Проверка началась: вместо дедлайна начала действует дедлайн завершения.
        // Принятая, но не завершённая работа (оборвавшийся complete, ошибка стоимости
        // задачи) не висит на судье вечно: по истечении этой стадии она освободится,
        // если судья не продлит срок и не завершит проверку.
        var acceptedAt = ClockNow();
        check.AcceptedAt = acceptedAt;
        check.StartDeadlineAt = acceptedAt.Add(Timing.StartTimeout);
        check.LastExpiredJudgeId = null;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return check;
    }

    /// <summary>
    /// Продлить срок текущей стадии ещё на таймаут от текущего серверного времени.
    /// Доступно только судье, которому работа назначена сейчас (Owned — под блокировкой
    /// строки судьи, тем же порядком, что Accept и автоматическое освобождение): если
    /// освобождение уже закоммитилось или работу переназначили, запрос получит 409 и
    /// новое назначение не изменится; если продление закоммитилось раньше, освобождение
    /// со старым снимком дедлайна не пройдёт. Новый срок считается от «сейчас», а не
    /// от старого дедлайна, поэтому повторный запрос не суммирует периоды.
    /// </summary>
    public async Task<CheckRequest> ExtendStartDeadline(int id, int judgeId)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var check = await Owned(id, judgeId);
        if (!AssignmentTiming.HasStageDeadline(check.Status, check.JudgeId))
            throw Conflict("Продлить срок можно только для назначенной работы на стадии ожидания начала или завершения.");
        check.StartDeadlineAt = ClockNow().Add(Timing.StartTimeout);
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
            if (check.Status != CheckStatus.Assigned && check.Status != CheckStatus.Accepted)
                throw Conflict("Отказаться можно только от назначенной или принятой, но ещё не завершённой работы.");
            // После отказа работа становится Escalated и назначается свободному старшему
            // (у принятой старшим работы — другому старшему). Отказ после Accept — путь
            // судьи, застрявшего между accept и неудавшимся complete, без организатора.
            check.Status = CheckStatus.Escalated;
            check.JudgeId = null; check.AssignedAt = null; check.AcceptedAt = null; check.StartDeadlineAt = null;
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
                var assignedAt = ClockNow();
                check.JudgeId = seniorId.Value; check.AssignedAt = assignedAt;
                check.LastExpiredJudgeId = null;
                check.StartDeadlineAt = assignedAt.Add(Timing.StartTimeout);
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
            check.Status = CheckStatus.Completed; check.CompletedAt = ClockNow(); check.StartDeadlineAt = null;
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

    public async Task<PhotoFile> PhotoForHistory(int submissionId, string version)
    {
        var exists = await db.SubmissionPhotoVersions.AsNoTracking()
            .AnyAsync(v => v.SubmissionId == submissionId && v.FileName == version);
        if (!exists) throw Missing("Фотография");
        return photos.Open(version) ?? throw Missing("Фотография");
    }

    private async Task<CheckRequest> RequeueCompleted(CheckRequest old, Submission submission, string comment)
    {
        var oldResult = await db.CheckResults.FirstOrDefaultAsync(r => r.CheckRequestId == old.Id);
        if (oldResult != null) oldResult.IsSuperseded = true;
        var attempt = await db.CheckRequests.Where(c => c.SubmissionId == old.SubmissionId)
            .MaxAsync(c => (int?)c.Attempt) ?? old.Attempt;
        var next = new CheckRequest
        {
            SubmissionId = old.SubmissionId,
            Status = CheckStatus.Queued,
            ModeratorComment = comment,
            Attempt = Math.Max(old.Attempt, attempt) + 1
        };
        db.CheckRequests.Add(next);
        submission.Status = SubmissionStatus.AcceptedForChecking;
        await db.SaveChangesAsync();
        return next;
    }

    public async Task<CheckRequest> Recheck(int id, string? moderatorComment)
    {
        if (string.IsNullOrWhiteSpace(moderatorComment))
            throw Bad("Комментарий модератора обязателен для перепроверки.");
        var comment = moderatorComment.Trim();
        var submissionId = await db.CheckRequests.AsNoTracking()
            .Where(c => c.Id == id).Select(c => (int?)c.SubmissionId).FirstOrDefaultAsync()
            ?? throw Missing("Запрос на проверку");
        CheckRequest next;
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            // Общая блокировка решения сериализует одиночную и массовую перепроверку в едином порядке.
            var submission = await db.LockSubmission(submissionId) ?? throw Missing("Решение");
            var check = await db.CheckRequests.SingleOrDefaultAsync(c => c.Id == id)
                ?? throw Missing("Запрос на проверку");
            if (check.Status != CheckStatus.Completed)
                throw Conflict("Перепроверить можно только завершённую работу.");
            if (await db.CheckRequests.AnyAsync(c => c.SubmissionId == check.SubmissionId && c.Id > check.Id))
                throw Conflict("Для этой работы уже создана более новая проверка.");
            next = await RequeueCompleted(check, submission, comment);
            await tx.CommitAsync();
        }
        await DispatchQuietly();
        return next;
    }

    public async Task<(int TaskId, int Requeued, int[] CheckIds)> RecheckTask(int taskId, string? moderatorComment)
    {
        if (taskId < 1) throw Bad("Укажите задачу.");
        if (string.IsNullOrWhiteSpace(moderatorComment))
            throw Bad("Комментарий модератора обязателен для массовой перепроверки.");
        var comment = moderatorComment.Trim();
        var created = new List<CheckRequest>();
        await using (var tx = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            // Пакетно вместо запроса и SaveChanges на каждую работу: одна блокирующая выборка
            // всех завершённых решений задачи (тот же LockSubmission-порядок по Id, поэтому
            // одиночная перепроверка сериализуется на той же строке и не может создать вторую
            // активную проверку), затем по одному чтению проверок и результатов и одно сохранение.
            var submissions = await db.Submissions.FromSqlInterpolated($"""
                SELECT * FROM "Submissions"
                WHERE "TaskId" = {taskId} AND "Status" = 'Completed'
                ORDER BY "Id"
                FOR UPDATE
                """).ToListAsync();
            if (submissions.Count > 0)
            {
                var submissionIds = submissions.Select(s => s.Id).ToList();
                var checks = await db.CheckRequests.AsNoTracking()
                    .Where(c => submissionIds.Contains(c.SubmissionId)).ToListAsync();
                var latestBySubmission = checks
                    .GroupBy(c => c.SubmissionId)
                    .ToDictionary(g => g.Key, g => g.MaxBy(c => c.Id)!);
                var maxAttemptBySubmission = checks
                    .GroupBy(c => c.SubmissionId)
                    .ToDictionary(g => g.Key, g => g.Max(c => c.Attempt));
                var latestCompletedIds = latestBySubmission.Values
                    .Where(c => c.Status == CheckStatus.Completed).Select(c => c.Id).ToList();
                var superseded = await db.CheckResults
                    .Where(r => latestCompletedIds.Contains(r.CheckRequestId)).ToListAsync();
                foreach (var result in superseded) result.IsSuperseded = true;

                foreach (var submission in submissions)
                {
                    if (!latestBySubmission.TryGetValue(submission.Id, out var latest)
                        || latest.Status != CheckStatus.Completed) continue;
                    var next = new CheckRequest
                    {
                        SubmissionId = submission.Id,
                        Status = CheckStatus.Queued,
                        ModeratorComment = comment,
                        Attempt = Math.Max(latest.Attempt, maxAttemptBySubmission[submission.Id]) + 1
                    };
                    db.CheckRequests.Add(next);
                    created.Add(next);
                    submission.Status = SubmissionStatus.AcceptedForChecking;
                }
                await db.SaveChangesAsync();
            }
            await tx.CommitAsync();
        }
        if (created.Count > 0) await DispatchQuietly();
        return (taskId, created.Count, created.Select(c => c.Id).ToArray());
    }

}
