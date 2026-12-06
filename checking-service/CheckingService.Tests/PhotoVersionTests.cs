using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace CheckingService.Tests;

// Регрессия P1: подтверждается именно та версия фото, которая показана в предпросмотре.
// Две вкладки участника: вкладка 1 видела фото A, вкладка 2 заменила его на B.
public class PhotoVersionTests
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

    private static Task<HttpResponseMessage> Validate(HttpClient http, int id, string version) =>
        http.PostAsJsonAsync($"/api/submissions/{id}/validate-photo",
            new { photoVersion = version, isPhotoReadable = true, isAnswerVisible = true });

    [Fact]
    public async Task PreviewAndConfirmation_UseSamePhotoVersion_AcrossTwoTabs()
    {
        await using var app = await TestApp.CreateDatabase();
        var http = app.Start();
        var submission = await app.AddSubmission();
        var red = Png(SKColors.Red);
        var blue = Png(SKColors.Blue);

        var versionA = await Upload(http, submission.Id, red);          // вкладка 1
        var previewA = await http.GetAsync($"/api/submissions/{submission.Id}/photo?version={Uri.EscapeDataString(versionA)}");
        Assert.Equal(HttpStatusCode.OK, previewA.StatusCode);
        Assert.Equal("image/png", previewA.Content.Headers.ContentType?.MediaType);
        Assert.Equal(red, await previewA.Content.ReadAsByteArrayAsync());

        var versionB = await Upload(http, submission.Id, blue);         // вкладка 2 заменила фото
        Assert.NotEqual(versionA, versionB);

        // Предпросмотр устаревшей версии больше не отдаётся: вкладка 1 не может показать A как текущее фото.
        var staleA = await http.GetAsync($"/api/submissions/{submission.Id}/photo?version={Uri.EscapeDataString(versionA)}");
        Assert.Equal(HttpStatusCode.Conflict, staleA.StatusCode);
        var missingVersion = await http.GetAsync($"/api/submissions/{submission.Id}/photo");
        Assert.Equal(HttpStatusCode.Conflict, missingVersion.StatusCode);

        // Подтверждение версии A, показанной во вкладке 1, отклоняется и ничего не ставит в очередь.
        var confirmA = await Validate(http, submission.Id, versionA);
        Assert.Equal(HttpStatusCode.Conflict, confirmA.StatusCode);
        await using (var db = app.Db())
        {
            var row = await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == submission.Id);
            Assert.Equal(SubmissionStatus.PhotoAttached, row.Status);
            Assert.Equal(versionB, row.PhotoPath);
            Assert.Equal(0, await db.CheckRequests.CountAsync());
        }

        // После обновления списка предпросмотр загружается по версии B — и подтверждается та же B.
        var previewB = await http.GetAsync($"/api/submissions/{submission.Id}/photo?version={Uri.EscapeDataString(versionB)}");
        Assert.Equal(HttpStatusCode.OK, previewB.StatusCode);
        Assert.Equal(blue, await previewB.Content.ReadAsByteArrayAsync());
        var confirmB = await Validate(http, submission.Id, versionB);
        Assert.Equal(HttpStatusCode.OK, confirmB.StatusCode);

        int checkId;
        await using (var db = app.Db())
        {
            var row = await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == submission.Id);
            Assert.Equal(SubmissionStatus.AcceptedForChecking, row.Status);
            Assert.Equal(versionB, row.PhotoPath);
            checkId = (await db.CheckRequests.SingleAsync(c => c.SubmissionId == submission.Id)).Id;
        }

        // Жюри получает ровно подтверждённое изображение B (маршрут выдачи фото не изменил поведение).
        var judgePhoto = await http.GetAsync($"/api/checks/{checkId}/photo");
        Assert.Equal(HttpStatusCode.OK, judgePhoto.StatusCode);
        Assert.Equal("image/png", judgePhoto.Content.Headers.ContentType?.MediaType);
        Assert.Equal(blue, await judgePhoto.Content.ReadAsByteArrayAsync());
    }
}
