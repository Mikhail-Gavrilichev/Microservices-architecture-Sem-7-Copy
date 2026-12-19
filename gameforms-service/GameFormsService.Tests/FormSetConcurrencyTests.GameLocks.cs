using System.Net;
using System.Net.Http.Json;
using GameFormsService.Data;
using GameFormsService.Models;
using GameFormsService.Services;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace GameFormsService.Tests;

public partial class FormSetConcurrencyTests
{
    private static readonly TimeSpan LockTestTimeout = TimeSpan.FromSeconds(10);

    // Внешняя транзакция удерживает именно строку игры. Запросы не просто запускаются
    // одновременно: WaitForLockWaiters подтверждает, что оба дошли до этой блокировки.
    private async Task<(NpgsqlConnection Connection, NpgsqlTransaction Tx)> HoldGameLock(int gameId)
    {
        var blocker = new NpgsqlConnection(connection);
        await blocker.OpenAsync();
        var tx = await blocker.BeginTransactionAsync();
        await using var lockCmd = new NpgsqlCommand(
            "SELECT 1 FROM \"Games\" WHERE \"Id\" = @id FOR UPDATE", blocker, tx);
        lockCmd.Parameters.AddWithValue("id", gameId);
        await lockCmd.ExecuteScalarAsync();
        return (blocker, tx);
    }

    private const long PublishGate = 781247;

