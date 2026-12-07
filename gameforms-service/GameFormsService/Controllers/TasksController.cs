using System.Security.Cryptography;
using System.Text;
using GameFormsService.Data;
using GameFormsService.Models;
using Microsoft.Extensions.Configuration;
using GameFormsService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameFormsService.Controllers;

[ApiController]
[Route("api/tasks")]
public class TasksController(AppDbContext db, WorkflowService workflow, IConfiguration configuration) : ControllerBase
{
    private bool HasOrganizerAccess()
    {
        // An unset key is reserved for the loopback-only local demonstration. Tournament deployments
        // set OrganizerApiKey and require the same secret in the X-Organizer-Key request header.
        var expected = configuration["OrganizerApiKey"];
        if (string.IsNullOrEmpty(expected)) return true;
        if (!Request.Headers.TryGetValue("X-Organizer-Key", out var supplied)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(supplied.ToString()), Encoding.UTF8.GetBytes(expected));
    }

    private IActionResult OrganizerUnauthorized() =>
        Unauthorized(new { error = "Требуется ключ организатора." });

    [HttpPost]
    public async Task<IActionResult> Create(CreateTaskRequest request)
    {
        if (!HasOrganizerAccess()) return OrganizerUnauthorized();
        var task = await workflow.CreateTask(request);
        return CreatedAtAction(nameof(Get), new { id = task.Id }, task);
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? gameId)
    {
        if (!HasOrganizerAccess()) return OrganizerUnauthorized();
        var query = db.Tasks.AsNoTracking().AsQueryable();
        if (gameId.HasValue) query = query.Where(x => x.GameId == gameId.Value);
        return Ok(await query.OrderByDescending(x => x.Id).ToListAsync());
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (!HasOrganizerAccess()) return OrganizerUnauthorized();
        var task = await db.Tasks.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return task is null ? NotFound(new { error = "Задача не найдена." }) : Ok(task);
    }

    [HttpPut("{id:int}")]
    public async Task<IActionResult> Edit(int id, EditTaskRequest request)
    {
        if (!HasOrganizerAccess()) return OrganizerUnauthorized();
        return Ok(await workflow.EditTask(id, request));
    }

    [HttpPut("{id:int}/answer")]
    public async Task<IActionResult> Answer(int id, TextRequest request)
    {
        if (!HasOrganizerAccess()) return OrganizerUnauthorized();
        return Ok(await workflow.ChangeAnswer(id, request.Value));
    }

    [HttpPost("{id:int}/publish")]
    public async Task<IActionResult> Publish(int id)
    {
        if (!HasOrganizerAccess()) return OrganizerUnauthorized();
        return Ok(await workflow.PublishTask(id));
    }

    [HttpPost("{id:int}/unpublish")]
    public async Task<IActionResult> Unpublish(int id)
    {
        if (!HasOrganizerAccess()) return OrganizerUnauthorized();
        return Ok(await workflow.UnpublishTask(id));
    }
}
