using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckingService.Tests;

// Массовая и одиночная перепроверки конкурируют за одну работу на PostgreSQL:
// в любом порядке завершения ровно одна новая активная проверка на решение.
public class BulkRecheckConcurrencyTests
{
    [Fact]
    public async Task BulkAndSingleRecheckRace_CreatesExactlyOneActiveRecheckPerSubmission()
    {
        await using var app = await TestApp.CreateDatabase();
        const int count = 50;
        await using (var db = app.Db())
        {
            var submissions = new List<Submission>();
            for (var i = 0; i < count; i++)
            {
                submissions.Add(new Submission
                {
                    TeamId = "team-1", GameName = "Игра", GameId = 1, FormId = 1000 + i, TaskId = 5,
                    Answer = "42", TaskCondition = "Условие", CorrectAnswer = "42",
                    TaskPoints = 7, TaskPointsCaptured = true, Status = SubmissionStatus.Completed
                });
            }
            db.Submissions.AddRange(submissions);
            await db.SaveChangesAsync();
            var checks = submissions.Select(s => new CheckRequest
            {
                SubmissionId = s.Id, Status = CheckStatus.Completed, CompletedAt = DateTime.UtcNow
            }).ToList();
            db.CheckRequests.AddRange(checks);
            await db.SaveChangesAsync();
            db.CheckResults.AddRange(checks.Select(c => new CheckResult
            {
                CheckRequestId = c.Id, IsCorrect = true, PointsAwarded = 7
            }));
            await db.SaveChangesAsync();
            // Цель одиночной гонки — первое решение.
            var targetCheckId = checks[0].Id;
            var targetSubmissionId = submissions[0].Id;

            using var http = app.Start();
            var bulk = http.PostAsJsonAsync("/api/checks/recheck-task",
                new { taskId = 5, moderatorComment = "Массовая перепроверка" });
            var single = http.PostAsJsonAsync($"/api/checks/{targetCheckId}/recheck",
                new { moderatorComment = "Одиночная перепроверка" });
            var bulkResponse = await bulk;
            var singleResponse = await single;
            Assert.Equal(HttpStatusCode.OK, bulkResponse.StatusCode);
            Assert.True(singleResponse.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict,
                $"Неожиданный статус одиночной перепроверки: {singleResponse.StatusCode}");
            var bulkBody = await bulkResponse.Content.ReadFromJsonAsync<JsonElement>();
            var bulkCount = bulkBody.GetProperty("requeued").GetInt32();
            Assert.True(bulkCount is count or count - 1, $"requeued={bulkCount}");

            await using var verify = app.Db();
            var targetChecks = await verify.CheckRequests.AsNoTracking()
                .Where(c => c.SubmissionId == targetSubmissionId).ToListAsync();
            Assert.Equal(2, targetChecks.Count);
            Assert.Single(targetChecks, c => c.Attempt == 2 && c.Status == CheckStatus.Queued);
            Assert.All(await verify.Submissions.AsNoTracking().Where(s => s.TaskId == 5).ToListAsync(),
                s => Assert.Equal(SubmissionStatus.AcceptedForChecking, s.Status));
            Assert.Equal(count, await verify.CheckRequests.AsNoTracking().CountAsync(c => c.Attempt == 2));
        }
    }
}
