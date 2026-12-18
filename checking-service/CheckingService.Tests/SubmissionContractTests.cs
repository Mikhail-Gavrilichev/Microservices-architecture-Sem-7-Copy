using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace CheckingService.Tests;

// Интеграционный тест контракта: POST /api/submissions реально обращается к сервису «Листок»
// (отдельный процесс GameFormsService на PostgreSQL), принимает выданную форму и возвращает квитанцию при повторе FormId.
public class SubmissionContractTests
{
    private static readonly string Server = Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=5432;Username=postgres;Password=postgres";

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "gameforms-service"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Корень репозитория не найден.");
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static async Task<string> CreateDatabase(string name)
    {
        await using var admin = new NpgsqlConnection(Server);
        await admin.OpenAsync();
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", admin);
        await create.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
    }

    private static async Task DropDatabase(string name)
    {
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Server);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    private static Process StartGameForms(string connectionString, string baseUrl)
    {
        var root = RepoRoot();
        var config = AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}",
            StringComparison.OrdinalIgnoreCase) ? "Release" : "Debug";
        var dll = Path.Combine(root, "gameforms-service", "GameFormsService", "bin", config, "net8.0", "GameFormsService.dll");
        var project = Path.Combine(root, "gameforms-service", "GameFormsService", "GameFormsService.csproj");

        var startInfo = new ProcessStartInfo("dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (File.Exists(dll))
        {
            startInfo.ArgumentList.Add(dll);
        }
        else
        {
            startInfo.ArgumentList.Add("run");
            startInfo.ArgumentList.Add("--project");
            startInfo.ArgumentList.Add(project);
            startInfo.ArgumentList.Add("-c");
            startInfo.ArgumentList.Add(config);
            startInfo.ArgumentList.Add("--no-launch-profile");
        }
        startInfo.Environment["ConnectionStrings__Default"] = connectionString;
        startInfo.Environment["OrganizerApiKey"] = TestApp.TestOrganizerApiKey;
        startInfo.Environment["ASPNETCORE_URLS"] = baseUrl;
        startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";

        var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Не удалось запустить GameFormsService.");
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    [Fact]
    public async Task Submit_CallsGameForms_AcceptsIssuedForm_ReplaysReceipt()
    {
        var gfDatabase = $"gameforms_contract_{Guid.NewGuid():N}";
        var gfConnection = await CreateDatabase(gfDatabase);
        var port = FreePort();
        var gfBase = $"http://127.0.0.1:{port}";
        using var gf = StartGameForms(gfConnection, gfBase);

        try
        {
            using var gfHttp = new HttpClient { BaseAddress = new Uri(gfBase) };
            gfHttp.DefaultRequestHeaders.Add("X-Organizer-Key", TestApp.TestOrganizerApiKey);
            await WaitForHealth(gfHttp);

            // Готовим выданную форму в настоящем «Листке».
            var game = await PostJson(gfHttp, "/api/games", new { name = "Игра", description = "" });
            var gameId = game.GetProperty("id").GetInt32();
            await PostJson(gfHttp, $"/api/games/{gameId}/publish", new { });
            var task = await PostJson(gfHttp, "/api/tasks",
                new { gameId, title = "Столица", condition = "Назовите столицу", correctAnswer = "Париж", points = 7 });
            var taskId = task.GetProperty("id").GetInt32();
            await PostJson(gfHttp, $"/api/tasks/{taskId}/publish", new { });
            var sets = await PostJson(gfHttp, "/api/formsets/generate", new { gameId, teamIds = new[] { "team-1" } });
            var setId = sets.EnumerateArray().First().GetProperty("id").GetInt32();
            var form = await PostJson(gfHttp, "/api/forms", new { formSetId = setId, taskId });
            var formId = form.GetProperty("id").GetInt32();
            await PostJson(gfHttp, $"/api/formsets/{setId}/prepare", new { });
            await PostJson(gfHttp, $"/api/formsets/{setId}/print", new { });
            await PostJson(gfHttp, $"/api/formsets/{setId}/issue", new { });

            // «Вердикт» обращается к настоящему «Листку» по HTTP.
            await using var app = await TestApp.CreateDatabase();
            var http = app.Start(gameFormsUrl: gfBase);
            var payload = new { teamId = "team-1", gameId, formId, taskId, answer = "Париж" };

            var created = await http.PostAsJsonAsync("/api/submissions", payload);
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var body = await created.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(formId, body.GetProperty("formId").GetInt32());
            Assert.Equal("team-1", body.GetProperty("teamId").GetString());

            // Повтор после потери ответа возвращает ту же запись без обращения к поставщику.
            var duplicate = await http.PostAsJsonAsync("/api/submissions", payload);
            Assert.Equal(HttpStatusCode.Created, duplicate.StatusCode);
            var replay = await duplicate.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(body.GetProperty("id").GetInt32(), replay.GetProperty("id").GetInt32());
            var incompatible = await http.PostAsJsonAsync("/api/submissions",
                new { teamId = "team-1", gameId, formId, taskId, answer = "другой ответ" });
            Assert.Equal(HttpStatusCode.Conflict, incompatible.StatusCode);

            // В БД «Вердикта» сохранена ровно одна запись со снимком задачи из «Листка».
            await using var db = app.Db();
            var saved = await db.Submissions.SingleAsync();
            Assert.Equal(formId, saved.FormId);
            Assert.Equal("team-1", saved.TeamId);
            Assert.Equal("Назовите столицу", saved.TaskCondition);
            Assert.Equal("Париж", saved.CorrectAnswer);
            Assert.Equal(7, saved.TaskPoints);
            Assert.True(saved.TaskPointsCaptured);
            Assert.Equal(SubmissionStatus.Created, saved.Status);
        }
        finally
        {
            try { gf.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            await DropDatabase(gfDatabase);
        }
    }

    private static async Task WaitForHealth(HttpClient http)
    {
        var deadline = DateTime.UtcNow.AddSeconds(120);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var response = await http.GetAsync("/api/health");
                if (response.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException) { /* процесс ещё поднимается */ }
            await Task.Delay(250);
        }
        throw new TimeoutException("GameFormsService не поднялся за отведённое время.");
    }

    private static async Task<JsonElement> PostJson(HttpClient http, string url, object body)
    {
        var response = await http.PostAsJsonAsync(url, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }
}
