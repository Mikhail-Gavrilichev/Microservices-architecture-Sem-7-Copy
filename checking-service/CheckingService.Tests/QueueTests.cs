using System.Net;
using System.Net.Http.Json;
using CheckingService.Models;
using CheckingService.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckingService.Tests;

public class QueueRecoveryTests
{
    // Регрессия P2: процесс остановился после commit подтверждения фото, до вызова диспетчера.
    // Свободный судья есть, посторонних запросов нет — назначение должно возобновиться само при старте.
    [Fact]
    public async Task CommittedQueue_IsAssignedAfterRestart_WithoutAnyRequest()
    {
        await using var app = await TestApp.CreateDatabase();
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();

        app.Start(recoveryIntervalSeconds: 3600);   // периодический повтор не успеет: работает запуск при старте
        var assigned = await app.WaitForCheck(check.Id, c => c.Status == CheckStatus.Assigned, TimeSpan.FromSeconds(15));

        Assert.Equal(CheckStatus.Assigned, assigned.Status);
        Assert.Equal(judge.Id, assigned.JudgeId);
        Assert.NotNull(assigned.AssignedAt);
    }

    // Та же ситуация в работающем процессе (например, диспетчер исчерпал повторы после commit):
    // зафиксированная заявка назначается периодическим повтором без участия пользователя.
    [Fact]
    public async Task CommittedQueue_IsAssignedByPeriodicRecovery_InRunningProcess()
    {
        await using var app = await TestApp.CreateDatabase();
        app.Start(recoveryIntervalSeconds: 1);
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();

        var assigned = await app.WaitForCheck(check.Id, c => c.Status == CheckStatus.Assigned, TimeSpan.FromSeconds(15));
        Assert.Equal(CheckStatus.Assigned, assigned.Status);
        Assert.Equal(judge.Id, assigned.JudgeId);
    }
}

// Проверка O: правила выбора судьи (роль, доступность, занятость) одинаково применяются
// ручным назначением (CheckingWorkflow.Assign) и автоматическим диспетчером.
public class AssignmentPolicyTests
{
    public static TheoryData<CheckStatus, JudgeRole, bool, bool, bool> Cases => new()
    {
        // статус работы,      роль кандидата,        доступен, занят,  допустим
        { CheckStatus.Queued,    JudgeRole.Judge,       true,  false, true  },
        { CheckStatus.Queued,    JudgeRole.SeniorJudge, true,  false, false },
        { CheckStatus.Escalated, JudgeRole.SeniorJudge, true,  false, true  },
        { CheckStatus.Escalated, JudgeRole.Judge,       true,  false, false },
        { CheckStatus.Queued,    JudgeRole.Judge,       false, false, false },
        { CheckStatus.Queued,    JudgeRole.Judge,       true,  true,  false },
        { CheckStatus.Escalated, JudgeRole.SeniorJudge, true,  true,  false },
    };

    private static async Task<(TestApp App, HttpClient Http, int CheckId, int JudgeId)> Arrange(
        CheckStatus work, JudgeRole role, bool available, bool busy)
    {
        var app = await TestApp.CreateDatabase();
        var http = app.Start();   // периодический повтор отключён на время теста (интервал 1 ч)
        var judge = await app.AddJudge(role, available);
        if (busy)
        {
            var active = await app.AddQueuedCheck(CheckStatus.Assigned, formId: 900);
            await using var db = app.Db();
            var row = await db.CheckRequests.FindAsync(active.Id);
            row!.JudgeId = judge.Id;
            row.Status = role == JudgeRole.SeniorJudge ? CheckStatus.Escalated : CheckStatus.Assigned;
            await db.SaveChangesAsync();
        }
        var check = await app.AddQueuedCheck(work);
        return (app, http, check.Id, judge.Id);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ManualAssignment_FollowsSharedPolicy(CheckStatus work, JudgeRole role, bool available, bool busy, bool allowed)
    {
        var (app, http, checkId, judgeId) = await Arrange(work, role, available, busy);
        await using var _ = app;
        var response = await http.PostAsJsonAsync($"/api/checks/{checkId}/assign", new { judgeId });
        Assert.Equal(allowed ? HttpStatusCode.OK : HttpStatusCode.Conflict, response.StatusCode);
        var check = await app.ReadCheck(checkId);
        Assert.Equal(allowed ? judgeId : null, check.JudgeId);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Dispatcher_FollowsSharedPolicy(CheckStatus work, JudgeRole role, bool available, bool busy, bool allowed)
    {
        var (app, _, checkId, judgeId) = await Arrange(work, role, available, busy);
        await using var __ = app;
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch();
        var check = await app.ReadCheck(checkId);
        Assert.Equal(allowed ? judgeId : null, check.JudgeId);
        Assert.Equal(allowed && work == CheckStatus.Queued ? CheckStatus.Assigned : work, check.Status);
    }
}
