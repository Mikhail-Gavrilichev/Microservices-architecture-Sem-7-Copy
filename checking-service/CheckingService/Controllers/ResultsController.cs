using System.Security.Cryptography;
using System.Text;
using CheckingService.Data;
using CheckingService.Models;
using CheckingService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Controllers;

[ApiController]
[Route("api/results")]
public class ResultsController(AppDbContext db, CheckingWorkflow workflow, IConfiguration configuration) : ControllerBase
{
    private static object View(CheckResult x) => new
    {
        x.Id, x.CheckRequestId, x.CheckRequest.SubmissionId, x.IsCorrect,
        x.PointsAwarded, x.Comment, x.CreatedAt
    };

    private bool HasOrganizerAccess()
    {
        // An unset key is reserved for the loopback-only local demonstration. Tournament deployments
        // set OrganizerApiKey and require the X-Organizer-Key header for historical point repair.
        var expected = configuration["OrganizerApiKey"];
        if (string.IsNullOrEmpty(expected)) return true;
        if (!Request.Headers.TryGetValue("X-Organizer-Key", out var supplied)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(supplied.ToString()), Encoding.UTF8.GetBytes(expected));
    }

    // Чтение возвращает сохранённые результаты как есть: без пересчёта, записи в БД и обращений к «Листку».
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var results = await db.CheckResults.AsNoTracking().Include(x => x.CheckRequest)
            .OrderByDescending(x => x.Id).ToListAsync();
        return Ok(results.Select(View));
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var result = await db.CheckResults.AsNoTracking().Include(x => x.CheckRequest)
            .FirstOrDefaultAsync(x => x.Id == id);
        return result == null ? NotFound(new { error = "Результат не найден." }) : Ok(View(result));
    }

    // Явное восстановление баллов старых результатов (до сохранения стоимости задачи). Повторный вызов безопасен.
    [HttpPost("legacy-points")]
    public async Task<IActionResult> RepairLegacyPoints(RepairLegacyPointsRequest request)
    {
        if (!HasOrganizerAccess()) return Unauthorized(new { error = "Требуется ключ организатора." });
        return Ok(new { request.TaskId, request.Points, Repaired = await workflow.RepairLegacyPoints(request.TaskId, request.Points) });
    }
}
