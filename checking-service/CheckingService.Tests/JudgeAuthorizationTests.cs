using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckingService.Tests;

// Сценарий разделения полномочий: судья аутентифицируется собственным ключом,
// сервер определяет его идентификатор сам; ключ организатора не открывает операции судьи,
// а ключ судьи не открывает операции организатора.
public class JudgeAuthorizationTests
{
    private const string Judge1Secret = "judge-one-secret-01234567890123456789";
    private const string Judge2Secret = "judge-two-secret-01234567890123456789";

    private static HttpClient JudgeClient(TestApp app, string secret)
    {
        var client = app.CreateAnonymousClient();
        client.DefaultRequestHeaders.Add("X-Judge-Key", secret);
        return client;
    }

    [Fact]
    public async Task JudgeInKeysMode_SeesOnlyOwnWork_CannotSpoofOrActAsOrganizer()
    {
        await using var app = await TestApp.CreateDatabase();
        var judge1 = await app.AddJudge();
        var judge2 = await app.AddJudge();
        var ownSubmission = await app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId: 701);
        var otherSubmission = await app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId: 702);
        var queuedSubmission = await app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId: 703);
        // У одного судьи по правилам БД одна активная проверка: у каждого судьи свой сценарий.
        CheckRequest ownAssigned, otherAccepted, queued;
        await using (var db = app.Db())
        {
            ownAssigned = new CheckRequest { SubmissionId = ownSubmission.Id, JudgeId = judge1.Id, Status = CheckStatus.Assigned, AssignedAt = DateTime.UtcNow };
            otherAccepted = new CheckRequest { SubmissionId = otherSubmission.Id, JudgeId = judge2.Id, Status = CheckStatus.Accepted, AssignedAt = DateTime.UtcNow };
            queued = new CheckRequest { SubmissionId = queuedSubmission.Id, Status = CheckStatus.Queued };
            db.CheckRequests.AddRange(ownAssigned, otherAccepted, queued);
            await db.SaveChangesAsync();
        }

        Environment.SetEnvironmentVariable("JudgeAuthentication__Mode", "Keys");
        Environment.SetEnvironmentVariable($"JudgeAuthentication__Keys__{judge1.Id}", Judge1Secret);
        Environment.SetEnvironmentVariable($"JudgeAuthentication__Keys__{judge2.Id}", Judge2Secret);
        try
        {
            using var organizer = app.Start();
            using var judge1Http = JudgeClient(app, Judge1Secret);
            using var judge2Http = JudgeClient(app, Judge2Secret);
            using var anonymous = app.CreateAnonymousClient();

            // Сервер сам определяет судью по ключу.
            var me = await judge1Http.GetFromJsonAsync<JsonElement>("/api/judges/me");
            Assert.Equal(judge1.Id, me.GetProperty("id").GetInt32());
            var onlySelf = await judge1Http.GetFromJsonAsync<JsonElement>("/api/judges");
            Assert.Single(onlySelf.EnumerateArray());
            Assert.Equal(judge1.Id, onlySelf.EnumerateArray().First().GetProperty("id").GetInt32());

            // Свои работы видны, чужие — нет, даже при подмене идентификатора в URL.
            var ownChecks = await judge1Http.GetFromJsonAsync<JsonElement>($"/api/judges/{judge1.Id}/checks");
            Assert.Contains(ownChecks.EnumerateArray(), c => c.GetProperty("id").GetInt32() == ownAssigned.Id);
            Assert.DoesNotContain(ownChecks.EnumerateArray(), c => c.GetProperty("id").GetInt32() == otherAccepted.Id);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await judge1Http.GetAsync($"/api/judges/{judge2.Id}/checks")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await judge1Http.GetAsync($"/api/checks/{ownAssigned.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await judge1Http.GetAsync($"/api/checks/{otherAccepted.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await judge1Http.GetAsync($"/api/checks/{otherAccepted.Id}/photo")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await judge2Http.GetAsync($"/api/checks/{otherAccepted.Id}")).StatusCode);

            // Подмена JudgeId в теле отклоняется; с собственным — операция выполняется серверным контекстом.
            Assert.Equal(HttpStatusCode.Forbidden,
                (await judge1Http.PostAsJsonAsync($"/api/checks/{ownAssigned.Id}/accept", new { judgeId = judge2.Id })).StatusCode);
            Assert.Equal(HttpStatusCode.OK,
                (await judge1Http.PostAsJsonAsync($"/api/checks/{ownAssigned.Id}/accept", new { judgeId = judge1.Id })).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden,
                (await judge2Http.PostAsJsonAsync($"/api/checks/{otherAccepted.Id}/complete",
                    new { judgeId = judge1.Id, isCorrect = true, comment = "" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK,
                (await judge2Http.PostAsJsonAsync($"/api/checks/{otherAccepted.Id}/complete",
                    new { judgeId = judge2.Id, isCorrect = true, comment = "" })).StatusCode);

            // Судья не выполняет организаторские операции.
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await judge1Http.PostAsJsonAsync($"/api/checks/{queued.Id}/assign", new { judgeId = judge1.Id })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await judge1Http.GetAsync("/api/checks/queue")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await judge1Http.GetAsync("/api/results")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await judge1Http.PostAsJsonAsync("/api/judges", new { name = "Посторонний", role = "Judge", isAvailable = true })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await judge1Http.PutAsJsonAsync($"/api/judges/{judge2.Id}/availability", new { isAvailable = false })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await judge1Http.PostAsJsonAsync($"/api/checks/{ownAssigned.Id}/recheck", new { moderatorComment = "x" })).StatusCode);

            // Организатор не действует от имени судьи его ключом-«универсалом» в Keys.
            Assert.Equal(HttpStatusCode.Unauthorized,
                (await organizer.PostAsJsonAsync($"/api/checks/{otherAccepted.Id}/complete",
                    new { judgeId = judge2.Id, isCorrect = true, comment = "" })).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await organizer.GetAsync("/api/judges/me")).StatusCode);

            // Организатор сохраняет организаторские полномочия.
            Assert.Equal(HttpStatusCode.OK, (await organizer.GetAsync("/api/checks/queue")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await organizer.GetAsync("/api/results")).StatusCode);
            Assert.Equal(2, (await organizer.GetFromJsonAsync<JsonElement>("/api/judges")).GetArrayLength());

            // Неавторизованный и неверный ключ отклоняются.
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/judges/me")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync($"/api/judges/{judge1.Id}/checks")).StatusCode);
            using var wrong = JudgeClient(app, "wrong-judge-secret-012345678901234567");
            Assert.Equal(HttpStatusCode.Unauthorized, (await wrong.GetAsync("/api/judges/me")).StatusCode);

            await using var verify = app.Db();
            Assert.Equal(CheckStatus.Accepted,
                (await verify.CheckRequests.AsNoTracking().SingleAsync(c => c.Id == ownAssigned.Id)).Status);
            Assert.Equal(CheckStatus.Completed,
                (await verify.CheckRequests.AsNoTracking().SingleAsync(c => c.Id == otherAccepted.Id)).Status);
            // После завершения своей проверки очередь автоматически назначила свободную работу судье 2.
            Assert.Equal(judge2.Id,
                (await verify.CheckRequests.AsNoTracking().SingleAsync(c => c.Id == queued.Id)).JudgeId);
        }
        finally
        {
            Environment.SetEnvironmentVariable("JudgeAuthentication__Mode", null);
            Environment.SetEnvironmentVariable($"JudgeAuthentication__Keys__{judge1.Id}", null);
            Environment.SetEnvironmentVariable($"JudgeAuthentication__Keys__{judge2.Id}", null);
        }
    }
}
