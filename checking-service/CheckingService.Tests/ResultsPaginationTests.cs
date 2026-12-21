using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckingService.Tests;

// Старая история результатов: серверная пагинация и поиск по решению
// оставляют самый ранний результат доступным для одиночной перепроверки.
public class ResultsPaginationTests
{
    [Fact]
    public async Task OldestResult_IsReachableByPaginationAndSearch_AndCanBeRechecked()
    {
        await using var app = await TestApp.CreateDatabase();
        await using (var db = app.Db())
        {
            var submissions = new List<Submission>();
            for (var i = 0; i < 101; i++)
            {
                submissions.Add(new Submission
                {
                    TeamId = "team-1", GameName = "Игра", GameId = 1, FormId = 900 + i, TaskId = 5,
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
        }

        using var http = app.Start();

        // Совместимость: без параметров прежний полный массив.
        var all = await http.GetFromJsonAsync<JsonElement>("/api/results");
        Assert.Equal(101, all.GetArrayLength());

        var page2 = await http.GetFromJsonAsync<JsonElement>("/api/results?page=2&pageSize=100");
        Assert.Equal(101, page2.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, page2.GetProperty("page").GetInt32());
        var oldest = Assert.Single(page2.GetProperty("items").EnumerateArray());
        var oldestCheckId = oldest.GetProperty("checkRequestId").GetInt32();
        var oldestSubmissionId = oldest.GetProperty("submissionId").GetInt32();
        Assert.Equal(all.EnumerateArray().Last().GetProperty("id").GetInt32(),
            oldest.GetProperty("id").GetInt32());

        var searched = await http.GetFromJsonAsync<JsonElement>(
            $"/api/results?submissionId={oldestSubmissionId}");
        Assert.Equal(1, searched.GetProperty("totalCount").GetInt32());
        Assert.Equal(oldestCheckId,
            searched.GetProperty("items").EnumerateArray().First().GetProperty("checkRequestId").GetInt32());

        // Одиночная перепроверка старого результата работает.
        var recheck = await http.PostAsJsonAsync($"/api/checks/{oldestCheckId}/recheck",
            new { moderatorComment = "Апелляция старого результата" });
        Assert.Equal(HttpStatusCode.OK, recheck.StatusCode);
        var newCheck = await recheck.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Queued", newCheck.GetProperty("status").GetString());
        Assert.Equal(2, newCheck.GetProperty("attempt").GetInt32());
    }
}
