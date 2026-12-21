using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace CheckingService.Tests;

// Liveness не зависит от БД; readiness проверяет готовность БД. Старый /api/health сохранён.
public class HealthTests
{
    [Fact]
    public async Task LiveAndReadyEndpoints_ReportCorrectly()
    {
        await using var app = await TestApp.CreateDatabase();
        using var organizer = app.Start();
        using var http = app.CreateAnonymousClient();

        var live = await http.GetFromJsonAsync<JsonElement>("/health/live");
        Assert.Equal("live", live.GetProperty("status").GetString());

        var ready = await http.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Equal("ready", (await ready.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        var legacy = await http.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
    }
}
