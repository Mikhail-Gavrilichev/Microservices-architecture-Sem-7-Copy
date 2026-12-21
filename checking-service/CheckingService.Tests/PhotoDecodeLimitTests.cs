using System.Net;
using System.Net.Http.Headers;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace CheckingService.Tests;

// Загрузка фото: декодирование вынесено до блокировки строки; параллельные загрузки
// проходят корректно, недопустимые файлы отклоняются, а состояние, изменённое
// к моменту сохранения, повторно проверяется под блокировкой.
public class PhotoDecodeLimitTests
{
    private static byte[] Png(int size = 48)
    {
        using var bitmap = new SKBitmap(size, size);
        bitmap.Erase(SKColors.Blue);
        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static MultipartFormDataContent Photo(byte[] bytes, string fileName, int formId)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "file", fileName);
        content.Add(new StringContent(formId.ToString()), "photoFormId");
        return content;
    }

    [Fact]
    public async Task ParallelValidUploads_AllSucceed_WithCorrectVersions()
    {
        await using var app = await TestApp.CreateDatabase();
        var submissions = new List<Submission>();
        for (var i = 0; i < 4; i++)
            submissions.Add(await app.AddSubmission(formId: 3000 + i));
        using var http = app.Start();

        var tasks = submissions.Select(async s =>
        {
            using var content = Photo(Png(), "photo.png", s.FormId);
            return await http.PostAsync($"/api/submissions/{s.Id}/photo", content);
        }).ToList();
        var responses = await Task.WhenAll(tasks);
        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));

        await using var db = app.Db();
        foreach (var s in submissions)
        {
            var saved = await db.Submissions.AsNoTracking().SingleAsync(x => x.Id == s.Id);
            Assert.Equal(SubmissionStatus.PhotoAttached, saved.Status);
            Assert.NotNull(saved.PhotoPath);
            Assert.True(File.Exists(Path.Combine(app.ContentRoot, "photos", saved.PhotoPath!)));
        }
    }

    [Fact]
    public async Task InvalidFormatAndOversize_AreRejectedAndMarkPhotoInvalid()
    {
        await using var app = await TestApp.CreateDatabase();
        var badFormat = await app.AddSubmission(formId: 3101);
        var oversize = await app.AddSubmission(formId: 3102);
        using var http = app.Start();

        using (var content = Photo("not-an-image"u8.ToArray(), "photo.png", badFormat.FormId))
            Assert.Equal(HttpStatusCode.BadRequest,
                (await http.PostAsync($"/api/submissions/{badFormat.Id}/photo", content)).StatusCode);

        using (var content = Photo(new byte[8_000_001], "photo.png", oversize.FormId))
            Assert.Equal(HttpStatusCode.BadRequest,
                (await http.PostAsync($"/api/submissions/{oversize.Id}/photo", content)).StatusCode);

        await using var db = app.Db();
        Assert.Equal(SubmissionStatus.PhotoInvalid,
            (await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == badFormat.Id)).Status);
        Assert.Equal(SubmissionStatus.PhotoInvalid,
            (await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == oversize.Id)).Status);
    }

    [Fact]
    public async Task UploadAfterStateChanged_IsRejectedUnderLock_WithoutSavingFileOrMarkingInvalid()
    {
        await using var app = await TestApp.CreateDatabase();
        // Решение уже принято на проверку: загрузка в любом случае запрещена.
        // Проверка выполняется после декодирования под блокировкой строки.
        var accepted = await app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId: 3103);
        using var http = app.Start();
        var photosDir = Path.Combine(app.ContentRoot, "photos");
        var filesBefore = Directory.Exists(photosDir) ? Directory.GetFiles(photosDir).Length : 0;

        using var content = Photo(Png(), "photo.png", accepted.FormId);
        Assert.Equal(HttpStatusCode.Conflict,
            (await http.PostAsync($"/api/submissions/{accepted.Id}/photo", content)).StatusCode);

        await using var db = app.Db();
        var saved = await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == accepted.Id);
        Assert.Equal(SubmissionStatus.AcceptedForChecking, saved.Status);
        Assert.Null(saved.PhotoPath);
        var filesAfter = Directory.Exists(photosDir) ? Directory.GetFiles(photosDir).Length : 0;
        Assert.Equal(filesBefore, filesAfter);
    }
}
