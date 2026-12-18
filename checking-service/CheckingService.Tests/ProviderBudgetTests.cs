using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using CheckingService.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckingService.Tests;

public class ProviderBudgetTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    public async Task FailedReceive_IsAtomic_AndRetryAfterRecoveryWorks(bool cancelCaller, bool failTask, bool hangTask)
    {
        var recovered = false;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var provider = builder.Build();
        provider.MapGet("/api/forms/issued", async (HttpContext context) =>
        {
            if (!recovered && !failTask && !hangTask)
            {
                entered.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, context.RequestAborted); }
                catch (OperationCanceledException) { cancelled.TrySetResult(); throw; }
            }
            return Results.Json(new[] { new IssuedForm(101, 1, "game", "team-1", 5, "condition") });
        });
        provider.MapGet("/api/tasks/5", async (HttpContext context) =>
        {
            if (!recovered && hangTask)
            {
                entered.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, context.RequestAborted); }
                catch (OperationCanceledException) { cancelled.TrySetResult(); throw; }
            }
            return !recovered && failTask ? Results.StatusCode(503)
                : Results.Json(new TaskReference("42", "condition", 7));
        });
        await provider.StartAsync();
        var address = provider.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        await using var app = await TestApp.CreateDatabase();
        Environment.SetEnvironmentVariable("GameFormsTimeoutSeconds", "0.4");
        try
        {
            using var http = app.Start(gameFormsUrl: address);
            var payload = new { teamId = "team-1", gameId = 1, formId = 101, taskId = 5, answer = "42" };
            using var cts = new CancellationTokenSource();
            var watch = Stopwatch.StartNew();
            var receiving = http.PostAsJsonAsync("/api/submissions", payload, cts.Token);
            if (cancelCaller)
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                cts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await receiving);
            }
            else Assert.Equal(HttpStatusCode.BadGateway, (await receiving).StatusCode);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Elapsed: {watch.Elapsed}");
            if (!failTask) await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await using (var db = app.Db())
            {
                Assert.Equal(0, await db.Submissions.CountAsync());
                Assert.Equal(0, await db.CheckRequests.CountAsync());
            }
            recovered = true;
            Assert.Equal(HttpStatusCode.Created, (await http.PostAsJsonAsync("/api/submissions", payload)).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await http.PostAsJsonAsync("/api/submissions", payload)).StatusCode);
            await using var finalDb = app.Db();
            Assert.Equal(1, await finalDb.Submissions.CountAsync());
        }
        finally { Environment.SetEnvironmentVariable("GameFormsTimeoutSeconds", null); }
    }
}
