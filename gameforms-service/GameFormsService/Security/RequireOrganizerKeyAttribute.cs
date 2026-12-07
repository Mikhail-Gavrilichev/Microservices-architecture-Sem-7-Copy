using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;

namespace GameFormsService.Security;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireOrganizerKeyAttribute : Attribute, IAsyncAuthorizationFilter
{
    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var expected = context.HttpContext.RequestServices
            .GetRequiredService<IConfiguration>()["OrganizerApiKey"];
        if (string.IsNullOrWhiteSpace(expected))
        {
            context.Result = new ObjectResult(new { error = "Доступ закрыт: OrganizerApiKey не настроен." })
            {
                StatusCode = StatusCodes.Status503ServiceUnavailable
            };
            return Task.CompletedTask;
        }

        var request = context.HttpContext.Request;
        var authorized = request.Headers.TryGetValue("X-Organizer-Key", out var supplied);
        if (authorized)
        {
            var suppliedBytes = Encoding.UTF8.GetBytes(supplied.ToString());
            var expectedBytes = Encoding.UTF8.GetBytes(expected);
            authorized = suppliedBytes.Length == expectedBytes.Length
                && CryptographicOperations.FixedTimeEquals(suppliedBytes, expectedBytes);
        }

        if (!authorized)
        {
            context.Result = new UnauthorizedObjectResult(new { error = "Требуется корректный ключ организатора." });
        }
        return Task.CompletedTask;
    }
}
