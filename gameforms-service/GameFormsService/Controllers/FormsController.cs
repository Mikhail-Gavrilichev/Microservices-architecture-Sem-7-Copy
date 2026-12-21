using GameFormsService.Data;
using GameFormsService.Models;
using GameFormsService.Security;
using GameFormsService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameFormsService.Controllers;

[ApiController]
[Route("api/forms")]
public class FormsController(AppDbContext db, WorkflowService workflow) : ControllerBase
{
    [RequireOrganizerKey]
    [HttpPost]
    public async Task<IActionResult> Create(CreateFormRequest request)
    {
        var form = await workflow.CreateForm(request);
        return CreatedAtAction(nameof(Get), new { id = form.Id }, new { form.Id, form.FormSetId, form.TaskId, form.Status, form.CreatedAt });
    }

    // Справочник выданных бланков, без данных участников и эталонных ответов.
    // Фильтры применяются в запросе к БД до материализации: вызывающая сторона
    // (верифицированная сессия команды в «Вердикте») не получает чужие формы.
    [HttpGet("issued")]
    public async Task<IActionResult> Issued([FromQuery] int? formId, [FromQuery] string? teamId,
        [FromQuery] int? gameId, [FromQuery] int? taskId)
    {
        var forms = db.Forms.Where(f => f.FormSet.Status == FormSetStatus.Issued);
        if (formId.HasValue) forms = forms.Where(f => f.Id == formId.Value);
        if (!string.IsNullOrWhiteSpace(teamId)) forms = forms.Where(f => f.FormSet.TeamId == teamId);
        if (gameId.HasValue) forms = forms.Where(f => f.FormSet.GameId == gameId.Value);
        if (taskId.HasValue) forms = forms.Where(f => f.TaskId == taskId.Value);
        return Ok(await forms.OrderBy(f => f.Id).Select(f => new {
            FormId = f.Id, f.TaskId, f.FormSet.GameId, GameName = f.FormSet.Game.Name,
            f.FormSet.TeamId, f.Task.Condition
        }).ToListAsync());
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? formSetId, [FromQuery] int[]? formSetIds)
    {
        var query = db.Forms.AsNoTracking().AsQueryable();
        if (formSetId.HasValue) query = query.Where(x => x.FormSetId == formSetId.Value);
        else if (formSetIds is { Length: > 0 }) query = query.Where(x => formSetIds.Contains(x.FormSetId));
        return Ok(await query.OrderByDescending(x => x.Id)
            .Select(x => new { x.Id, x.FormSetId, x.TaskId, TaskTitle = x.Task.Title, x.Status, x.CreatedAt }).ToListAsync());
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var form = await db.Forms.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Id, x.FormSetId, x.TaskId, TaskTitle = x.Task.Title, x.Status, x.CreatedAt }).FirstOrDefaultAsync();
        return form is null ? NotFound(new { error = "Форма не найдена." }) : Ok(form);
    }

    [RequireOrganizerKey]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        await workflow.DeleteForm(id);
        return NoContent();
    }

    [RequireOrganizerKey]
    [HttpPost("{id:int}/prepare")]
    public async Task<IActionResult> Prepare(int id)
    {
        var form = await workflow.PrepareForm(id);
        return Ok(new { form.Id, form.FormSetId, form.TaskId, form.Status, form.CreatedAt });
    }

    [RequireOrganizerKey]
    [HttpPost("{id:int}/print")]
    public async Task<IActionResult> Print(int id)
    {
        var form = await workflow.PrintForm(id);
        return Ok(new { form.Id, form.FormSetId, form.TaskId, form.Status, form.CreatedAt });
    }
}
