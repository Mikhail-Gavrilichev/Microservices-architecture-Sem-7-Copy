using GameFormsService.Data;
using GameFormsService.Models;
using GameFormsService.Security;
using GameFormsService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameFormsService.Controllers;

[ApiController]
[Route("api/formsets")]
public class FormSetsController(AppDbContext db, WorkflowService workflow, PrintService printService) : ControllerBase
{
    [RequireOrganizerKey]
    [HttpPost("generate")]
    public async Task<IActionResult> Generate(GenerateFormSetsRequest request)
        => StatusCode(201, await workflow.GenerateSets(request));

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? gameId, [FromQuery] int? page, [FromQuery] int? pageSize)
    {
        var query = db.FormSets.AsNoTracking().AsQueryable();
        if (gameId.HasValue) query = query.Where(x => x.GameId == gameId.Value);
        var ordered = query.OrderByDescending(x => x.Id);
        if (!page.HasValue && !pageSize.HasValue)
            return Ok(await ordered.ToListAsync()); // Сохраняем прежний ответ для клиентов без пагинации.

        var currentPage = Math.Max(1, page ?? 1);
        var currentPageSize = Math.Clamp(pageSize ?? 20, 1, 100);
        var totalCount = await query.CountAsync();
        var offset = ((long)currentPage - 1) * currentPageSize;
        // Pages past the end return an empty list with the requested page metadata.
        var items = offset >= totalCount || offset > int.MaxValue
            ? await ordered.Where(_ => false).ToListAsync()
            : await ordered.Skip((int)offset).Take(currentPageSize).ToListAsync();
        return Ok(new { Items = items, Page = currentPage, PageSize = currentPageSize, TotalCount = totalCount });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var set = await db.FormSets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (set is null) return NotFound(new { error = "Набор форм не найден." });
        var forms = await db.Forms.AsNoTracking().Where(x => x.FormSetId == id)
            .Select(x => new { x.Id, x.FormSetId, x.TaskId, TaskTitle = x.Task.Title, x.Status, x.CreatedAt })
            .OrderBy(x => x.Id).ToListAsync();
        return Ok(new { set.Id, set.GameId, set.TeamId, set.Status, set.CreatedAt, Forms = forms });
    }

    [RequireOrganizerKey]
    [HttpPost("{id:int}/prepare")]
    public async Task<IActionResult> Prepare(int id) => Ok(await workflow.PrepareSet(id));

    // Идемпотентный документ для печати: только условия, баллы и правила, без эталонных ответов.
    // Повторные нажатия и массовая печать берут готовый документ из LRU-кэша.
    [RequireOrganizerKey]
    [HttpGet("{id:int}/print")]
    public async Task<IActionResult> Printable(int id)
    {
        var (document, cacheHit) = await printService.GetSet(id);
        Response.Headers["X-Print-Cache"] = cacheHit ? "HIT" : "MISS";
        return Ok(document);
    }

    [RequireOrganizerKey]
    [HttpPost("{id:int}/print")]
    public async Task<IActionResult> Print(int id) => Ok(await workflow.PrintSet(id));

    [RequireOrganizerKey]
    [HttpPost("{id:int}/issue")]
    public async Task<IActionResult> Issue(int id) => Ok(await workflow.IssueSet(id));
}
