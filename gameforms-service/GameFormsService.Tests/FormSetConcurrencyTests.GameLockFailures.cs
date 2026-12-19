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
    private async Task WaitForNoLockWaiters()
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (await LockWaiters() != 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "Отменённый запрос остался в ожидании блокировки PostgreSQL.");
            await Task.Delay(20);
        }
    }

    [Fact]
    public async Task PublishException_ReleasesTransaction_AndAllowsRetryInSameScope()
    {
        var game = await Post("/api/games", new { name = "Игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        await using (var db = new NpgsqlConnection(connection))
        {
            await db.OpenAsync();
            await using var command = new NpgsqlCommand(
                "UPDATE \"Games\" SET \"Name\" = '' WHERE \"Id\" = @id", db);
            command.Parameters.AddWithValue("id", gameId);
            await command.ExecuteNonQueryAsync();
        }

        using var scope = app.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var workflow = scope.ServiceProvider.GetRequiredService<WorkflowService>();
        var tracked = await dbContext.Games.FindAsync(gameId);
        Assert.NotNull(tracked);

        var error = await Assert.ThrowsAsync<BusinessException>(() => workflow.PublishGame(gameId));
        Assert.Equal(400, error.StatusCode);
        Assert.Equal(GameStatus.Draft, tracked!.Status);

        // Та же область видимости и тот же DbContext должны остаться пригодны после отката.
        tracked.Name = "Восстановленное название";
        await dbContext.SaveChangesAsync();
        var published = await workflow.PublishGame(gameId).WaitAsync(LockTestTimeout);
        Assert.Equal(GameStatus.Published, published.Status);
        var state = await Get($"/api/games/{gameId}");
        Assert.Equal("Published", state.GetProperty("status").GetString());
        Assert.Equal("Восстановленное название", state.GetProperty("name").GetString());
    }

    [Fact]
    public async Task CancelledPublishDuringSave_ReleasesGameLock_AndRollsBack()
    {
        var game = await Post("/api/games", new { name = "Игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        var (blocker, tx) = await HoldPublishGate(gameId);
        using var cts = new CancellationTokenSource();
        var publish = http.PostAsJsonAsync($"/api/games/{gameId}/publish", new { }, cts.Token);
        try
        {
            await WaitForLockWaiters(1); // UPDATE удерживает строку и паузирован тестовым trigger
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await publish.WaitAsync(LockTestTimeout));
            await WaitForNoLockWaiters();
            await tx.CommitAsync();
        }
        finally
        {
            await tx.DisposeAsync();
            await blocker.DisposeAsync();
        }

        var rolledBack = await Get($"/api/games/{gameId}");
        Assert.Equal("Draft", rolledBack.GetProperty("status").GetString());
        var retry = await http.PostAsJsonAsync($"/api/games/{gameId}/publish", new { })
            .WaitAsync(LockTestTimeout);
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.Equal("Published", (await Get($"/api/games/{gameId}")).GetProperty("status").GetString());
    }

    [Fact]
    public async Task CancelledRulesEdit_ReleasesWait_AndLeavesNoPartialChange()
    {
        var game = await Post("/api/games", new { name = "Игра", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        var (blocker, tx) = await HoldGameLock(gameId);
        using var cts = new CancellationTokenSource();
        var edit = http.PutAsJsonAsync($"/api/games/{gameId}/rules",
            new { value = "Не должно сохраниться" }, cts.Token);
        try
        {
            await WaitForLockWaiters(1);
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await edit.WaitAsync(LockTestTimeout));
            // Проверяем отмену на сервере и в Npgsql, а не только отмену задачи HttpClient.
            await WaitForNoLockWaiters();
            await tx.CommitAsync();
        }
        finally
        {
            await tx.DisposeAsync();
            await blocker.DisposeAsync();
        }

        var publish = await http.PostAsJsonAsync($"/api/games/{gameId}/publish", new { })
            .WaitAsync(LockTestTimeout);
        Assert.Equal(HttpStatusCode.OK, publish.StatusCode);
        var state = await Get($"/api/games/{gameId}");
        Assert.Equal("Published", state.GetProperty("status").GetString());
        Assert.Equal("", state.GetProperty("rules").GetString());
    }
}
