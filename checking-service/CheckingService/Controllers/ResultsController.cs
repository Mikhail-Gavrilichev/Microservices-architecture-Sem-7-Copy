using CheckingService.Data;
using CheckingService.Models;
using CheckingService.Security;
using CheckingService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Controllers;

[ApiController]
[Route("api/results")]
[RequireOrganizerKey]
public class ResultsController(AppDbContext db, CheckingWorkflow workflow) : ControllerBase
{
    private static object View(CheckResult x) => new
    {
        x.Id, x.CheckRequestId, x.CheckRequest.SubmissionId, x.IsCorrect,
        x.PointsAwarded, x.Comment, x.IsSuperseded, x.CreatedAt
    };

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
        => Ok(new { request.TaskId, request.Points, Repaired = await workflow.RepairLegacyPoints(request.TaskId, request.Points) });
}
