using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckingService.Tests;

// Регрессия P1: чтение результатов не зависит от «Листка» и не меняет БД;
// восстановление баллов старых записей — отдельная явная и повторяемая операция.
public class LegacyResultsTests
{
    private const int LegacyTask = 5;

    private static async Task<CheckResult> AddResult(TestApp app, bool isCorrect, int points, bool pointsCaptured, int formId)
    {
        var submission = await app.AddSubmission(SubmissionStatus.Completed, formId, LegacyTask,
            points: pointsCaptured ? 7 : 1, pointsCaptured: pointsCaptured);
        var judge = await app.AddJudge();
        await using var db = app.Db();
        var check = new CheckRequest { SubmissionId = submission.Id, JudgeId = judge.Id, Status = CheckStatus.Completed, CompletedAt = DateTime.UtcNow };
        db.CheckRequests.Add(check);
        await db.SaveChangesAsync();
        var result = new CheckResult { CheckRequestId = check.Id, IsCorrect = isCorrect, PointsAwarded = points };
        db.CheckResults.Add(result);
        await db.SaveChangesAsync();
        return result;
    }

    private static async Task<string> Snapshot(TestApp app)
    {
        await using var db = app.Db();
        var submissions = await db.Submissions.AsNoTracking().OrderBy(s => s.Id)
            .Select(s => new { s.Id, s.TaskPoints, s.TaskPointsCaptured, s.Status }).ToListAsync();
        var results = await db.CheckResults.AsNoTracking().OrderBy(r => r.Id)
            .Select(r => new { r.Id, r.IsCorrect, r.PointsAwarded, r.Comment, r.CreatedAt }).ToListAsync();
        return JsonSerializer.Serialize(new { submissions, results });
    }

    private static async Task<Dictionary<int, int>> PointsById(TestApp app)
    {
        await using var db = app.Db();
        return await db.CheckResults.AsNoTracking().ToDictionaryAsync(r => r.Id, r => r.PointsAwarded);
    }

    [Fact]
    public async Task MixedResults_AreReadWithStoppedGameForms_AndGetDoesNotChangeDatabase()
    {
        await using var app = await TestApp.CreateDatabase();
        var legacy = await AddResult(app, isCorrect: true, points: 1, pointsCaptured: false, formId: 201);
        var modern = await AddResult(app, isCorrect: true, points: 7, pointsCaptured: true, formId: 202);
        var http = app.Start();       // «Листок» остановлен (закрытый порт)
        var before = await Snapshot(app);

        var list = await http.GetAsync("/api/results");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var items = (await list.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray()
            .ToDictionary(x => x.GetProperty("id").GetInt32(), x => x.GetProperty("pointsAwarded").GetInt32());
        Assert.Equal(2, items.Count);
        Assert.Equal(1, items[legacy.Id]);       // возвращается сохранённое значение, без пересчёта
        Assert.Equal(7, items[modern.Id]);

        var single = await http.GetAsync($"/api/results/{legacy.Id}");
        Assert.Equal(HttpStatusCode.OK, single.StatusCode);
        Assert.Equal(1, (await single.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("pointsAwarded").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/results/{modern.Id}")).StatusCode);

        Assert.Equal(before, await Snapshot(app));
    }

    [Fact]
    public async Task LegacyPointsRepair_RequiresOrganizerKeyWhenConfigured()
    {
        await using var app = await TestApp.CreateDatabase();
        var legacy = await AddResult(app, isCorrect: true, points: 1, pointsCaptured: false, formId: 250);
        const string organizerKey = "test-organizer-key";
        using var authorized = app.Start(organizerApiKey: organizerKey);
        Assert.NotNull(authorized.BaseAddress);
        using var http = app.CreateAnonymousClient();
        var before = await Snapshot(app);

        var participantCall = await http.PostAsJsonAsync("/api/results/legacy-points", new { taskId = LegacyTask, points = 9 });
        Assert.Equal(HttpStatusCode.Unauthorized, participantCall.StatusCode);
        Assert.Equal(before, await Snapshot(app));

        using var wrongKeyRequest = new HttpRequestMessage(HttpMethod.Post, "/api/results/legacy-points")
        {
            Content = JsonContent.Create(new { taskId = LegacyTask, points = 9 })
        };
        wrongKeyRequest.Headers.Add("X-Organizer-Key", "wrong-key");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(wrongKeyRequest)).StatusCode);
        Assert.Equal(before, await Snapshot(app));

        using var organizerRequest = new HttpRequestMessage(HttpMethod.Post, "/api/results/legacy-points")
        {
            Content = JsonContent.Create(new { taskId = LegacyTask, points = 9 })
        };
        organizerRequest.Headers.Add("X-Organizer-Key", organizerKey);
        var authorizedResponse = await http.SendAsync(organizerRequest);
        Assert.Equal(HttpStatusCode.OK, authorizedResponse.StatusCode);
        var response = await authorizedResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, response.GetProperty("repaired").GetInt32());
        var points = await PointsById(app);
        Assert.Equal(9, points[legacy.Id]);
    }

