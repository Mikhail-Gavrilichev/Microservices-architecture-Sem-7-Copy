using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace CheckingService.Security;

/// <summary>
/// Собственная аутентификация судьи по образцу командных ключей (<see cref="RequireTeamAttribute"/>):
/// серверная конфигурация JudgeAuthentication:Keys отображает секрет ключа на идентификатор судьи.
/// Идентификатор из браузера не доверяется: в режиме Keys он берётся только из аутентифицированного контекста.
/// Режим Demo — только локальная демонстрация (как TeamAuthentication:Demo): ради совместимости
/// принимается ключ организатора и JudgeId из запроса, о чём Program предупреждает при старте.
/// </summary>
public static class JudgeAuth
{
    public const string JudgeContextKey = "AuthenticatedJudgeId";

    public static bool IsKeysMode(IConfiguration config) =>
        string.Equals(config["JudgeAuthentication:Mode"] ?? "Demo", "Keys", StringComparison.OrdinalIgnoreCase);

    public static bool Matches(string supplied, string expected) =>
        !string.IsNullOrWhiteSpace(expected) && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(supplied ?? "")),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));

    /// <summary>Ключ судьи: заголовок X-Judge-Key, иначе Bearer-токен. Возвращает judgeId из конфигурации.</summary>
    public static bool TryGetJudgeId(HttpContext http, out int judgeId)
    {
        judgeId = 0;
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        var supplied = http.Request.Headers["X-Judge-Key"].ToString();
        if (string.IsNullOrWhiteSpace(supplied))
        {
            var auth = http.Request.Headers.Authorization.ToString();
            supplied = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..] : "";
        }
        if (string.IsNullOrWhiteSpace(supplied)) return false;
        var matches = config.GetSection("JudgeAuthentication:Keys").GetChildren()
            .Where(entry => Matches(supplied, entry.Value ?? "")
                && int.TryParse(entry.Key, out var id) && id >= 1)
            .Select(entry => int.Parse(entry.Key)).Distinct().ToArray();
        if (matches.Length != 1) return false;
        judgeId = matches[0];
        return true;
    }

    public static bool IsValidOrganizerKey(HttpContext http)
    {
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        var expected = config["OrganizerApiKey"] ?? "";
        return !string.IsNullOrWhiteSpace(expected)
            && Matches(http.Request.Headers["X-Organizer-Key"].ToString(), expected);
    }

    /// <summary>Demo-совместимость: в режиме Demo ключ организатора, введённый в поле ключа судьи, принимается как раньше.</summary>
    public static bool IsDemoOrganizerFallback(HttpContext http)
    {
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        if (IsKeysMode(config)) return false;
        var supplied = http.Request.Headers["X-Judge-Key"].ToString();
        return !string.IsNullOrWhiteSpace(supplied)
            && Matches(supplied, config["OrganizerApiKey"] ?? "");
    }

    public static int? AuthenticatedJudgeId(HttpContext http) =>
        http.Items.TryGetValue(JudgeContextKey, out var value) && value is int id ? id : null;
}

/// <summary>Операции судьи (принять/отказаться/завершить, свои работы, /judges/me). В Keys — только ключ судьи.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireJudgeKeyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        if (JudgeAuth.TryGetJudgeId(http, out var judgeId))
        {
            http.Items[JudgeAuth.JudgeContextKey] = judgeId;
            return Task.CompletedTask;
        }
        if (!JudgeAuth.IsKeysMode(config)
            && (JudgeAuth.IsValidOrganizerKey(http) || JudgeAuth.IsDemoOrganizerFallback(http)))
            return Task.CompletedTask; // Demo: без серверного контекста судьи, JudgeId из запроса (только локально).
        context.Result = string.IsNullOrWhiteSpace(config["OrganizerApiKey"]) && !JudgeAuth.IsKeysMode(config)
            ? new ObjectResult(new { error = "Доступ закрыт: ключи судьи и организатора не настроены." })
                { StatusCode = StatusCodes.Status503ServiceUnavailable }
            : new UnauthorizedObjectResult(new { error = "Требуется корректный ключ судьи." });
        return Task.CompletedTask;
    }
}

/// <summary>Чтение, доступное судье только в отношении его работ и организатору для надзора (очередь и так закрыта организатором).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireJudgeOrOrganizerKeyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        if (JudgeAuth.TryGetJudgeId(http, out var judgeId))
        {
            http.Items[JudgeAuth.JudgeContextKey] = judgeId;
            return Task.CompletedTask;
        }
        if (JudgeAuth.IsValidOrganizerKey(http)
            || (!JudgeAuth.IsKeysMode(config) && JudgeAuth.IsDemoOrganizerFallback(http)))
            return Task.CompletedTask;
        context.Result = string.IsNullOrWhiteSpace(config["OrganizerApiKey"]) && !JudgeAuth.IsKeysMode(config)
            ? new ObjectResult(new { error = "Доступ закрыт: ключи судьи и организатора не настроены." })
                { StatusCode = StatusCodes.Status503ServiceUnavailable }
            : new UnauthorizedObjectResult(new { error = "Требуется ключ судьи или организатора." });
        return Task.CompletedTask;
    }
}
