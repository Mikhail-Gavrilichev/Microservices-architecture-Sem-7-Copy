using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace CheckingService.Tests;

// Аварийное завершение между файлом и БД: сверка удаляет только неподтверждённые
// и достаточно старые файлы, подтверждённые версии не трогает.
public class PhotoCleanupTests
{
    private static string PhotoPath(TestApp app, string name) =>
        Path.Combine(app.ContentRoot, "photos", name);

    private static void WritePhoto(TestApp app, string name, DateTime lastWriteUtc)
    {
        Directory.CreateDirectory(Path.Combine(app.ContentRoot, "photos"));
        File.WriteAllBytes(PhotoPath(app, name), new byte[] { 1, 2, 3 });
        File.SetLastWriteTimeUtc(PhotoPath(app, name), lastWriteUtc);
    }

    [Fact]
    public async Task Cleanup_RemovesOrphansFromCrashPoints_KeepsConfirmedAndFresh_AndIsRepeatable()
    {
        await using var app = await TestApp.CreateDatabase();
        var submission = await app.AddSubmission(SubmissionStatus.PhotoAttached);
        await using (var db = app.Db())
        {
            var row = await db.Submissions.SingleAsync(s => s.Id == submission.Id);
            row.PhotoPath = "confirmed.png";
            db.SubmissionPhotoVersions.Add(new SubmissionPhotoVersion
            {
                SubmissionId = submission.Id, FileName = "confirmed.png", CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var old = DateTime.UtcNow.AddHours(-2);
        WritePhoto(app, "confirmed.png", old);
        // Точка 1: файл создан, запись версии не зафиксирована (процесс упал).
        WritePhoto(app, "orphan-before-commit.png", old);
        // Точка 2: новая версия зафиксирована, старый файл не успели удалить после commit.
        WritePhoto(app, "orphan-after-commit.png", old);
        // Свежий файл параллельной загрузки ещё не связан с БД — сверка обязана его сохранить.
        WritePhoto(app, "inflight.png", DateTime.UtcNow);

        using var http = app.Start();
        var first = await http.PostAsync("/api/photos/cleanup", content: null);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, firstBody.GetProperty("deleted").GetInt32());
        Assert.True(File.Exists(PhotoPath(app, "confirmed.png")));
        Assert.True(File.Exists(PhotoPath(app, "inflight.png")));
        Assert.False(File.Exists(PhotoPath(app, "orphan-before-commit.png")));
        Assert.False(File.Exists(PhotoPath(app, "orphan-after-commit.png")));

        // Подтверждённая версия по-прежнему доступна участнику.
        var preview = await http.GetAsync($"/api/submissions/{submission.Id}/photo?version=confirmed.png");
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);

        // Повторная сверка безопасна и ничего не удаляет.
        var second = await http.PostAsync("/api/photos/cleanup", content: null);
        Assert.Equal(0, (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deleted").GetInt32());

        // Когда параллельная загрузка завершена или прервана, файл со временем тоже убирается.
        File.SetLastWriteTimeUtc(PhotoPath(app, "inflight.png"), old);
        var third = await http.PostAsync("/api/photos/cleanup", content: null);
        Assert.Equal(1, (await third.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deleted").GetInt32());
        Assert.False(File.Exists(PhotoPath(app, "inflight.png")));
        Assert.True(File.Exists(PhotoPath(app, "confirmed.png")));

        // Без ключа организатора сверка не запускается.
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await app.CreateAnonymousClient().PostAsync("/api/photos/cleanup", content: null)).StatusCode);
    }
}
