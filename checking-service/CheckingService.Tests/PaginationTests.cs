using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using Xunit;

namespace CheckingService.Tests;

public class PaginationTests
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
    public async Task SubmissionPages(int page, int size, int expectedPage, int expectedSize, int count)
    {
        await using var app = await TestApp.CreateDatabase();
        using var http = app.Start();
        var empty = await http.GetFromJsonAsync<JsonElement>("/api/submissions?page=1&pageSize=2");
        Assert.Equal(0, empty.GetProperty("totalCount").GetInt32());
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        for (var i = 1; i <= 3; i++) await app.AddSubmission(formId: i);
        var response = await http.GetAsync($"/api/submissions?page={page}&pageSize={size}");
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
