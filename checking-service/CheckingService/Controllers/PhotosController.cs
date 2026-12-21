using CheckingService.Security;
using CheckingService.Services;
using Microsoft.AspNetCore.Mvc;

namespace CheckingService.Controllers;

// Ручной запуск той же сверки, которую периодически выполняет QueueRecoveryService.
[ApiController]
[Route("api/photos")]
[RequireOrganizerKey]
public class PhotosController(CheckingWorkflow workflow) : ControllerBase
{
    [HttpPost("cleanup")]
    public async Task<IActionResult> Cleanup(CancellationToken cancellationToken)
    {
        var graceMinutes = HttpContext.RequestServices
            .GetRequiredService<IConfiguration>().GetValue("PhotoCleanupGraceMinutes", 10.0);
        if (!double.IsFinite(graceMinutes) || graceMinutes < 0) graceMinutes = 10;
        var deleted = await workflow.CleanupOrphanPhotos(TimeSpan.FromMinutes(graceMinutes), cancellationToken);
        return Ok(new { Deleted = deleted, GraceMinutes = graceMinutes });
    }
}
