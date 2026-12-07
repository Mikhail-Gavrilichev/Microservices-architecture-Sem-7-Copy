using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckingService.Tests;

// Регрессия P1: отсутствующий вердикт не превращается в незачёт и не меняет состояние работы.
public class CompleteRequestTests
{
    [Fact]
    public async Task Complete_RequiresIsCorrect_AndAcceptsExplicitFalse()
    {
        await using var app = await TestApp.CreateDatabase();
        var submission = await app.AddSubmission(SubmissionStatus.AcceptedForChecking);
        var judge = await app.AddJudge();
        int checkId;
        await using (var db = app.Db())
        {
            var check = new CheckRequest
            {
                SubmissionId = submission.Id,
                JudgeId = judge.Id,
                Status = CheckStatus.Accepted,
                AssignedAt = DateTime.UtcNow
            };
            db.CheckRequests.Add(check);
            await db.SaveChangesAsync();
            checkId = check.Id;
        }
        var http = app.Start();

        var missingVerdict = await http.PostAsJsonAsync($"/api/checks/{checkId}/complete",
            new { judgeId = judge.Id, comment = "" });
        Assert.Equal(HttpStatusCode.BadRequest, missingVerdict.StatusCode);

        await using (var db = app.Db())
        {
            var check = await db.CheckRequests.AsNoTracking().SingleAsync(x => x.Id == checkId);
            var savedSubmission = await db.Submissions.AsNoTracking().SingleAsync(x => x.Id == submission.Id);
            Assert.Equal(CheckStatus.Accepted, check.Status);
            Assert.Equal(SubmissionStatus.AcceptedForChecking, savedSubmission.Status);
            Assert.Empty(await db.CheckResults.ToListAsync());
        }

        var explicitFalse = await http.PostAsJsonAsync($"/api/checks/{checkId}/complete",
            new { judgeId = judge.Id, isCorrect = false, comment = "" });
        Assert.Equal(HttpStatusCode.OK, explicitFalse.StatusCode);
        var result = await explicitFalse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(result.GetProperty("isCorrect").GetBoolean());
        Assert.Equal(0, result.GetProperty("pointsAwarded").GetInt32());

        await using (var db = app.Db())
        {
            var check = await db.CheckRequests.AsNoTracking().SingleAsync(x => x.Id == checkId);
            var savedSubmission = await db.Submissions.AsNoTracking().SingleAsync(x => x.Id == submission.Id);
            var savedResult = await db.CheckResults.AsNoTracking().SingleAsync(x => x.CheckRequestId == checkId);
            Assert.Equal(CheckStatus.Completed, check.Status);
            Assert.Equal(SubmissionStatus.Completed, savedSubmission.Status);
            Assert.False(savedResult.IsCorrect);
            Assert.Equal(0, savedResult.PointsAwarded);
        }
    }
}
