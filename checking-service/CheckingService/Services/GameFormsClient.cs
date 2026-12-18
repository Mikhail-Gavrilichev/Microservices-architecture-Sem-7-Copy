namespace CheckingService.Services;

public record IssuedForm(int FormId, int GameId, string GameName, string TeamId, int TaskId, string Condition);
public record TaskReference(string CorrectAnswer, string Condition, int Points);

/// <summary>HTTP-взаимодействие с сервисом подготовки форм.</summary>
public interface IGameFormsClient
{
    Task<IssuedForm[]> IssuedForms(int? formId = null, CancellationToken cancellationToken = default);
    Task<TaskReference> GetTask(int taskId, CancellationToken cancellationToken = default);
}

public class GameFormsClient(HttpClient http) : IGameFormsClient
{
    private async Task<T> Read<T>(string path, CancellationToken cancellationToken) where T : class
    {
        try
        {
            return await http.GetFromJsonAsync<T>(path, cancellationToken) ?? throw new BusinessException(502, "Пустой ответ сервиса форм.");
        }
        catch (Exception ex) when ((ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) && !cancellationToken.IsCancellationRequested)
        { throw new BusinessException(502, "Не удалось получить данные из сервиса форм."); }
    }

    public Task<IssuedForm[]> IssuedForms(int? formId = null, CancellationToken cancellationToken = default) =>
        Read<IssuedForm[]>(formId.HasValue ? $"/api/forms/issued?formId={formId}" : "/api/forms/issued", cancellationToken);

    public Task<TaskReference> GetTask(int taskId, CancellationToken cancellationToken = default) => Read<TaskReference>($"/api/tasks/{taskId}", cancellationToken);
}