    // Тестовый триггер паузирует UPDATE публикации после захвата строки игры, но до commit.
    // Внешняя транзакция удерживает advisory-блокировку и тем самым задаёт порядок:
    // публикация обязана завершиться раньше уже ожидающей правки. Это только временная БД теста.
    private async Task<(NpgsqlConnection Connection, NpgsqlTransaction Tx)> HoldPublishGate(int gameId)
    {
        await using (var setup = new NpgsqlConnection(connection))
        {
            await setup.OpenAsync();
            await using var command = new NpgsqlCommand($"""
                CREATE FUNCTION "PauseGamePublish"() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    IF NEW."Id" = {gameId} AND NEW."Status" = 'Published' AND OLD."Status" = 'Draft' THEN
                        PERFORM pg_advisory_xact_lock({PublishGate});
                    END IF;
                    RETURN NEW;
                END;
                $$;
                CREATE TRIGGER "PauseGamePublish" BEFORE UPDATE ON "Games"
                FOR EACH ROW EXECUTE FUNCTION "PauseGamePublish"();
                """, setup);
            await command.ExecuteNonQueryAsync();
        }

        var blocker = new NpgsqlConnection(connection);
        await blocker.OpenAsync();
        var tx = await blocker.BeginTransactionAsync();
        await using var gate = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@key)", blocker, tx);
        gate.Parameters.AddWithValue("key", PublishGate);
        await gate.ExecuteScalarAsync();
        return (blocker, tx);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GameRulesEditAndPublish_AreSerializedByGameLock(bool formRules)
    {
        var game = await Post("/api/games", new { name = "Игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        var operation = formRules ? "form-rules" : "rules";
        var property = formRules ? "formRules" : "rules";

        var (blocker, tx) = await HoldPublishGate(gameId);
        var publish = http.PostAsJsonAsync($"/api/games/{gameId}/publish", new { });
        Task<HttpResponseMessage> edit = null!;
        try
        {
            await WaitForLockWaiters(1); // публикация ждёт тестовый gate, удерживая строку игры
            edit = http.PutAsJsonAsync($"/api/games/{gameId}/{operation}", new { value = "Новые правила" });
            await WaitForLockWaiters(2); // правка гарантированно ждёт именно публикацию
            await tx.CommitAsync();      // публикация завершается первой
        }
        finally
        {
            await tx.DisposeAsync();
            await blocker.DisposeAsync();
        }

        var publishResponse = await publish.WaitAsync(LockTestTimeout);
        var editResponse = await edit.WaitAsync(LockTestTimeout);
        Assert.Equal(HttpStatusCode.OK, publishResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, editResponse.StatusCode);
        var state = await Get($"/api/games/{gameId}");
        Assert.Equal("Published", state.GetProperty("status").GetString());
        Assert.Equal("", state.GetProperty(property).GetString());
        Assert.Equal("", state.GetProperty(formRules ? "rules" : "formRules").GetString());
    }

    [Fact]
    public async Task ParallelGameRulesEdits_AllowOnlySequentialFinalStates()
    {
        var game = await Post("/api/games", new { name = "Игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        const string firstValue = "Правила A";
        const string secondValue = "Правила B";

        var (blocker, tx) = await HoldGameLock(gameId);
        var first = http.PutAsJsonAsync($"/api/games/{gameId}/rules", new { value = firstValue });
        Task<HttpResponseMessage> second = null!;
        try
        {
            await WaitForLockWaiters(1);
            second = http.PutAsJsonAsync($"/api/games/{gameId}/rules", new { value = secondValue });
            await WaitForLockWaiters(2);
            await tx.CommitAsync();
        }
        finally
        {
            await tx.DisposeAsync();
            await blocker.DisposeAsync();
        }

        var responses = await Task.WhenAll(first, second).WaitAsync(LockTestTimeout);
        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        var state = await Get($"/api/games/{gameId}");
        Assert.Equal("Draft", state.GetProperty("status").GetString());
        var finalRules = state.GetProperty("rules").GetString();
        Assert.True(finalRules is firstValue or secondValue, $"Недопустимое итоговое значение: {finalRules}");
        Assert.Equal("", state.GetProperty("formRules").GetString());
    }

    [Fact]
    public async Task PublishOfDifferentGame_DoesNotWaitForFirstGameLock()
    {
        var firstGame = await Post("/api/games", new { name = "Первая", description = "" });
        var secondGame = await Post("/api/games", new { name = "Вторая", description = "" });
        var firstId = firstGame.GetProperty("id").GetInt32();
        var secondId = secondGame.GetProperty("id").GetInt32();

        var (blocker, tx) = await HoldGameLock(firstId);
        var firstPublish = http.PostAsJsonAsync($"/api/games/{firstId}/publish", new { });
        HttpResponseMessage? secondResponse = null;
        try
        {
            await WaitForLockWaiters(1);
            // Первая транзакция ещё удерживает строку: вторая игра обязана завершиться сейчас.
            secondResponse = await http.PostAsJsonAsync($"/api/games/{secondId}/publish", new { })
                .WaitAsync(TimeSpan.FromSeconds(5));
            await tx.CommitAsync();
        }
        finally
        {
            await tx.DisposeAsync();
            await blocker.DisposeAsync();
        }

        Assert.Equal(HttpStatusCode.OK, secondResponse!.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await firstPublish.WaitAsync(LockTestTimeout)).StatusCode);
        Assert.Equal("Published", (await Get($"/api/games/{firstId}")).GetProperty("status").GetString());
        Assert.Equal("Published", (await Get($"/api/games/{secondId}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task ParallelPublishGame_OnlyOneSucceeds()
    {
        var game = await Post("/api/games", new { name = "Игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();

        var (blocker, tx) = await HoldGameLock(gameId);
        var first = http.PostAsJsonAsync($"/api/games/{gameId}/publish", new { });
        Task<HttpResponseMessage> second = null!;
        try
        {
            await WaitForLockWaiters(1);
            second = http.PostAsJsonAsync($"/api/games/{gameId}/publish", new { });
            await WaitForLockWaiters(2);
            await tx.CommitAsync();
        }
        finally
        {
            await tx.DisposeAsync();
            await blocker.DisposeAsync();
        }

        var statuses = (await Task.WhenAll(first, second).WaitAsync(LockTestTimeout))
            .Select(response => response.StatusCode).ToArray();
        Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.OK));
        Assert.Equal(1, statuses.Count(status => status == HttpStatusCode.Conflict));
        Assert.Equal("Published", (await Get($"/api/games/{gameId}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task RepeatedRequests_KeepExistingSemantics()
    {
        var game = await Post("/api/games", new { name = "Игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();

        foreach (var _ in Enumerable.Range(0, 2))
            Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync(
                $"/api/games/{gameId}/rules", new { value = "Те же правила" })).StatusCode);
        var draft = await Get($"/api/games/{gameId}");
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Equal("Те же правила", draft.GetProperty("rules").GetString());

        Assert.Equal(HttpStatusCode.OK, (await http.PostAsJsonAsync(
            $"/api/games/{gameId}/publish", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsJsonAsync(
            $"/api/games/{gameId}/publish", new { })).StatusCode);
        Assert.Single((await Get("/api/games")).EnumerateArray());
        Assert.Equal("Published", (await Get($"/api/games/{gameId}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task LockedRulesEdit_RefreshesPreviouslyTrackedGame()
    {
        var game = await Post("/api/games", new { name = "Игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        var tracked = await db.Games.FindAsync(gameId);
        Assert.NotNull(tracked);
        Assert.Equal(GameStatus.Draft, tracked!.Status);

        await using var blocker = new NpgsqlConnection(connection);
        await blocker.OpenAsync();
        await using var tx = await blocker.BeginTransactionAsync();
        await using (var lockCmd = new NpgsqlCommand(
            "SELECT 1 FROM \"Games\" WHERE \"Id\" = @id FOR UPDATE", blocker, tx))
        {
            lockCmd.Parameters.AddWithValue("id", gameId);
            await lockCmd.ExecuteScalarAsync();
        }
        await using (var publishCmd = new NpgsqlCommand(
            "UPDATE \"Games\" SET \"Status\" = 'Published' WHERE \"Id\" = @id", blocker, tx))
        {
            publishCmd.Parameters.AddWithValue("id", gameId);
            await publishCmd.ExecuteNonQueryAsync();
        }

        // Пока сервис ожидает строку, другая транзакция публикует игру. Даже если DbContext
        // уже отслеживал Draft, проверка после блокировки должна увидеть Published.
        var edit = workflow.UpdateGameText(gameId, "Позднее изменение", false);
        await WaitForLockWaiters(1);
        await tx.CommitAsync();
        var error = await Assert.ThrowsAsync<BusinessException>(async () => await edit.WaitAsync(LockTestTimeout));
        Assert.Equal(409, error.StatusCode);

        var state = await Get($"/api/games/{gameId}");
        Assert.Equal("Published", state.GetProperty("status").GetString());
        Assert.Equal("", state.GetProperty("rules").GetString());
    }
}
