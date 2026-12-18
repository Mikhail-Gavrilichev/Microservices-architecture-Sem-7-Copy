using System.Security.Cryptography;
using System.Text;
using CheckingService.Data;
using CheckingService.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Security;

// Minimal server-issued team credentials, not a user/account system.
// Demo preserves the existing local-only API. Tournament mode must use Keys.
public sealed class RequireTeamAttribute : Attribute, IAsyncActionFilter
{
    public const string TeamContextKey = "AuthenticatedTeam";

    private static bool Matches(string supplied, string expected) =>
        !string.IsNullOrWhiteSpace(expected) && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(supplied)),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        var mode = config["TeamAuthentication:Mode"] ?? "Demo";
        if (mode == "Demo") { await next(); return; }
        if (mode != "Keys")
        {
            context.Result = new StatusCodeResult(503);
            return;
        }
        if (Matches(http.Request.Headers["X-Organizer-Key"].ToString(), config["OrganizerApiKey"] ?? ""))
        { await next(); return; }
        var auth = http.Request.Headers.Authorization.ToString();
        var token = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..] : "";
        var teams = config.GetSection("TeamAuthentication:Keys").GetChildren()
            .Where(entry => Matches(token, entry.Value ?? "")).Select(entry => entry.Key).ToArray();
        if (teams.Length != 1)
        {
            context.Result = new UnauthorizedObjectResult(new { error = "Требуется ключ команды." });
            return;
        }
        var team = teams[0];
        http.Items[TeamContextKey] = team;
        if (context.ActionArguments.Values.OfType<SubmitRequest>().FirstOrDefault() is { } input
            && input.TeamId.Trim() != team)
        {
            context.Result = new StatusCodeResult(403);
            return;
        }
        if (context.ActionArguments.TryGetValue("id", out var value) && value is int id)
        {
            var db = http.RequestServices.GetRequiredService<AppDbContext>();
            if (!await db.Submissions.AnyAsync(s => s.Id == id && s.TeamId == team, http.RequestAborted))
            {
                // Same response for absent and foreign IDs: no existence disclosure.
                context.Result = new NotFoundObjectResult(new { error = "Решение не найдено." });
                return;
            }
        }
        await next();
    }
}
