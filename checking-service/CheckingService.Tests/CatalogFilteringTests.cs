using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckingService.Tests;

// Каталог форм: «Вердикт» не выгружает весь каталог «Листка», а передаёт команду
// из проверенной сессии; фильтрация выполняется на стороне «Листка».
public class CatalogFilteringTests
{
    private static readonly CheckingService.Services.IssuedForm[] All =
    {
        new(101, 1, "Игра", "team-1", 5, "Условие 5"),
        new(102, 1, "Игра", "team-2", 5, "Условие 5"),
        new(103, 2, "Игра 2", "team-1", 6, "Условие 6"),
    };

    [Fact]
    public async Task Catalog_RequestsOnlyAuthenticatedTeam_AndIgnoresSpoofedTeamId()
    {
        var seenQueries = new List<string>();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var provider = builder.Build();
        provider.MapGet("/api/forms/issued", (HttpContext context) =>
        {
            seenQueries.Add(context.Request.QueryString.ToString());
            var q = context.Request.Query;
            var result = All.Where(f =>
                (!q.TryGetValue("teamId", out var team) || f.TeamId == team.ToString()) &&
                (!q.TryGetValue("gameId", out var game) || f.GameId == int.Parse(game.ToString())) &&
                (!q.TryGetValue("taskId", out var task) || f.TaskId == int.Parse(task.ToString())) &&
                (!q.TryGetValue("formId", out var form) || f.FormId == int.Parse(form.ToString()))).ToArray();
            return Results.Json(result);
        });
        provider.MapGet("/api/tasks/{id:int}", (int id) =>
            Results.Json(new CheckingService.Services.TaskReference("42", "Условие задачи", 7)));
        await provider.StartAsync();
        var address = provider.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        await using var providerDisposable = provider;

        await using var app = await TestApp.CreateDatabase();
        Environment.SetEnvironmentVariable("TeamAuthentication__Mode", "Keys");
        Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", "secret-one-012345678901234567890123456789");
        Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", "secret-two-012345678901234567890123456789");
        try
        {
            using var http = app.Start(gameFormsUrl: address);
            using var team1 = app.CreateAnonymousClient();
            team1.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", "secret-one-012345678901234567890123456789");

            var catalog = await team1.GetFromJsonAsync<JsonElement>("/api/catalog/forms");
            Assert.Equal(2, catalog.GetArrayLength());
            Assert.All(catalog.EnumerateArray(), f =>
                Assert.Equal("team-1", f.GetProperty("teamId").GetString()));
            Assert.Contains(seenQueries, q => q.Contains("teamId=team-1"));

            // Подмена параметра в запросе участника не меняет команду из проверенной сессии.
            var spoofed = await team1.GetFromJsonAsync<JsonElement>("/api/catalog/forms?teamId=team-2");
            Assert.Equal(2, spoofed.GetArrayLength());
            Assert.All(spoofed.EnumerateArray(), f =>
                Assert.Equal("team-1", f.GetProperty("teamId").GetString()));
            Assert.DoesNotContain(seenQueries, q => q.Contains("teamId=team-2"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("TeamAuthentication__Mode", null);
            Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", null);
            Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", null);
        }
    }
}
