using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using SkiaSharp;
using Xunit;

namespace CheckingService.Tests;

// Сценарий «фото с разных камер»: на сервере остаются последние 3 версии,
// старые версии доступны только своей команде и только в архивном маршруте.
public class PhotoHistoryTests
{
    private static byte[] Png(SKColor color)
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static async Task<string> Upload(HttpClient http, int id, byte[] bytes)
    {
        using var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "file", "photo.png");
        content.Add(new StringContent("101"), "photoFormId");
        var response = await http.PostAsync($"/api/submissions/{id}/photo", content);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        return JsonDocument.Parse(text).RootElement.GetProperty("photoPath").GetString()!;
    }

    [Fact]
    public async Task Upload_KeepsLatestThreeVersions_AndPrunesOlderFiles()
    {
        await using var app = await TestApp.CreateDatabase();
        var submission = await app.AddSubmission();
        using var http = app.Start();
        var colors = new[] { SKColors.Red, SKColors.Green, SKColors.Blue, SKColors.Yellow };
        var versions = new List<string>();
        foreach (var color in colors) versions.Add(await Upload(http, submission.Id, Png(color)));

        var listResponse = await http.GetAsync($"/api/submissions/{submission.Id}/photos");
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        var list = await listResponse.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, list.ValueKind);
        var items = list.EnumerateArray().ToArray();
        Assert.Equal(3, items.Length);
        Assert.Equal(new[] { versions[3], versions[2], versions[1] },
            items.Select(x => x.GetProperty("version").GetString()).ToArray());
        Assert.True(items[0].GetProperty("isCurrent").GetBoolean());
        Assert.All(items.Skip(1), x => Assert.False(x.GetProperty("isCurrent").GetBoolean()));

        // Текущая версия по-прежнему отдаётся маршрутом подтверждения.
        var current = await http.GetAsync($"/api/submissions/{submission.Id}/photo?version={versions[3]}");
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal(Png(SKColors.Yellow), await current.Content.ReadAsByteArrayAsync());
        // Старая версия для подтверждения недоступна (защита от двух вкладок), но есть в архиве.
        var staleConfirm = await http.GetAsync($"/api/submissions/{submission.Id}/photo?version={versions[1]}");
        Assert.Equal(HttpStatusCode.Conflict, staleConfirm.StatusCode);
        var archive = await http.GetAsync($"/api/submissions/{submission.Id}/photos/{versions[1]}");
        Assert.Equal(HttpStatusCode.OK, archive.StatusCode);
        Assert.Equal(Png(SKColors.Green), await archive.Content.ReadAsByteArrayAsync());
        // Самая старая версия вытеснена и физически удалена.
        var evicted = await http.GetAsync($"/api/submissions/{submission.Id}/photos/{versions[0]}");
        Assert.Equal(HttpStatusCode.NotFound, evicted.StatusCode);

        await using var db = app.Db();
        Assert.Equal(3, await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.CountAsync(db.SubmissionPhotoVersions));
    }

    [Fact]
    public async Task PhotoHistory_IsIsolatedByTeamCredentials()
    {
        await using var app = await TestApp.CreateDatabase();
        var own = await app.AddSubmission(SubmissionStatus.PhotoAttached);
        Environment.SetEnvironmentVariable("TeamAuthentication__Mode", "Keys");
        Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", "secret-one-012345678901234567890123456789");
        Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", "secret-two-012345678901234567890123456789");
        try
        {
            using var organizer = app.Start();
            var versions = new List<string>();
            versions.Add(await Upload(organizer, own.Id, Png(SKColors.Red)));
            versions.Add(await Upload(organizer, own.Id, Png(SKColors.Blue)));

            using var team = app.CreateAnonymousClient();
            team.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-one-012345678901234567890123456789");
            using var foreign = app.CreateAnonymousClient();
            foreign.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-two-012345678901234567890123456789");

            Assert.Equal(HttpStatusCode.OK, (await team.GetAsync($"/api/submissions/{own.Id}/photos")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await team.GetAsync($"/api/submissions/{own.Id}/photos/{versions[0]}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await foreign.GetAsync($"/api/submissions/{own.Id}/photos")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await foreign.GetAsync($"/api/submissions/{own.Id}/photos/{versions[0]}")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateAnonymousClient().GetAsync($"/api/submissions/{own.Id}/photos")).StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TeamAuthentication__Mode", null);
            Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", null);
            Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", null);
        }
    }
}
