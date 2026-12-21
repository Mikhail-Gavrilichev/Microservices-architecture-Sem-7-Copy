using CheckingService.Models;
using CheckingService.Security;
using CheckingService.Services;
using Microsoft.AspNetCore.Mvc;

namespace CheckingService.Controllers;

[ApiController]
[Route("api/manual/submissions")]
[RequireOrganizerKey]
public class ManualSubmissionsController(CheckingWorkflow workflow) : ControllerBase
{
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(9_000_000)]
    public async Task<IActionResult> Create([FromForm] ManualSubmissionRequest request, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(HttpContext.RequestServices
            .GetRequiredService<IConfiguration>().GetValue<double>("GameFormsTimeoutSeconds", 5)));
        ManualSubmissionResult result;
        try { result = await workflow.CreateManual(request, budget.Token); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { throw new BusinessException(502, "Истёк бюджет приёма работы при обращении к сервису форм."); }
        return StatusCode(result.IsReplay ? 200 : 201, new
        {
            submission = CheckingWorkflow.SubmissionView(result.Submission),
            checkId = result.Check.Id
        });
    }
}
