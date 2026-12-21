using CheckingService.Data;
using CheckingService.Security;
using CheckingService.Models;
using CheckingService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Controllers;

[ApiController]
[Route("api/submissions")]
[RequireTeam]
public class SubmissionsController(AppDbContext db, CheckingWorkflow workflow) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create(SubmitRequest request, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(HttpContext.RequestServices
            .GetRequiredService<IConfiguration>().GetValue<double>("GameFormsTimeoutSeconds", 5)));
        Submission submission;
        try { submission = await workflow.Submit(request, budget.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new BusinessException(502, "Истёк бюджет приёма работы при обращении к сервису форм."); }
        return CreatedAtAction(nameof(Get), new { id = submission.Id }, CheckingWorkflow.SubmissionView(submission));
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int? page, [FromQuery] int? pageSize)
    {
        var team = HttpContext.Items[RequireTeamAttribute.TeamContextKey] as string;
        var visible = db.Submissions.AsNoTracking().AsQueryable();
        if (team != null) visible = visible.Where(s => s.TeamId == team);
        var query = visible.OrderByDescending(s => s.Id);
        if (!page.HasValue && !pageSize.HasValue)
        {
            var list = await query.ToListAsync();
            return Ok(list.Select(CheckingWorkflow.SubmissionView));
        }

        var currentPage = Math.Max(1, page ?? 1);
        var currentPageSize = Math.Clamp(pageSize ?? 50, 1, 100);
        var totalCount = await visible.CountAsync();
        var offset = ((long)currentPage - 1) * currentPageSize;
        // Pages past the end return an empty list with the requested page metadata.
        var items = offset >= totalCount || offset > int.MaxValue
            ? await query.Where(_ => false).ToListAsync()
            : await query.Skip((int)offset).Take(currentPageSize).ToListAsync();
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

    // Последние 3 версии фото доступны только своей команде: список и архивный предпросмотр.
    [HttpGet("{id:int}/photos")]
    public async Task<IActionResult> Photos(int id)
    {
        var submission = await db.Submissions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id);
        if (submission == null) return NotFound(new { error = "Решение не найдено." });
        var versions = await db.SubmissionPhotoVersions.AsNoTracking().Where(v => v.SubmissionId == id)
            .OrderByDescending(v => v.Id).Take(3).ToListAsync();
        return Ok(versions.Select(v => new
        {
            Version = v.FileName,
            v.CreatedAt,
            IsCurrent = v.FileName == submission.PhotoPath
        }));
    }

    [HttpGet("{id:int}/photos/{version}")]
    public async Task<IActionResult> PhotoVersion(int id, string version)
    {
        var photo = await workflow.PhotoForHistory(id, version);
        return File(photo.Content, photo.ContentType);
    }
}

[ApiController]
[Route("api/catalog")]
[RequireTeam]
public class CatalogController(CheckingWorkflow workflow) : ControllerBase
{
    [HttpGet("forms")]
    public async Task<IActionResult> Forms(CancellationToken cancellationToken)
    {
        // Команда берётся только из проверенной сессии (RequireTeam); произвольный TeamId из запроса игнорируется.
        var team = HttpContext.Items[RequireTeamAttribute.TeamContextKey] as string;
        var forms = await workflow.IssuedForms(null, team, null, null, cancellationToken);
        return Ok(forms);
    }
}
