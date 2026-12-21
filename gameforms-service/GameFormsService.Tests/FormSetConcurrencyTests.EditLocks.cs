using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace GameFormsService.Tests;

// Сценарий печати: после генерации комплектов правки игры и задач запрещены,
// чтобы напечатанные бланки не разошлись с условиями и эталонами.
public partial class FormSetConcurrencyTests
{
    [Fact]
    public async Task GeneratedSets_LockGameRulesTasksAndNewTasks()
    {
        var game = await Post("/api/games", new { name = "Игра для печати", description = "" });
        var gameId = game.GetProperty("id").GetInt32();
        await Post($"/api/games/{gameId}/publish");
        var draft = await Post("/api/tasks", new
        {
            gameId, title = "Черновик", condition = "Старое условие", correctAnswer = "42", points = 3
        });
        var taskId = draft.GetProperty("id").GetInt32();
        await Post("/api/formsets/generate", new { gameId, teamIds = new[] { "team-1", "team-2" } },
            HttpStatusCode.Created);

        var rules = await http.PutAsJsonAsync($"/api/games/{gameId}/rules", new { value = "Новые правила" });
        Assert.Equal(HttpStatusCode.Conflict, rules.StatusCode);
        var formRules = await http.PutAsJsonAsync($"/api/games/{gameId}/form-rules", new { value = "Новые правила формы" });
        Assert.Equal(HttpStatusCode.Conflict, formRules.StatusCode);
        var edit = await http.PutAsJsonAsync($"/api/tasks/{taskId}", new
        {
            title = "Новое название", condition = "Новое условие", points = 10
        });
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        var answer = await http.PutAsJsonAsync($"/api/tasks/{taskId}/answer", new { value = "43" });
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        var publish = await http.PostAsync($"/api/tasks/{taskId}/publish", content: null);
        Assert.Equal(HttpStatusCode.Conflict, publish.StatusCode);
        var create = await http.PostAsJsonAsync("/api/tasks", new
        {
            gameId, title = "Поздняя задача", condition = "Условие", correctAnswer = "1", points = 1
        });
        Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);

        var tasks = await Get($"/api/tasks?gameId={gameId}");
        var unchanged = tasks.EnumerateArray().Single(t => t.GetProperty("id").GetInt32() == taskId);
        Assert.Equal("Старое условие", unchanged.GetProperty("condition").GetString());
        Assert.Equal("42", unchanged.GetProperty("correctAnswer").GetString());
        Assert.Equal(3, unchanged.GetProperty("points").GetInt32());
    }

    [Fact]
    public async Task PrintableSet_IsCachedAndContainsOnlyFormContent()
    {
        var (firstTask, _, sets) = await Arrange(1);
        var setId = sets[0];
        var first = await http.GetAsync($"/api/formsets/{setId}/print");
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("MISS", first.Headers.GetValues("X-Print-Cache").Single());
        var payload = await first.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(setId, payload.GetProperty("setId").GetInt32());
        Assert.Equal("Игра", payload.GetProperty("gameName").GetString());
        var form = payload.GetProperty("forms").EnumerateArray().Single();
        Assert.Equal(firstTask, form.GetProperty("taskId").GetInt32());
        Assert.Equal("Условие T1", form.GetProperty("condition").GetString());
        Assert.Equal(7, form.GetProperty("points").GetInt32());
        var text = payload.GetRawText();
        Assert.DoesNotContain("correctAnswer", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"42\"", text);

        var second = await http.GetAsync($"/api/formsets/{setId}/print");
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("HIT", second.Headers.GetValues("X-Print-Cache").Single());
    }

    [Fact]
    public async Task PrintableSet_CacheIsInvalidatedByFormMutation()
    {
        var (_, secondTask, sets) = await Arrange(1);
        var setId = sets[0];
        var first = await http.GetAsync($"/api/formsets/{setId}/print");
        Assert.Equal("MISS", first.Headers.GetValues("X-Print-Cache").Single());

        await Post("/api/forms", new { formSetId = setId, taskId = secondTask }, HttpStatusCode.Created);
        var afterAdd = await http.GetAsync($"/api/formsets/{setId}/print");
        Assert.Equal("MISS", afterAdd.Headers.GetValues("X-Print-Cache").Single());
        var payload = await afterAdd.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, payload.GetProperty("forms").GetArrayLength());

        await Post($"/api/formsets/{setId}/prepare");
        var afterPrepare = await http.GetAsync($"/api/formsets/{setId}/print");
        Assert.Equal("MISS", afterPrepare.Headers.GetValues("X-Print-Cache").Single());
        Assert.Equal("Prepared", (await afterPrepare.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Health_LiveAndReady_AreSeparate()
    {
        var live = await http.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        var ready = await http.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var legacy = await http.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
    }
}
