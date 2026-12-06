using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace GameFormsService.Tests;

// Регрессия: добавление формы и подготовка комплекта на реальной PostgreSQL.
// Строка подключения к серверу: переменная TEST_POSTGRES (по умолчанию локальный postgres).
public class FormSetConcurrencyTests : IAsyncLifetime
{
    private static readonly string Server = Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=5432;Username=postgres;Password=postgres";

    private readonly string database = $"gameforms_test_{Guid.NewGuid():N}";
    private string connection = "";
    private WebApplicationFactory<Program> app = null!;
    private HttpClient http = null!;

    public async Task InitializeAsync()
    {
        await using (var admin = new NpgsqlConnection(Server))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }
        connection = new NpgsqlConnectionStringBuilder(Server) { Database = database, Pooling = false }.ConnectionString;
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", connection);
        app = new WebApplicationFactory<Program>();
        http = app.CreateClient();
    }

    public async Task DisposeAsync()
    {
        http.Dispose();
        await app.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Server);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
    }

    private async Task<JsonElement> Post(string url, object? body = null, HttpStatusCode? expected = null)
    {
        var response = await http.PostAsJsonAsync(url, body ?? new { });
        var text = await response.Content.ReadAsStringAsync();
        if (expected.HasValue) Assert.True(expected == response.StatusCode, $"{url}: {(int)response.StatusCode} {text}");
        else Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<int> PublishedTask(int gameId, string title)
    {
        var task = await Post("/api/tasks", new { gameId, title, condition = "Условие " + title, correctAnswer = "42", points = 7 });
        var id = task.GetProperty("id").GetInt32();
        await Post($"/api/tasks/{id}/publish");
        return id;
    }

    /// <summary>Игра, две опубликованные задачи и комплекты; в каждом комплекте уже есть форма с первой задачей.</summary>
    private async Task<(int FirstTask, int SecondTask, int[] Sets)> Arrange(int teams)
    {
        var game = await Post("/api/games", new { name = "Игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        await Post($"/api/games/{gameId}/publish");
        var first = await PublishedTask(gameId, "T1");
        var second = await PublishedTask(gameId, "T2");
        var sets = await Post("/api/formsets/generate", new { gameId, teamIds = Enumerable.Range(1, teams).Select(i => $"team-{i}").ToArray() },
            HttpStatusCode.Created);
        var setIds = sets.EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToArray();
        foreach (var set in setIds) await Post("/api/forms", new { formSetId = set, taskId = first }, HttpStatusCode.Created);
        return (first, second, setIds);
    }

    private async Task<(string SetStatus, List<(int TaskId, string Status)> Forms)> ReadSet(int setId)
    {
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        await using var setCmd = new NpgsqlCommand("SELECT \"Status\" FROM \"FormSets\" WHERE \"Id\" = @id", db);
        setCmd.Parameters.AddWithValue("id", setId);
        var status = (string)(await setCmd.ExecuteScalarAsync())!;
        await using var formsCmd = new NpgsqlCommand("SELECT \"TaskId\", \"Status\" FROM \"Forms\" WHERE \"FormSetId\" = @id ORDER BY \"Id\"", db);
        formsCmd.Parameters.AddWithValue("id", setId);
        var forms = new List<(int, string)>();
        await using var reader = await formsCmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) forms.Add((reader.GetInt32(0), reader.GetString(1)));
        return (status, forms);
    }

    private async Task<int> LockWaiters()
    {
        await using var db = new NpgsqlConnection(Server);
        await db.OpenAsync();
        await using var cmd = new NpgsqlCommand(
            "SELECT count(*) FROM pg_stat_activity WHERE datname = @db AND wait_event_type = 'Lock'", db);
        cmd.Parameters.AddWithValue("db", database);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private async Task WaitForLockWaiters(int count)
    {
        // Ожидание условия в БД (а не фиксированная задержка): запрос дошёл до блокировки строки.
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (await LockWaiters() < count)
        {
            Assert.True(DateTime.UtcNow < deadline, $"Ожидалось {count} транзакций в ожидании блокировки.");
            await Task.Delay(20);
        }
    }

    private static void AssertConsistent(int setId, (string SetStatus, List<(int TaskId, string Status)> Forms) state,
        HttpStatusCode createStatus, HttpStatusCode prepareStatus, int secondTask)
    {
        var details = $"set {setId}: {state.SetStatus}; forms: {string.Join(", ", state.Forms)}; create {(int)createStatus}, prepare {(int)prepareStatus}";
        Assert.True(prepareStatus == HttpStatusCode.OK, details);
        Assert.Equal("Prepared", state.SetStatus);
        // Главный инвариант: в подготовленном комплекте нет неподготовленных форм.
        Assert.All(state.Forms, f => Assert.True(f.Status == "Prepared", details));
        var added = state.Forms.Any(f => f.TaskId == secondTask);
        if (createStatus == HttpStatusCode.Created) Assert.True(added, details);
        else
        {
            Assert.True(createStatus == HttpStatusCode.Conflict, details);
            Assert.False(added, details);
        }
    }

    [Fact]
    public async Task CreateFormWaitingBehindPrepareSet_DoesNotLeaveCreatedFormInPreparedSet()
    {
        var (_, second, sets) = await Arrange(1);
        var setId = sets[0];

        // Внешняя транзакция удерживает строку комплекта, поэтому оба запроса гарантированно
        // доходят до точки конфликта, и порядок их выполнения определяет PostgreSQL, а не случай.
        await using var blocker = new NpgsqlConnection(connection);
        await blocker.OpenAsync();
        await using var tx = await blocker.BeginTransactionAsync();
        await using (var lockCmd = new NpgsqlCommand("SELECT 1 FROM \"FormSets\" WHERE \"Id\" = @id FOR UPDATE", blocker, tx))
        {
            lockCmd.Parameters.AddWithValue("id", setId);
            await lockCmd.ExecuteScalarAsync();
        }

        var create = http.PostAsJsonAsync("/api/forms", new { formSetId = setId, taskId = second });
        await WaitForLockWaiters(1);
        var prepare = http.PostAsJsonAsync($"/api/formsets/{setId}/prepare", new { });
        await WaitForLockWaiters(2);
        await tx.CommitAsync();

        var createResponse = await create;
        var prepareResponse = await prepare;
        AssertConsistent(setId, await ReadSet(setId), createResponse.StatusCode, prepareResponse.StatusCode, second);

        // Комплект печатается, то есть сценарий «подготовка → печать» не сломан.
        await Post($"/api/formsets/{setId}/print");
        var printed = await ReadSet(setId);
        Assert.Equal("Printed", printed.SetStatus);
        Assert.All(printed.Forms, f => Assert.Equal("Printed", f.Status));
    }

    [Fact]
    public async Task ParallelCreateFormAndPrepareSet_KeepsSetConsistent()
    {
        const int rounds = 25;
        var (_, second, sets) = await Arrange(rounds);
        foreach (var setId in sets)
        {
            using var start = new SemaphoreSlim(0);
            var create = Task.Run(async () => { await start.WaitAsync(); return await http.PostAsJsonAsync("/api/forms", new { formSetId = setId, taskId = second }); });
            var prepare = Task.Run(async () => { await start.WaitAsync(); return await http.PostAsJsonAsync($"/api/formsets/{setId}/prepare", new { }); });
            start.Release(2);
            var createResponse = await create;
            var prepareResponse = await prepare;
            AssertConsistent(setId, await ReadSet(setId), createResponse.StatusCode, prepareResponse.StatusCode, second);
            var print = await http.PostAsJsonAsync($"/api/formsets/{setId}/print", new { });
            Assert.Equal(HttpStatusCode.OK, print.StatusCode);
        }
    }
}