    [Fact]
    public async Task LegacyPointsRepair_IsExplicitAndRepeatable()
    {
        await using var app = await TestApp.CreateDatabase();
        var legacyCorrect = await AddResult(app, isCorrect: true, points: 1, pointsCaptured: false, formId: 301);
        var legacyWrong = await AddResult(app, isCorrect: false, points: 1, pointsCaptured: false, formId: 302);
        var modern = await AddResult(app, isCorrect: true, points: 7, pointsCaptured: true, formId: 303);
        var http = app.Start();

        var invalid = await http.PostAsJsonAsync("/api/results/legacy-points", new { taskId = LegacyTask, points = 0 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        // Историческая стоимость задаётся явно в запросе и не зависит от доступности «Листка».
        var repair = await http.PostAsJsonAsync("/api/results/legacy-points", new { taskId = LegacyTask, points = 9 });
        Assert.Equal(HttpStatusCode.OK, repair.StatusCode);
        Assert.Equal(2, (await repair.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repaired").GetInt32());
        var points = await PointsById(app);
        Assert.Equal(9, points[legacyCorrect.Id]);
        Assert.Equal(0, points[legacyWrong.Id]);
        Assert.Equal(7, points[modern.Id]);
        await using (var db = app.Db())
            Assert.True(await db.Submissions.AllAsync(s => s.TaskPointsCaptured));

        // Повтор безопасен: восстановленные записи не пересчитываются даже с другой ценой.
        var after = await Snapshot(app);
        var repeat = await http.PostAsJsonAsync("/api/results/legacy-points", new { taskId = LegacyTask, points = 3 });
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(0, (await repeat.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repaired").GetInt32());
        Assert.Equal(after, await Snapshot(app));
    }

    // Регрессия P2: старое незавершённое принятое решение (Accepted, без снимка стоимости и без результата)
    // восстанавливается через legacy-points и завершается без «Листка» по исторической стоимости.
    [Fact]
    public async Task UncompletedAcceptedSubmission_RepairThenComplete_UsesHistoricalPoints()
    {
        await using var app = await TestApp.CreateDatabase();
        var submission = await app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId: 401, LegacyTask,
            points: 1, pointsCaptured: false);
        var judge = await app.AddJudge();
        int checkId;
        await using (var db = app.Db())
        {
            var check = new CheckRequest
            {
                SubmissionId = submission.Id, JudgeId = judge.Id,
                Status = CheckStatus.Accepted, AssignedAt = DateTime.UtcNow
            };
            db.CheckRequests.Add(check);
            await db.SaveChangesAsync();
            checkId = check.Id;
        }
        var http = app.Start(); // «Листок» остановлен

        // До восстановления завершение отклоняется 409 (не 502 от «Листка» и не случайной ценой).
        var beforeRepair = await http.PostAsJsonAsync($"/api/checks/{checkId}/complete",
            new { judgeId = judge.Id, isCorrect = true, comment = "" });
        Assert.Equal(HttpStatusCode.Conflict, beforeRepair.StatusCode);

        var repair = await http.PostAsJsonAsync("/api/results/legacy-points", new { taskId = LegacyTask, points = 9 });
        Assert.Equal(HttpStatusCode.OK, repair.StatusCode);
        Assert.Equal(1, (await repair.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repaired").GetInt32());
        await using (var db = app.Db())
        {
            var s = await db.Submissions.SingleAsync(x => x.Id == submission.Id);
            Assert.True(s.TaskPointsCaptured);
            Assert.Equal(9, s.TaskPoints);
        }

        // Завершение без «Листка» использует сохранённую историческую стоимость (9), а не текущую.
        var complete = await http.PostAsJsonAsync($"/api/checks/{checkId}/complete",
            new { judgeId = judge.Id, isCorrect = true, comment = "" });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        await using (var db = app.Db())
        {
            var result = await db.CheckResults.SingleAsync(r => r.CheckRequestId == checkId);
            Assert.Equal(9, result.PointsAwarded);
            Assert.Equal(SubmissionStatus.Completed, (await db.Submissions.SingleAsync(x => x.Id == submission.Id)).Status);
        }

        // Повторное восстановление ничего не меняет.
        var before = await Snapshot(app);
        var repeat = await http.PostAsJsonAsync("/api/results/legacy-points", new { taskId = LegacyTask, points = 3 });
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(0, (await repeat.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("repaired").GetInt32());
        Assert.Equal(before, await Snapshot(app));
    }
}
