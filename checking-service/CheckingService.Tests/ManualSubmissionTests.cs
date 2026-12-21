using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace CheckingService.Tests;

// Сценарий «нечитаемый бланк»: организатор вручную вносит команду, задачу, ответ и фото
// испорченного бланка; работа сразу попадает в очередь жюри с пометкой ручного ввода.
public class ManualSubmissionTests
{
    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(32, 32);
        bitmap.Erase(SKColors.Gray);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static async Task<(WebApplication Provider, string Address)> StartProvider(bool hasForm = true)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var provider = builder.Build();
        provider.MapGet("/api/forms/issued", (int? formId) => Results.Json(hasForm
            ? new[] { new CheckingService.Services.IssuedForm(101, 1, "Игра", "team-1", 5, "Условие задачи") }
            : Array.Empty<CheckingService.Services.IssuedForm>()));
        provider.MapGet("/api/tasks/5", () => Results.Json(new CheckingService.Services.TaskReference("42", "Условие задачи", 7)));
        await provider.StartAsync();
        var address = provider.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        return (provider, address);
    }

    private static MultipartFormDataContent Form(string answer = "42", bool withPhoto = true)
    {
        var content = new MultipartFormDataContent
        {
            { new StringContent("team-1"), "teamId" },
            { new StringContent("1"), "gameId" },
            { new StringContent("5"), "taskId" },
            { new StringContent(answer), "answer" },
            { new StringContent("Бланк повреждён водой, введено вручную"), "note" }
        };
        if (withPhoto)
        {
            var file = new ByteArrayContent(Png());
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            content.Add(file, "photo", "broken.png");
        }
        return content;
    }

    [Fact]
    public async Task Organizer_ManualEntry_CreatesQueuedCheckWithBrokenFormPhoto()
    {
        var (provider, address) = await StartProvider();
        await using var _ = provider;
        await using var app = await TestApp.CreateDatabase();
        using var http = app.Start(gameFormsUrl: address);

        using var form = Form();
        var response = await http.PostAsync("/api/manual/submissions", form);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created, text);
        var body = JsonDocument.Parse(text).RootElement;
        var submissionId = body.GetProperty("submission").GetProperty("id").GetInt32();
        var checkId = body.GetProperty("checkId").GetInt32();

        await using (var db = app.Db())
        {
            var submission = await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == submissionId);
            Assert.Equal(SubmissionStatus.AcceptedForChecking, submission.Status);
            Assert.True(submission.IsManual);
            Assert.Equal("Бланк повреждён водой, введено вручную", submission.ManualNote);
            Assert.Equal("42", submission.Answer);
            Assert.Equal(7, submission.TaskPoints);
            Assert.True(submission.TaskPointsCaptured);
            Assert.NotNull(submission.PhotoPath);
            var check = await db.CheckRequests.AsNoTracking().SingleAsync(c => c.Id == checkId);
            Assert.Equal(CheckStatus.Queued, check.Status);
            Assert.Equal(submissionId, check.SubmissionId);
        }

        var checkResponse = await http.GetAsync($"/api/checks/{checkId}");
        Assert.Equal(HttpStatusCode.OK, checkResponse.StatusCode);
        var checkBody = await checkResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(checkBody.GetProperty("isManual").GetBoolean());
        Assert.Equal("Бланк повреждён водой, введено вручную", checkBody.GetProperty("manualNote").GetString());
        Assert.Equal("/api/checks/" + checkId + "/photo", checkBody.GetProperty("photoUrl").GetString());
        var photo = await http.GetAsync($"/api/checks/{checkId}/photo");
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);

        // Повторный ручной ввод по той же форме не создаёт дубль.
        using var duplicate = Form();
        var again = await http.PostAsync("/api/manual/submissions", duplicate);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task ManualEntry_RequiresOrganizerAndKnownIssuedForm()
    {
        var (provider, address) = await StartProvider(hasForm: false);
        await using var _ = provider;
        await using var app = await TestApp.CreateDatabase();
        using var http = app.Start(gameFormsUrl: address);

        using var content = Form();
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateAnonymousClient().PostAsync("/api/manual/submissions", Form())).StatusCode);
        var unknown = await http.PostAsync("/api/manual/submissions", content);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        // Жёсткий размер/тип файла проверяется до постановки в очередь.
        var (secondProvider, secondAddress) = await StartProvider();
        await using var second = await TestApp.CreateDatabase();
        using var secondHttp = second.Start(gameFormsUrl: secondAddress);
        using var bad = new MultipartFormDataContent
        {
            { new StringContent("team-1"), "teamId" },
            { new StringContent("1"), "gameId" },
            { new StringContent("5"), "taskId" },
            { new StringContent("42"), "answer" }
        };
        var fake = new ByteArrayContent("not-an-image"u8.ToArray());
        fake.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        bad.Add(fake, "photo", "broken.png");
        var rejected = await secondHttp.PostAsync("/api/manual/submissions", bad);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        await using (var db = second.Db())
        {
            Assert.Equal(0, await db.Submissions.CountAsync());
            Assert.Equal(0, await db.CheckRequests.CountAsync());
        }
        await secondProvider.DisposeAsync();
    }
}
