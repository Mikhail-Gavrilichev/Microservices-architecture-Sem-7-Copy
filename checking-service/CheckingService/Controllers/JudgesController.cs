using CheckingService.Data;
using CheckingService.Models;
using CheckingService.Security;
using CheckingService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Controllers;

[ApiController]
[Route("api/judges")]
public class JudgesController(AppDbContext db, CheckingWorkflow workflow) : ControllerBase
{
    [RequireOrganizerKey]
    [HttpPost]
    public async Task<IActionResult> Create(CreateJudgeRequest request)
        => StatusCode(201, await workflow.CreateJudge(request));

    // Судья видит только себя, организатор — всех членов жюри.
    [RequireJudgeOrOrganizerKey]
    [HttpGet]
    public async Task<IActionResult> List()
    {
        IQueryable<Judge> query = db.Judges.AsNoTracking();
        if (JudgeAuth.AuthenticatedJudgeId(HttpContext) is { } judgeId)
            query = query.Where(x => x.Id == judgeId);
        return Ok(await query.OrderBy(x => x.Id).ToListAsync());
    }

    // Личность судьи определяется сервером из его ключа, а не именем из браузера.
    [RequireJudgeKey]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        if (JudgeAuth.AuthenticatedJudgeId(HttpContext) is not { } judgeId)
            return Conflict(new { error = "Судья не определён: в демонстрационном режиме вход судьи выполняется через список жюри." });
        var judge = await db.Judges.AsNoTracking().FirstOrDefaultAsync(x => x.Id == judgeId);
        return judge == null ? NotFound(new { error = "Член жюри не найден." }) : Ok(judge);
    }

    [RequireOrganizerKey]
    [HttpPut("{id:int}/availability")]
    public async Task<IActionResult> Availability(int id, SetJudgeAvailabilityRequest request)
        => Ok(await workflow.SetJudgeAvailability(id, request.IsAvailable));

    [RequireJudgeKey]
    [HttpGet("{id:int}/checks")]
    public async Task<IActionResult> Checks(int id)
    {
        if (JudgeAuth.AuthenticatedJudgeId(HttpContext) is { } judgeId && judgeId != id)
            return StatusCode(403, new { error = "Можно получить только свои работы." });
        if (!await db.Judges.AnyAsync(x => x.Id == id)) return NotFound(new { error = "Член жюри не найден." });
        var checks = await db.CheckRequests.AsNoTracking().Include(x => x.Submission)
            .Where(x => x.JudgeId == id).OrderByDescending(x => x.Id).ToListAsync();
        return Ok(checks.Select(CheckingWorkflow.JudgeView));
    }
}
