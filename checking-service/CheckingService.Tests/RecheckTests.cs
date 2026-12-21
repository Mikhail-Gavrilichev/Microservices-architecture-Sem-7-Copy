using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckingService.Tests;

// Сценарий «жюри как такси»: фильтр очереди по задаче, комментарий модератора
// и массовая перепроверка всех работ по задаче с сохранением истории результатов.
public class RecheckTests
{
    private static async Task<CheckRequest> AddCompleted(TestApp app, int formId, int taskId, bool isCorrect = true)
    {
        var submission = await app.AddSubmission(SubmissionStatus.Completed, formId: formId, taskId: taskId);
        await using var db = app.Db();
        var check = new CheckRequest
        {
            SubmissionId = submission.Id, Status = CheckStatus.Completed, CompletedAt = DateTime.UtcNow
        };
        db.CheckRequests.Add(check);
        await db.SaveChangesAsync();
        db.CheckResults.Add(new CheckResult
        {
            CheckRequestId = check.Id, IsCorrect = isCorrect, PointsAwarded = isCorrect ? 7 : 0, Comment = "старое"
        });
        await db.SaveChangesAsync();
        return check;
    }

    private static async Task<CheckRequest> AddQueued(TestApp app, int formId, int taskId)
    {
        var submission = await app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId: formId, taskId: taskId);
        await using var db = app.Db();
        var check = new CheckRequest { SubmissionId = submission.Id, Status = CheckStatus.Queued };
        db.CheckRequests.Add(check);
        await db.SaveChangesAsync();
        return check;
    }

    [Fact]
    public async Task Queue_FiltersByTask_AndShowsConditionReminderAndModeratorComment()
    {
        await using var app = await TestApp.CreateDatabase();
        var first = await AddQueued(app, 301, taskId: 5);
        var second = await AddQueued(app, 302, taskId: 6);
        await using (var db = app.Db())
        {
            (await db.CheckRequests.SingleAsync(c => c.Id == first.Id)).ModeratorComment = "Проверить условие";
            await db.SaveChangesAsync();
        }
        using var http = app.Start();

        var filtered = await http.GetFromJsonAsync<JsonElement>("/api/checks/queue?taskId=5");
        Assert.Equal(JsonValueKind.Array, filtered.ValueKind);
        var item = Assert.Single(filtered.EnumerateArray());
        Assert.Equal(first.Id, item.GetProperty("id").GetInt32());
        Assert.Equal("Условие", item.GetProperty("taskCondition").GetString());
        Assert.Equal("42", item.GetProperty("correctAnswer").GetString());
        Assert.Equal("Проверить условие", item.GetProperty("moderatorComment").GetString());
        Assert.Equal(1, item.GetProperty("attempt").GetInt32());
        Assert.False(item.TryGetProperty("teamId", out _));
        Assert.False(item.GetProperty("isManual").GetBoolean());

        var all = await http.GetFromJsonAsync<JsonElement>("/api/checks/queue");
        Assert.Equal(2, all.GetArrayLength());
        Assert.Contains(all.EnumerateArray(), x => x.GetProperty("id").GetInt32() == second.Id);
    }

    [Fact]
    public async Task BulkRecheck_RequeuesOnlyTaskForms_SupersedesOldResults_AndNewCheckCompletes()
    {
        await using var app = await TestApp.CreateDatabase();
        var oldA = await AddCompleted(app, 401, taskId: 5, isCorrect: false);
        var oldB = await AddCompleted(app, 402, taskId: 5, isCorrect: true);
        var otherTask = await AddCompleted(app, 403, taskId: 6, isCorrect: true);
        using var http = app.Start();

        var response = await http.PostAsJsonAsync("/api/checks/recheck-task",
            new { taskId = 5, moderatorComment = "В условии задачи была опечатка" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(5, body.GetProperty("taskId").GetInt32());
        Assert.Equal(2, body.GetProperty("requeued").GetInt32());
        var newIds = body.GetProperty("checkIds").EnumerateArray().Select(x => x.GetInt32()).ToArray();
        Assert.Equal(2, newIds.Length);
        Assert.DoesNotContain(oldA.Id, newIds);
        Assert.DoesNotContain(oldB.Id, newIds);

        await using (var db = app.Db())
        {
            var oldResults = await db.CheckResults.AsNoTracking().Where(r => r.CheckRequestId == oldA.Id || r.CheckRequestId == oldB.Id).ToListAsync();
            Assert.All(oldResults, r => Assert.True(r.IsSuperseded));
            var otherResult = await db.CheckResults.AsNoTracking().SingleAsync(r => r.CheckRequestId == otherTask.Id);
            Assert.False(otherResult.IsSuperseded);
            var newChecks = await db.CheckRequests.AsNoTracking().Where(c => newIds.Contains(c.Id)).ToListAsync();
            Assert.All(newChecks, c =>
            {
                Assert.Equal(CheckStatus.Queued, c.Status);
                Assert.Equal("В условии задачи была опечатка", c.ModeratorComment);
                Assert.Equal(2, c.Attempt);
                Assert.Null(c.JudgeId);
            });
            var submissions = await db.Submissions.AsNoTracking()
                .Where(s => s.TaskId == 5).ToListAsync();
            Assert.All(submissions, s => Assert.Equal(SubmissionStatus.AcceptedForChecking, s.Status));
        }

        var queue = await http.GetFromJsonAsync<JsonElement>("/api/checks/queue?taskId=5");
        Assert.Equal(2, queue.GetArrayLength());
        Assert.All(queue.EnumerateArray(), x =>
        {
            Assert.Equal("В условии задачи была опечатка", x.GetProperty("moderatorComment").GetString());
            Assert.Equal(2, x.GetProperty("attempt").GetInt32());
        });

        var judge = await app.AddJudge();
        var checkId = newIds[0];
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync($"/api/checks/{checkId}/assign", new { judgeId = judge.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync($"/api/checks/{checkId}/accept", new { judgeId = judge.Id })).StatusCode);
        var complete = await http.PostAsJsonAsync($"/api/checks/{checkId}/complete",
            new { judgeId = judge.Id, isCorrect = true, comment = "перепроверено" });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);

        await using (var db = app.Db())
        {
            var superseded = await db.CheckResults.AsNoTracking().SingleAsync(r => r.CheckRequestId == oldA.Id);
            Assert.True(superseded.IsSuperseded);
            var fresh = await db.CheckResults.AsNoTracking().SingleAsync(r => r.CheckRequestId == checkId);
            Assert.False(fresh.IsSuperseded);
            Assert.True(fresh.IsCorrect);
            Assert.Equal(7, fresh.PointsAwarded);
        }
        var results = await http.GetFromJsonAsync<JsonElement>("/api/results");
        Assert.Contains(results.EnumerateArray(), r => r.GetProperty("isSuperseded").GetBoolean());
    }

    [Fact]
    public async Task SingleRecheck_RequiresCommentAndCompletedCheck()
    {
        await using var app = await TestApp.CreateDatabase();
        var completed = await AddCompleted(app, 501, taskId: 5);
        var queued = await AddQueued(app, 502, taskId: 5);
        using var http = app.Start();

        var blank = await http.PostAsJsonAsync($"/api/checks/{completed.Id}/recheck", new { moderatorComment = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, blank.StatusCode);
        var notCompleted = await http.PostAsJsonAsync($"/api/checks/{queued.Id}/recheck",
            new { moderatorComment = "Апелляция команды" });
        Assert.Equal(HttpStatusCode.Conflict, notCompleted.StatusCode);

        var recheck = await http.PostAsJsonAsync($"/api/checks/{completed.Id}/recheck",
            new { moderatorComment = "Апелляция команды" });
        Assert.Equal(HttpStatusCode.OK, recheck.StatusCode);
        var body = await recheck.Content.ReadFromJsonAsync<JsonElement>();
        var newCheckId = body.GetProperty("id").GetInt32();
        Assert.NotEqual(completed.Id, newCheckId);
        Assert.Equal("Апелляция команды", body.GetProperty("moderatorComment").GetString());
        Assert.Equal("Queued", body.GetProperty("status").GetString());
        Assert.Equal(2, body.GetProperty("attempt").GetInt32());

        var admin = app.CreateAnonymousClient();
        admin.DefaultRequestHeaders.Add("X-Organizer-Key", TestApp.TestOrganizerApiKey);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateAnonymousClient().PostAsJsonAsync($"/api/checks/{completed.Id}/recheck",
                new { moderatorComment = "Без ключа" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateAnonymousClient().PostAsJsonAsync("/api/checks/recheck-task",
                new { taskId = 5, moderatorComment = "Без ключа" })).StatusCode);
    }
}
