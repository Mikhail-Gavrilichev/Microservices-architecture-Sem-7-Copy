using CheckingService.Data;
using CheckingService.Models;
using CheckingService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Controllers;

[ApiController]
[Route("api/submissions")]
public class SubmissionsController(AppDbContext db, CheckingWorkflow workflow) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(SubmitRequest request)
    {
        var submission = await workflow.Submit(request);
        return CreatedAtAction(nameof(Get), new { id = submission.Id }, CheckingWorkflow.SubmissionView(submission));
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? page, [FromQuery] int? pageSize)
    {
        var query = db.Submissions.AsNoTracking().OrderByDescending(s => s.Id);
        if (!page.HasValue && !pageSize.HasValue)
        {
            var list = await query.ToListAsync();
            return Ok(list.Select(CheckingWorkflow.SubmissionView));
        }

        var currentPage = Math.Max(1, page ?? 1);
        var currentPageSize = Math.Clamp(pageSize ?? 50, 1, 100);
        var totalCount = await db.Submissions.CountAsync();
        var items = await query.Skip((currentPage - 1) * currentPageSize).Take(currentPageSize).ToListAsync();
        return Ok(new
        {
            Items = items.Select(CheckingWorkflow.SubmissionView),
            Page = currentPage,
            PageSize = currentPageSize,
            TotalCount = totalCount
        });
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var submission = await db.Submissions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        return submission == null ? NotFound(new { error = "Решение не найдено." }) : Ok(CheckingWorkflow.SubmissionView(submission));
    }

    [HttpPost("{id:int}/photo")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(9_000_000)]
    public async Task<IActionResult> Photo(int id, [FromForm] UploadPhotoRequest request)
        => Ok(CheckingWorkflow.SubmissionView(await workflow.UploadPhoto(id, request)));

    // Предпросмотр конкретной версии фото: version — тот же photoPath, что уходит в validate-photo.
    [HttpGet("{id:int}/photo")]
    public async Task<IActionResult> PhotoPreview(int id, [FromQuery] string? version)
    {
        var photo = await workflow.PhotoForSubmission(id, version);
        return File(photo.Content, photo.ContentType);
    }

    [HttpPost("{id:int}/validate-photo")]
    public async Task<IActionResult> ValidatePhoto(int id, ValidatePhotoRequest request)
        => Ok(CheckingWorkflow.SubmissionView(await workflow.ValidatePhoto(id, request)));

    [HttpPost("{id:int}/resubmit")]
    public async Task<IActionResult> Resubmit(int id, ResubmitRequest request)
        => Ok(CheckingWorkflow.SubmissionView(await workflow.Resubmit(id, request)));
}

[ApiController]
[Route("api/catalog")]
public class CatalogController(CheckingWorkflow workflow) : ControllerBase
{
    [HttpGet("forms")]
    public async Task<IActionResult> Forms() => Ok(await workflow.IssuedForms());
}
