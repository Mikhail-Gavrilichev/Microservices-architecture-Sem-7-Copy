using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckingService.Tests;

public class CheckAuthorizationTests
{
    [Fact]
    public async Task AnonymousParticipant_CannotReadAnswerOrChangeCheckOrScores()
    {
        await using var app = await TestApp.CreateDatabase();
        var acceptedSubmission = await app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId: 601);
        var queuedSubmission = await app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId: 602);
        var judge = await app.AddJudge(available: false);
        CheckRequest accepted;
        CheckRequest queued;
        await using (var db = app.Db())
        {
            accepted = new CheckRequest
            {
                SubmissionId = acceptedSubmission.Id, JudgeId = judge.Id,
                Status = CheckStatus.Accepted, AssignedAt = DateTime.UtcNow
            };
            queued = new CheckRequest { SubmissionId = queuedSubmission.Id, Status = CheckStatus.Queued };
            db.CheckRequests.AddRange(accepted, queued);
            await db.SaveChangesAsync();
        }

        using var authorized = app.Start(organizerApiKey: "authorization-test-key");
        using var participant = app.CreateAnonymousClient();
        using var wrongKey = app.CreateAnonymousClient();
        wrongKey.DefaultRequestHeaders.Add("X-Organizer-Key", "not-the-key");

        Assert.Equal(HttpStatusCode.Unauthorized, (await participant.GetAsync("/api/checks/queue")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await participant.GetAsync($"/api/checks/{accepted.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await participant.GetAsync($"/api/checks/{accepted.Id}/photo")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await participant.GetAsync($"/api/judges/{judge.Id}/checks")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await participant.GetAsync("/api/judges")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await participant.GetAsync("/api/results")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await participant.GetAsync("/api/results/1")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await wrongKey.GetAsync($"/api/checks/{accepted.Id}")).StatusCode);

        var createCheck = await participant.PostAsJsonAsync("/api/checks", new { submissionId = acceptedSubmission.Id });
        Assert.Equal(HttpStatusCode.Unauthorized, createCheck.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await participant.PostAsJsonAsync($"/api/checks/{queued.Id}/assign", new { judgeId = judge.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await participant.PostAsJsonAsync($"/api/checks/{accepted.Id}/accept", new { judgeId = judge.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await participant.PostAsJsonAsync($"/api/checks/{accepted.Id}/decline", new { judgeId = judge.Id })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await participant.PostAsync($"/api/checks/{queued.Id}/escalate", content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await participant.PostAsJsonAsync($"/api/checks/{accepted.Id}/complete",
                new { judgeId = judge.Id, isCorrect = true, comment = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await participant.PostAsJsonAsync("/api/judges", new { name = "Посторонний", role = "Judge", isAvailable = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await participant.PutAsJsonAsync($"/api/judges/{judge.Id}/availability", new { isAvailable = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await participant.PostAsJsonAsync("/api/results/legacy-points", new { taskId = acceptedSubmission.TaskId, points = 99 })).StatusCode);

        await using (var db = app.Db())
        {
            var savedChecks = await db.CheckRequests.AsNoTracking().OrderBy(c => c.Id).ToListAsync();
            Assert.Equal(2, savedChecks.Count);
            Assert.Equal(CheckStatus.Accepted, savedChecks.Single(c => c.Id == accepted.Id).Status);
            Assert.Equal(judge.Id, savedChecks.Single(c => c.Id == accepted.Id).JudgeId);
            Assert.Equal(CheckStatus.Queued, savedChecks.Single(c => c.Id == queued.Id).Status);
            Assert.Null(savedChecks.Single(c => c.Id == queued.Id).JudgeId);
            Assert.Empty(await db.CheckResults.ToListAsync());
            Assert.False((await db.Judges.AsNoTracking().SingleAsync(j => j.Id == judge.Id)).IsAvailable);
        }

        var permitted = await authorized.GetAsync($"/api/checks/{accepted.Id}");
        Assert.Equal(HttpStatusCode.OK, permitted.StatusCode);
        var judgeView = await permitted.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("42", judgeView.GetProperty("correctAnswer").GetString());
    }

    [Fact]
    public async Task PublicSubmissionViews_OmitCorrectAnswer()
    {
        await using var app = await TestApp.CreateDatabase();
        var submission = await app.AddSubmission();
        using var authorized = app.Start();
        Assert.NotNull(authorized.BaseAddress);
        using var http = app.CreateAnonymousClient();
        var single = await http.GetAsync($"/api/submissions/{submission.Id}");
        Assert.Equal(HttpStatusCode.OK, single.StatusCode);
        var singleJson = await single.Content.ReadAsStringAsync();
        Assert.DoesNotContain("correctAnswer", singleJson, StringComparison.OrdinalIgnoreCase);

        var list = await http.GetAsync("/api/submissions");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var listJson = await list.Content.ReadAsStringAsync();
        Assert.DoesNotContain("correctAnswer", listJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PrivilegedRoutes_FailClosedWhenKeyIsNotConfigured()
    {
        await using var app = await TestApp.CreateDatabase();
        _ = app.Start(organizerApiKey: null);
        using var anonymous = app.CreateAnonymousClient();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await anonymous.GetAsync("/api/checks/queue")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await anonymous.GetAsync("/api/results")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable,
            (await anonymous.PostAsJsonAsync("/api/results/legacy-points", new { taskId = 5, points = 9 })).StatusCode);
    }
}
