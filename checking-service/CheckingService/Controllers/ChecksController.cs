using CheckingService.Data;
using CheckingService.Models;
using CheckingService.Security;
using CheckingService.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Controllers;

[ApiController]
[Route("api/checks")]
public class ChecksController(AppDbContext db, CheckingWorkflow workflow) : ControllerBase
{
    private async Task<IActionResult> ViewCheck(int id)
    {
        var check = await db.CheckRequests.AsNoTracking().Include(x => x.Submission).FirstOrDefaultAsync(x => x.Id == id);
        return check == null ? NotFound(new { error = "Запрос на проверку не найден." }) : Ok(CheckingWorkflow.JudgeView(check));
    }

    [RequireOrganizerKey]
    [HttpPost]
    public async Task<IActionResult> Create(CreateCheckRequest request)
    {
        var check = await workflow.CreateCheck(request.SubmissionId);
        return await ViewCheck(check.Id);
    }

    [RequireOrganizerKey]
    [HttpGet("queue")]
    public async Task<IActionResult> Queue([FromQuery] int? taskId)
    {
        var query = db.CheckRequests.AsNoTracking().Include(x => x.Submission)
            .Where(x => x.Status == CheckStatus.Queued || (x.Status == CheckStatus.Escalated && x.JudgeId == null));
        if (taskId.HasValue) query = query.Where(x => x.Submission.TaskId == taskId.Value);
        var checks = await query.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync();
        return Ok(checks.Select(CheckingWorkflow.JudgeView));
    }

    // В режиме Keys судья из аутентифицированного контекста видит только работу, назначенную ему.
    private async Task<bool> JudgeMayRead(int checkId)
    {
        if (JudgeAuth.AuthenticatedJudgeId(HttpContext) is not { } judgeId) return true;
        return await db.CheckRequests.AsNoTracking()
            .AnyAsync(x => x.Id == checkId && x.JudgeId == judgeId);
    }

    private IActionResult JudgeMismatch(int suppliedJudgeId) =>
        StatusCode(403, new { error = "Идентификатор судьи не соответствует аутентифицированному контексту." });

    // Действующий судья: из ключа в Keys/при наличии ключа; в Demo без ключа — прежний JudgeId из запроса.
    private int EffectiveJudgeId(int suppliedJudgeId, out bool mismatch)
    {
        var authenticated = JudgeAuth.AuthenticatedJudgeId(HttpContext);
        mismatch = authenticated.HasValue && authenticated.Value != suppliedJudgeId;
        return authenticated ?? suppliedJudgeId;
    }

    [RequireJudgeOrOrganizerKey]
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        if (!await JudgeMayRead(id))
            return StatusCode(403, new { error = "Работа назначена другому члену жюри." });
        return await ViewCheck(id);
    }

    [RequireJudgeOrOrganizerKey]
    [HttpGet("{id:int}/photo")]
    public async Task<IActionResult> Photo(int id)
    {
        if (!await JudgeMayRead(id))
            return StatusCode(403, new { error = "Работа назначена другому члену жюри." });
        var photo = await workflow.PhotoForCheck(id);
        return File(photo.Content, photo.ContentType);
    }

    [RequireOrganizerKey]
    [HttpPost("{id:int}/assign")]
    public async Task<IActionResult> Assign(int id, AssignRequest request)
    {
        await workflow.Assign(id, request.JudgeId!.Value);
        return await ViewCheck(id);
    }

    [RequireJudgeKey]
    [HttpPost("{id:int}/accept")]
    public async Task<IActionResult> Accept(int id, JudgeActionRequest request)
    {
        var judgeId = EffectiveJudgeId(request.JudgeId, out var mismatch);
        if (mismatch) return JudgeMismatch(request.JudgeId);
        await workflow.Accept(id, judgeId);
        return await ViewCheck(id);
    }

    // Продление срока начала проверки: только назначенный судья (в Keys — по его ключу).
    [RequireJudgeKey]
    [HttpPost("{id:int}/extend")]
    public async Task<IActionResult> Extend(int id, JudgeActionRequest request)
    {
        var judgeId = EffectiveJudgeId(request.JudgeId, out var mismatch);
        if (mismatch) return JudgeMismatch(request.JudgeId);
        await workflow.ExtendStartDeadline(id, judgeId);
        return await ViewCheck(id);
    }

    [RequireJudgeKey]
    [HttpPost("{id:int}/decline")]
    public async Task<IActionResult> Decline(int id, JudgeActionRequest request)
    {
        var judgeId = EffectiveJudgeId(request.JudgeId, out var mismatch);
        if (mismatch) return JudgeMismatch(request.JudgeId);
        await workflow.Decline(id, judgeId);
        return await ViewCheck(id);
    }

    [RequireOrganizerKey]
    [HttpPost("{id:int}/escalate")]
    public async Task<IActionResult> Escalate(int id, [FromQuery] int? seniorId)
    {
        await workflow.Escalate(id, seniorId);
        return await ViewCheck(id);
    }

    [RequireJudgeKey]
    [HttpPost("{id:int}/complete")]
    public async Task<IActionResult> Complete(int id, CompleteRequest request)
    {
        var judgeId = EffectiveJudgeId(request.JudgeId, out var mismatch);
        if (mismatch) return JudgeMismatch(request.JudgeId);
        var result = await workflow.Complete(id, new CompleteRequest(judgeId, request.IsCorrect, request.Comment));
        return Ok(new { result.Id, result.CheckRequestId, result.IsCorrect, result.PointsAwarded, result.Comment, result.CreatedAt });
    }

    [RequireOrganizerKey]
    [HttpPost("{id:int}/recheck")]
    public async Task<IActionResult> Recheck(int id, RecheckRequest request)
    {
        var check = await workflow.Recheck(id, request.ModeratorComment);
        return await ViewCheck(check.Id);
    }

    [RequireOrganizerKey]
    [HttpPost("recheck-task")]
    public async Task<IActionResult> RecheckTask(RecheckTaskRequest request)
    {
        var (taskId, requeued, checkIds) = await workflow.RecheckTask(request.TaskId, request.ModeratorComment);
        return Ok(new { taskId, requeued, checkIds });
    }
}
