namespace CheckingService.Services;

public record IssuedForm(int FormId, int GameId, string GameName, string TeamId, int TaskId, string Condition);
public record TaskReference(string CorrectAnswer, string Condition, int Points);

/// <summary>HTTP-взаимодействие с сервисом подготовки форм.</summary>
public interface IGameFormsClient
{
    Task<IssuedForm[]> IssuedForms(int? formId = null);
    Task<TaskReference> GetTask(int taskId);
}

public class GameFormsClient(HttpClient http) : IGameFormsClient
{
    private async Task<T> Read<T>(string path) where T : class
    {
        try
        {
            return await http.GetFromJsonAsync<T>(path) ?? throw new BusinessException(502, "Пустой ответ сервиса форм.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
        { throw new BusinessException(502, "Не удалось получить данные из сервиса форм."); }
    }

    public Task<IssuedForm[]> IssuedForms(int? formId = null) =>
        Read<IssuedForm[]>(formId.HasValue ? $"/api/forms/issued?formId={formId}" : "/api/forms/issued");

    public Task<TaskReference> GetTask(int taskId) => Read<TaskReference>($"/api/tasks/{taskId}");
}
