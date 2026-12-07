using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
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
    private const string TestOrganizerApiKey = "test-organizer-key";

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
        Environment.SetEnvironmentVariable("OrganizerApiKey", TestOrganizerApiKey);
        app = new WebApplicationFactory<Program>();
        http = app.CreateClient();
        http.DefaultRequestHeaders.Add("X-Organizer-Key", TestOrganizerApiKey);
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

    private async Task<JsonElement> Get(string url)
    {
        var response = await http.GetAsync(url);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<int> FormIdOf(int setId)
    {
        var forms = await Get($"/api/forms?formSetId={setId}");
        return forms.EnumerateArray().First().GetProperty("id").GetInt32();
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

    [Fact]
    public async Task DeleteForm_IsAllowedInCreatedSet_AndRejectedAfterPreparation()
    {
        var (firstTask, secondTask, sets) = await Arrange(1);
        var setId = sets[0];
        var originalFormId = await FormIdOf(setId);

        var delete = await http.DeleteAsync($"/api/forms/{originalFormId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        var afterDelete = await ReadSet(setId);
        Assert.Equal("Created", afterDelete.SetStatus);
        Assert.Empty(afterDelete.Forms);

        var replacement = await http.PostAsJsonAsync("/api/forms", new { formSetId = setId, taskId = secondTask });
        Assert.Equal(HttpStatusCode.Created, replacement.StatusCode);
        var replacementBody = JsonDocument.Parse(await replacement.Content.ReadAsStringAsync()).RootElement;
        var replacementFormId = replacementBody.GetProperty("id").GetInt32();
        var createdState = await ReadSet(setId);
        Assert.Equal("Created", createdState.SetStatus);
        Assert.Equal(new[] { (secondTask, "Created") }, createdState.Forms);

        await Post($"/api/formsets/{setId}/prepare");
        var rejected = await http.DeleteAsync($"/api/forms/{replacementFormId}");
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        var preparedState = await ReadSet(setId);
        Assert.Equal("Prepared", preparedState.SetStatus);
        Assert.Equal(new[] { (secondTask, "Prepared") }, preparedState.Forms);
        Assert.NotEqual(firstTask, preparedState.Forms.Single().TaskId);
    }

    [Fact]
    public async Task DeleteFormAndPrepareSet_AreSerializedBySetLock()
    {
        var (_, _, sets) = await Arrange(1);
        var setId = sets[0];
        var formId = await FormIdOf(setId);

        var (blocker, tx) = await HoldSetLock(setId);
        var delete = http.DeleteAsync($"/api/forms/{formId}");
        await WaitForLockWaiters(1);
        var prepare = http.PostAsJsonAsync($"/api/formsets/{setId}/prepare", new { });
        await WaitForLockWaiters(2);
        await tx.CommitAsync();
        await blocker.DisposeAsync();

        var deleteStatus = (await delete).StatusCode;
        var prepareStatus = (await prepare).StatusCode;
        var state = await ReadSet(setId);
        if (deleteStatus == HttpStatusCode.NoContent)
        {
            Assert.Equal(HttpStatusCode.Conflict, prepareStatus); // пустой комплект нельзя подготовить
            Assert.Equal("Created", state.SetStatus);
            Assert.Empty(state.Forms);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, deleteStatus);
            Assert.Equal(HttpStatusCode.OK, prepareStatus);
            Assert.Equal("Prepared", state.SetStatus);
            Assert.Single(state.Forms);
            Assert.Equal("Prepared", state.Forms.Single().Status);
        }
    }

    [Fact]
    public async Task FormSetList_IsPagedByGame_AndFormsCanBeLimitedToVisibleSetIds()
    {
        var (_, _, sets) = await Arrange(3);
        var set = await Get($"/api/formsets/{sets[0]}");
        var gameId = set.GetProperty("gameId").GetInt32();

        var firstPage = await Get($"/api/formsets?gameId={gameId}&page=1&pageSize=2");
        Assert.Equal(3, firstPage.GetProperty("totalCount").GetInt32());
        var firstIds = firstPage.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetInt32()).ToArray();
        Assert.Equal(2, firstIds.Length);

        var secondPage = await Get($"/api/formsets?gameId={gameId}&page=2&pageSize=2");
        Assert.Equal(3, secondPage.GetProperty("totalCount").GetInt32());
        var secondIds = secondPage.GetProperty("items").EnumerateArray()
            .Select(item => item.GetProperty("id").GetInt32()).ToArray();
        Assert.Single(secondIds);
        Assert.Empty(firstIds.Intersect(secondIds));

        var query = string.Join("&", firstIds.Select(id => $"formSetIds={id}"));
        var visibleForms = await Get($"/api/forms?{query}");
        var returnedSetIds = visibleForms.EnumerateArray()
            .Select(item => item.GetProperty("formSetId").GetInt32()).Distinct().ToArray();
        Assert.Equal(2, visibleForms.GetArrayLength());
        Assert.All(returnedSetIds, id => Assert.Contains(id, firstIds));
    }

    [Fact]
    public async Task GameSummaryIncludesTaskCounts_AndTaskListCanBeScopedToOneGame()
    {
        var firstGame = await Post("/api/games", new { name = "Игра A", description = "" });
        var firstGameId = firstGame.GetProperty("id").GetInt32();
        var secondGame = await Post("/api/games", new { name = "Игра B", description = "" });
        var secondGameId = secondGame.GetProperty("id").GetInt32();
        await Post($"/api/games/{firstGameId}/publish");
        await Post($"/api/games/{secondGameId}/publish");

        var publishedTask = await Post("/api/tasks", new
        {
            gameId = firstGameId, title = "Опубликованная", condition = "Условие", correctAnswer = "42", points = 2
        });
        var publishedTaskId = publishedTask.GetProperty("id").GetInt32();
        await Post($"/api/tasks/{publishedTaskId}/publish");
        await Post("/api/tasks", new
        {
            gameId = firstGameId, title = "Черновик", condition = "Условие", correctAnswer = "43", points = 1
        });
        await Post("/api/tasks", new
        {
            gameId = secondGameId, title = "Другая игра", condition = "Условие", correctAnswer = "44", points = 1
        });

        var scoped = await Get($"/api/tasks?gameId={firstGameId}");
        Assert.Equal(2, scoped.GetArrayLength());
        Assert.All(scoped.EnumerateArray(), task => Assert.Equal(firstGameId, task.GetProperty("gameId").GetInt32()));

        var summaries = await Get("/api/games");
        var firstSummary = summaries.EnumerateArray().Single(game => game.GetProperty("id").GetInt32() == firstGameId);
        Assert.Equal(2, firstSummary.GetProperty("taskCount").GetInt32());
        Assert.Equal(1, firstSummary.GetProperty("publishedTaskCount").GetInt32());

        var page = await Get("/api/games?page=2&pageSize=1");
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(3, page.GetProperty("taskCount").GetInt32());
        Assert.Equal(1, page.GetProperty("publishedTaskCount").GetInt32());
        Assert.Equal(firstGameId, page.GetProperty("items")[0].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task TaskApiRequiresOrganizerKeyWhenConfigured()
    {
        const string organizerKey = "test-organizer-key";
        var game = await Post("/api/games", new { name = "Закрытая игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        var task = await Post("/api/tasks", new
        {
            gameId, title = "Закрытая задача", condition = "Условие", correctAnswer = "Эталон", points = 1
        });
        var taskId = task.GetProperty("id").GetInt32();

        await using var securedApp = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["OrganizerApiKey"] = organizerKey })));
        using var securedHttp = securedApp.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await securedHttp.GetAsync("/api/tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await securedHttp.GetAsync($"/api/tasks/{taskId}")).StatusCode);
        var unauthorizedCreate = await securedHttp.PostAsJsonAsync("/api/tasks", new
        {
            gameId, title = "Без прав", condition = "", correctAnswer = "", points = 1
        });
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedCreate.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PostAsJsonAsync("/api/games", new { name = "Без ключа", description = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PutAsJsonAsync($"/api/games/{gameId}/rules", new { value = "Изменено" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PutAsJsonAsync($"/api/games/{gameId}/form-rules", new { value = "Изменено" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PostAsync($"/api/games/{gameId}/publish", content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PostAsJsonAsync("/api/formsets/generate", new { gameId, teamIds = new[] { "team-unauthorized" } })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PostAsync("/api/formsets/1/prepare", content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PostAsync("/api/formsets/1/print", content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PostAsync("/api/formsets/1/issue", content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PostAsJsonAsync("/api/forms", new { formSetId = 1, taskId })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PostAsync("/api/forms/1/prepare", content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.PostAsync("/api/forms/1/print", content: null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await securedHttp.DeleteAsync("/api/forms/1")).StatusCode);

        using var getTask = new HttpRequestMessage(HttpMethod.Get, $"/api/tasks/{taskId}");
        getTask.Headers.Add("X-Organizer-Key", organizerKey);
        var authorizedTask = await securedHttp.SendAsync(getTask);
        Assert.Equal(HttpStatusCode.OK, authorizedTask.StatusCode);
        var taskBody = await authorizedTask.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Эталон", taskBody.GetProperty("correctAnswer").GetString());

        using var createTask = new HttpRequestMessage(HttpMethod.Post, "/api/tasks")
        {
            Content = JsonContent.Create(new
            {
                gameId, title = "Задача организатора", condition = "Условие", correctAnswer = "Ответ", points = 1
            })
        };
        createTask.Headers.Add("X-Organizer-Key", organizerKey);
        Assert.Equal(HttpStatusCode.Created, (await securedHttp.SendAsync(createTask)).StatusCode);

        await using var unconfiguredApp = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["OrganizerApiKey"] = "" })));
        using var unconfiguredHttp = unconfiguredApp.CreateClient();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await unconfiguredHttp.GetAsync("/api/tasks")).StatusCode);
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

    // Внешняя транзакция удерживает строку комплекта: оба запроса гарантированно доходят
    // до блокировки, и порядок их выполнения определяет PostgreSQL, а не случай.
    // Возвращает соединение и транзакцию; commit транзакции освобождает строку.
    private async Task<(NpgsqlConnection Connection, NpgsqlTransaction Tx)> HoldSetLock(int setId)
    {
        var blocker = new NpgsqlConnection(connection);
        await blocker.OpenAsync();
        var tx = await blocker.BeginTransactionAsync();
        await using var lockCmd = new NpgsqlCommand("SELECT 1 FROM \"FormSets\" WHERE \"Id\" = @id FOR UPDATE", blocker, tx);
        lockCmd.Parameters.AddWithValue("id", setId);
        await lockCmd.ExecuteScalarAsync();
        return (blocker, tx);
    }

    [Fact]
    public async Task ParallelPrintSet_OnlyOneSucceeds_AndSetStaysPrinted()
    {
        var (_, _, sets) = await Arrange(1);
        var setId = sets[0];
        await Post($"/api/formsets/{setId}/prepare");

        var (blocker, tx) = await HoldSetLock(setId);
        var first = http.PostAsJsonAsync($"/api/formsets/{setId}/print", new { });
        await WaitForLockWaiters(1);
        var second = http.PostAsJsonAsync($"/api/formsets/{setId}/print", new { });
        await WaitForLockWaiters(2);
        await tx.CommitAsync();
        await blocker.DisposeAsync();

        var statuses = new[] { (await first).StatusCode, (await second).StatusCode };
        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Conflict));
        var state = await ReadSet(setId);
        Assert.Equal("Printed", state.SetStatus);
        Assert.All(state.Forms, f => Assert.Equal("Printed", f.Status));
    }

    [Fact]
    public async Task ParallelPrepareForm_OnlyOneSucceeds_FormStaysPrepared()
    {
        var (_, _, sets) = await Arrange(1);
        var setId = sets[0];
        var formId = await FormIdOf(setId);

        var (blocker, tx) = await HoldSetLock(setId);
        var first = http.PostAsJsonAsync($"/api/forms/{formId}/prepare", new { });
        await WaitForLockWaiters(1);
        var second = http.PostAsJsonAsync($"/api/forms/{formId}/prepare", new { });
        await WaitForLockWaiters(2);
        await tx.CommitAsync();
        await blocker.DisposeAsync();

        var statuses = new[] { (await first).StatusCode, (await second).StatusCode };
        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(1, statuses.Count(s => s == HttpStatusCode.Conflict));
        var state = await ReadSet(setId);
        Assert.Equal("Created", state.SetStatus);
        Assert.All(state.Forms, f => Assert.Equal("Prepared", f.Status));
    }

    [Fact]
    public async Task ConcurrentPrintSetAndIssueSet_NeverRollsBackIssuedSet()
    {
        var (_, _, sets) = await Arrange(2);

        // 1) Набор в Prepared: конкурентные PrintSet и IssueSet согласованы по конечному статусу.
        var fromPrepared = sets[0];
        await Post($"/api/formsets/{fromPrepared}/prepare");
        var (b1, tx1) = await HoldSetLock(fromPrepared);
        var print1 = http.PostAsJsonAsync($"/api/formsets/{fromPrepared}/print", new { });
        await WaitForLockWaiters(1);
        var issue1 = http.PostAsJsonAsync($"/api/formsets/{fromPrepared}/issue", new { });
        await WaitForLockWaiters(2);
        await tx1.CommitAsync();
        await b1.DisposeAsync();

        Assert.Equal(HttpStatusCode.OK, (await print1).StatusCode);
        var issue1Status = (await issue1).StatusCode;
        var state1 = await ReadSet(fromPrepared);
        if (issue1Status == HttpStatusCode.OK) Assert.Equal("Issued", state1.SetStatus);
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, issue1Status);
            Assert.Equal("Printed", state1.SetStatus);
        }
        Assert.All(state1.Forms, f => Assert.Equal("Printed", f.Status));

        // 2) Набор уже Printed: конкурентные IssueSet и PrintSet никогда не откатывают Issued обратно в Printed.
        var fromPrinted = sets[1];
        var formId = await FormIdOf(fromPrinted);
        await Post($"/api/formsets/{fromPrinted}/prepare");
        await Post($"/api/formsets/{fromPrinted}/print");

        var (b2, tx2) = await HoldSetLock(fromPrinted);
        var issue2 = http.PostAsJsonAsync($"/api/formsets/{fromPrinted}/issue", new { });
        await WaitForLockWaiters(1);
        var print2 = http.PostAsJsonAsync($"/api/formsets/{fromPrinted}/print", new { });
        await WaitForLockWaiters(2);
        await tx2.CommitAsync();
        await b2.DisposeAsync();

        Assert.Equal(HttpStatusCode.OK, (await issue2).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await print2).StatusCode);
        var state2 = await ReadSet(fromPrinted);
        Assert.Equal("Issued", state2.SetStatus);
        Assert.All(state2.Forms, f => Assert.Equal("Printed", f.Status));
        var catalog = await Get("/api/forms/issued");
        Assert.Contains(catalog.EnumerateArray(), f => f.GetProperty("formId").GetInt32() == formId);
    }

    [Fact]
    public async Task ConcurrentPrepareFormAndPrintForm_PrintCannotJumpAhead()
    {
        var (_, _, sets) = await Arrange(2);

        // 1) Новая форма в новом наборе: PrintForm не обгоняет PrepareForm.
        var setId = sets[0];
        var formId = await FormIdOf(setId);

        var (blocker, tx) = await HoldSetLock(setId);
        var prepare = http.PostAsJsonAsync($"/api/forms/{formId}/prepare", new { });
        await WaitForLockWaiters(1);
        var print = http.PostAsJsonAsync($"/api/forms/{formId}/print", new { });
        await WaitForLockWaiters(2);
        await tx.CommitAsync();
        await blocker.DisposeAsync();

        Assert.Equal(HttpStatusCode.OK, (await prepare).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await print).StatusCode);
        var state = await ReadSet(setId);
        Assert.Equal("Created", state.SetStatus);
        Assert.All(state.Forms, f => Assert.Equal("Prepared", f.Status));

        // 2) Подготовленная форма в подготовленном наборе: конкурентные PrintForm и PrepareForm
        // никогда не возвращают напечатанную форму обратно в Prepared.
        var preparedSet = sets[1];
        var preparedForm = await FormIdOf(preparedSet);
        await Post($"/api/formsets/{preparedSet}/prepare");

        var (b2, tx2) = await HoldSetLock(preparedSet);
        var print2 = http.PostAsJsonAsync($"/api/forms/{preparedForm}/print", new { });
        await WaitForLockWaiters(1);
        var prepare2 = http.PostAsJsonAsync($"/api/forms/{preparedForm}/prepare", new { });
        await WaitForLockWaiters(2);
        await tx2.CommitAsync();
        await b2.DisposeAsync();

        Assert.Equal(HttpStatusCode.OK, (await print2).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await prepare2).StatusCode);
        var state2 = await ReadSet(preparedSet);
        Assert.Equal("Prepared", state2.SetStatus);
        Assert.All(state2.Forms, f => Assert.Equal("Printed", f.Status));
    }

    [Fact]
    public async Task SequencePreparePrintIssue_IssuesOnce_AndStaysIssued()
    {
        var (_, _, sets) = await Arrange(1);
        var setId = sets[0];
        var formId = await FormIdOf(setId);

        await Post($"/api/formsets/{setId}/prepare");
        Assert.Equal("Prepared", (await ReadSet(setId)).SetStatus);
        await Post($"/api/formsets/{setId}/print");
        Assert.Equal("Printed", (await ReadSet(setId)).SetStatus);
        await Post($"/api/formsets/{setId}/issue");
        var issued = await ReadSet(setId);
        Assert.Equal("Issued", issued.SetStatus);
        Assert.All(issued.Forms, f => Assert.Equal("Printed", f.Status));

        // Выданный комплект доступен в справочнике выданных форм.
        var catalog = await Get("/api/forms/issued");
        Assert.Contains(catalog.EnumerateArray(), f => f.GetProperty("formId").GetInt32() == formId);

        // Повторная выдача запрещена, комплект остаётся Issued.
        var repeat = await http.PostAsJsonAsync($"/api/formsets/{setId}/issue", new { });
        Assert.Equal(HttpStatusCode.Conflict, repeat.StatusCode);
        Assert.Equal("Issued", (await ReadSet(setId)).SetStatus);
    }
}
