using GameFormsService.Data;
using GameFormsService.Models;
using GameFormsService.Security;
using GameFormsService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace GameFormsService.Controllers;

[ApiController]
[Route("api/games")]
public class GamesController(AppDbContext db, WorkflowService workflow) : ControllerBase
{
    [RequireOrganizerKey]
    [HttpPost]
    public async Task<IActionResult> Create(CreateGameRequest request)
    {
        var game = await workflow.CreateGame(request);
        return CreatedAtAction(nameof(Get), new { id = game.Id }, game);
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? page, [FromQuery] int? pageSize)
    {
        var summaries = db.Games.AsNoTracking().OrderByDescending(x => x.Id)
            .Select(game => new
            {
                game.Id, game.Name, game.Description, game.Rules, game.FormRules, game.Status, game.CreatedAt,
                TaskCount = db.Tasks.Count(task => task.GameId == game.Id),
                PublishedTaskCount = db.Tasks.Count(task => task.GameId == game.Id
                    && task.Status == GameFormsService.Models.TaskStatus.Published)
            });

        // Keep the legacy unpaged array for existing clients. The dashboard requests a page and
        // receives aggregate counts so it need not download every game or every task on refresh.
        if (!page.HasValue && !pageSize.HasValue)
            return Ok(await summaries.ToListAsync());

        var currentPage = Math.Max(1, page ?? 1);
        var currentPageSize = Math.Clamp(pageSize ?? 20, 1, 100);
        var totalCount = await db.Games.CountAsync();
        var publishedGameCount = await db.Games.CountAsync(x => x.Status == GameStatus.Published);
        var taskCount = await db.Tasks.CountAsync();
        var publishedTaskCount = await db.Tasks.CountAsync(task =>
            task.Status == GameFormsService.Models.TaskStatus.Published);
        var offset = ((long)currentPage - 1) * currentPageSize;
        // Pages past the end return an empty list with the requested page metadata.
        var items = offset >= totalCount || offset > int.MaxValue
            ? await summaries.Where(_ => false).ToListAsync()
            : await summaries.Skip((int)offset).Take(currentPageSize).ToListAsync();
        return Ok(new
        {
            Items = items,
            Page = currentPage,
            PageSize = currentPageSize,
            TotalCount = totalCount,
            PublishedGameCount = publishedGameCount,
            TaskCount = taskCount,
            PublishedTaskCount = publishedTaskCount
        });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var game = await db.Games.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        return game is null ? NotFound(new { error = "Игра не найдена." }) : Ok(game);
    }

    [RequireOrganizerKey]
    [HttpPut("{id:int}/rules")]
    public async Task<IActionResult> Rules(int id, TextRequest request) =>
        Ok(await workflow.UpdateGameText(id, request.Value, false, HttpContext.RequestAborted));

    [RequireOrganizerKey]
    [HttpPut("{id:int}/form-rules")]
    public async Task<IActionResult> FormRules(int id, TextRequest request) =>
        Ok(await workflow.UpdateGameText(id, request.Value, true, HttpContext.RequestAborted));

    [RequireOrganizerKey]
    [HttpPost("{id:int}/publish")]
    public async Task<IActionResult> Publish(int id) =>
        Ok(await workflow.PublishGame(id, HttpContext.RequestAborted));
}
