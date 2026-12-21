using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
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

// Потеря успешного ответа ручного приёма: повтор с тем же ключом возвращает исходную
// квитанцию без обращения к «Листку» и без второй работы.
public class ManualIdempotencyTests
{
    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(32, 32);
        bitmap.Erase(SKColors.Gray);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static MultipartFormDataContent Form(string answer, string idempotencyKey)
    {
        var content = new MultipartFormDataContent
        {
            { new StringContent("team-1"), "teamId" },
            { new StringContent("1"), "gameId" },
            { new StringContent("5"), "taskId" },
            { new StringContent(answer), "answer" },
            { new StringContent("Бланк повреждён"), "note" },
            { new StringContent(idempotencyKey), "idempotencyKey" }
        };
        var file = new ByteArrayContent(Png());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "photo", "broken.png");
        return content;
    }

    [Fact]
    public async Task LostResponseRetryWithSameKey_ReturnsOriginalReceipt_WithoutGameForms()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var provider = builder.Build();
        provider.MapGet("/api/forms/issued", (int? formId, string? teamId, int? gameId, int? taskId) =>
            Results.Json(new[] { new CheckingService.Services.IssuedForm(101, 1, "Игра", "team-1", 5, "Условие") }));
        provider.MapGet("/api/tasks/5", () =>
            Results.Json(new CheckingService.Services.TaskReference("42", "Условие задачи", 7)));
        await provider.StartAsync();
        var address = provider.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();

        await using var app = await TestApp.CreateDatabase();
        using var http = app.Start(gameFormsUrl: address);

        using var firstForm = Form("42", "manual-op-1");
        var first = await http.PostAsync("/api/manual/submissions", firstForm);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
        var submissionId = firstBody.GetProperty("submission").GetProperty("id").GetInt32();
        var checkId = firstBody.GetProperty("checkId").GetInt32();

        // Другой ключ для той же формы: это уже другая операция — конфликт существующей записи.
        using var otherForm = Form("42", "manual-op-other");
        Assert.Equal(HttpStatusCode.Conflict,
            (await http.PostAsync("/api/manual/submissions", otherForm)).StatusCode);

        // «Листок» становится недоступен, оператор повторяет тот же запрос.
        await provider.DisposeAsync();
        using var retryForm = Form("42", "manual-op-1");
        var retry = await http.PostAsync("/api/manual/submissions", retryForm);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var retryBody = await retry.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(submissionId, retryBody.GetProperty("submission").GetProperty("id").GetInt32());
        Assert.Equal(checkId, retryBody.GetProperty("checkId").GetInt32());

        // Тот же ключ с другими данными — не чужая квитанция, а конфликт.
        using var mismatchedForm = Form("43", "manual-op-1");
        Assert.Equal(HttpStatusCode.Conflict,
            (await http.PostAsync("/api/manual/submissions", mismatchedForm)).StatusCode);

        // Новый ключ без «Листка» не может выполниться.
        using var unknownForm = Form("42", "manual-op-new");
        Assert.Equal(HttpStatusCode.BadGateway,
            (await http.PostAsync("/api/manual/submissions", unknownForm)).StatusCode);

        await using var db = app.Db();
        Assert.Equal(1, await db.Submissions.CountAsync());
        Assert.Equal(1, await db.CheckRequests.CountAsync());
    }
}
