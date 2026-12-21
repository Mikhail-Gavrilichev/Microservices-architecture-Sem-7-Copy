using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace GameFormsService.Tests;

public partial class FormSetConcurrencyTests
{
    [Theory]
    [InlineData(1, 2, 1, 2, 2)]
    [InlineData(2, 2, 2, 2, 1)]
    [InlineData(3, 2, 3, 2, 0)]
    [InlineData(int.MaxValue, 1, int.MaxValue, 1, 0)]
    [InlineData(int.MaxValue, 100, int.MaxValue, 100, 0)]
    [InlineData(1, int.MaxValue, 1, 100, 3)]
    [InlineData(0, 0, 1, 1, 1)]
    [InlineData(-1, -1, 1, 1, 1)]
    public async Task CatalogPages(int page, int size, int expectedPage, int expectedSize, int count)
    {
        foreach (var path in new[] { "/api/games", "/api/formsets" })
        {
            var empty = await Get(path + "?page=1&pageSize=2");
            Assert.Equal(0, empty.GetProperty("totalCount").GetInt32());
            Assert.Empty(empty.GetProperty("items").EnumerateArray());
        }
        var game = await Post("/api/games", new { name = "one", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        await Post("/api/games", new { name = "two", description = "" });
        await Post("/api/games", new { name = "three", description = "" });
        await Post($"/api/games/{gameId}/publish");
        await PublishedTask(gameId, "T1");
        await Post("/api/formsets/generate", new { gameId, teamIds = new[] { "a", "b", "c" } });
        foreach (var path in new[] { "/api/games", $"/api/formsets?gameId={gameId}" })
        {
        var response = await http.GetAsync($"{path}{(path.Contains('?') ? "&" : "?")}page={page}&pageSize={size}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, result.GetProperty("totalCount").GetInt32());
        Assert.Equal(expectedPage, result.GetProperty("page").GetInt32());
        Assert.Equal(expectedSize, result.GetProperty("pageSize").GetInt32());
        Assert.Equal(count, result.GetProperty("items").GetArrayLength());
        if (count > 0) Assert.Equal(3 - (expectedPage - 1) * expectedSize,
            result.GetProperty("items")[0].GetProperty("id").GetInt32());
    }
    }
}
