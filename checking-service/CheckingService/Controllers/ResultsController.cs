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
    // Без параметров — прежний полный массив (совместимость); с page/pageSize или submissionId —
    // серверная страница и поиск по решению, чтобы старая история оставалась доступной без выгрузки всего списка.
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? page, [FromQuery] int? pageSize,
        [FromQuery] int? submissionId)
    {
        var query = db.CheckResults.AsNoTracking().Include(x => x.CheckRequest).AsQueryable();
        if (submissionId.HasValue)
            query = query.Where(x => x.CheckRequest.SubmissionId == submissionId.Value);
        var ordered = query.OrderByDescending(x => x.Id);
        if (!page.HasValue && !pageSize.HasValue && !submissionId.HasValue)
        {
            var results = await ordered.ToListAsync();
            return Ok(results.Select(View));
        }

        var currentPage = Math.Max(1, page ?? 1);
        var currentPageSize = Math.Clamp(pageSize ?? 100, 1, 100);
        var totalCount = await query.CountAsync();
        var offset = ((long)currentPage - 1) * currentPageSize;
        // Pages past the end return an empty list with the requested page metadata.
        var items = offset >= totalCount || offset > int.MaxValue
            ? await ordered.Where(_ => false).ToListAsync()
            : await ordered.Skip((int)offset).Take(currentPageSize).ToListAsync();
        return Ok(new
        {
            Items = items.Select(View),
            Page = currentPage,
            PageSize = currentPageSize,
            TotalCount = totalCount
        });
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
