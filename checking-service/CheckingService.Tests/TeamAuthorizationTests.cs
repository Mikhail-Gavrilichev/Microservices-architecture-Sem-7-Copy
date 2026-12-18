using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace CheckingService.Tests;

public class TeamAuthorizationTests
{
    [Fact]
    public async Task TeamCredentials_IsolateSubmissionsAndPhotos_OrganizerStillWorks()
    {
        await using var app = await TestApp.CreateDatabase();
        var own = await app.AddSubmission(SubmissionStatus.PhotoInvalid);
        var other = await app.AddSubmission(formId: 102);
        await using (var db = app.Db())
        {
            (await db.Submissions.SingleAsync(s => s.Id == other.Id)).TeamId = "team-2";
            await db.SaveChangesAsync();
        }
        Environment.SetEnvironmentVariable("TeamAuthentication__Mode", "Keys");
        Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", "secret-one-012345678901234567890123456789");
        Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", "secret-two-012345678901234567890123456789");
        try
        {
            using var organizer = app.Start();
            using var team = app.CreateAnonymousClient();
            team.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-one-012345678901234567890123456789");
            using var foreign = app.CreateAnonymousClient();
            foreign.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-two-012345678901234567890123456789");
            using var anonymous = app.CreateAnonymousClient();
            foreach (var http in new[] { anonymous, foreign })
            {
                var expected = http == anonymous ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound;
                Assert.Equal(expected, (await http.GetAsync($"/api/submissions/{own.Id}")).StatusCode);
                Assert.Equal(expected, (await http.GetAsync($"/api/submissions/{own.Id}/photo?version=x")).StatusCode);
                Assert.Equal(expected, (await http.PostAsJsonAsync($"/api/submissions/{own.Id}/resubmit", new { answer = "stolen" })).StatusCode);
                Assert.Equal(expected, (await http.PostAsJsonAsync($"/api/submissions/{own.Id}/validate-photo",
                    new { photoVersion = "x", isPhotoReadable = true, isAnswerVisible = true })).StatusCode);
                using var blocked = Photo();
                Assert.Equal(expected, (await http.PostAsync($"/api/submissions/{own.Id}/photo", blocked)).StatusCode);
            }
            Assert.Equal(HttpStatusCode.Forbidden, (await team.PostAsJsonAsync("/api/submissions",
                new { teamId = "team-2", gameId = 1, formId = 102, taskId = 5, answer = "42" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await team.GetAsync($"/api/submissions/{own.Id}")).StatusCode);
            var list = await team.GetFromJsonAsync<JsonElement>("/api/submissions?page=1&pageSize=10");
            Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
            Assert.Equal(HttpStatusCode.OK, (await team.PostAsJsonAsync($"/api/submissions/{own.Id}/resubmit", new { answer = "42" })).StatusCode);
            using var content = Photo();
            var upload = await team.PostAsync($"/api/submissions/{own.Id}/photo", content);
            Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
            var body = await upload.Content.ReadFromJsonAsync<JsonElement>();
            var version = body.GetProperty("photoPath").GetString();
            Assert.Equal(HttpStatusCode.OK, (await team.GetAsync($"/api/submissions/{own.Id}/photo?version={version}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await team.PostAsJsonAsync($"/api/submissions/{own.Id}/validate-photo",
                new { photoVersion = version, isPhotoReadable = true, isAnswerVisible = true })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await organizer.GetAsync("/api/checks/queue")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await organizer.GetAsync($"/api/submissions/{other.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/submissions")).StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TeamAuthentication__Mode", null);
            Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", null);
            Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", null);
        }
    }

    private static MultipartFormDataContent Photo()
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(SKColors.Blue);
        using var image = SKImage.FromBitmap(bitmap);
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(image.Encode(SKEncodedImageFormat.Png, 100).ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "file", "photo.png");
        content.Add(new StringContent("101"), "photoFormId");
        return content;
    }
}
