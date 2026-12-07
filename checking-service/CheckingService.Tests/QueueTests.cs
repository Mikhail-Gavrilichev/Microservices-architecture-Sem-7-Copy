using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using CheckingService.Data;
using CheckingService.Models;
using CheckingService.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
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

    // Регрессия P3.1: выборка с LIMIT по свободным судьям каждой роли не блокирует обычную очередь
    // из-за переданных старшему работ без свободных старших, и безопасно завершается при 0 свободных судей.
    [Fact]
    public async Task Dispatcher_WithLimitByRole_DoesNotStarveQueuedBehindUnassignableEscalated()
    {
        await using var app = await TestApp.CreateDatabase();
        app.Start();
        var esc1 = await app.AddQueuedCheck(CheckStatus.Escalated, formId: 701);
        var esc2 = await app.AddQueuedCheck(CheckStatus.Escalated, formId: 702);
        var q1 = await app.AddQueuedCheck(CheckStatus.Queued, formId: 703);
        var q2 = await app.AddQueuedCheck(CheckStatus.Queued, formId: 704);

        // 0 свободных судей: очередь не меняется.
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch();
        Assert.Equal(CheckStatus.Queued, (await app.ReadCheck(q1.Id)).Status);

        // Свободен 1 обычный судья (старших нет): q1 назначается несмотря на esc1/esc2 впереди.
        var judge = await app.AddJudge(JudgeRole.Judge, available: true);
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch();

        Assert.Equal(CheckStatus.Escalated, (await app.ReadCheck(esc1.Id)).Status);
        Assert.Equal(CheckStatus.Escalated, (await app.ReadCheck(esc2.Id)).Status);
        var assigned = await app.ReadCheck(q1.Id);
        Assert.Equal(CheckStatus.Assigned, assigned.Status);
        Assert.Equal(judge.Id, assigned.JudgeId);
        Assert.Equal(CheckStatus.Queued, (await app.ReadCheck(q2.Id)).Status);

        // При 0 свободных судей (судья уже занят q1) очередь waiting вообще не выбирается (2 SQL: Judges + busy);
        // при 1 свободном судье выборка очереди содержит LIMIT.
        var sql = new List<string>();
        await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(app.ConnectionString).AddInterceptors(new SqlCapture(sql)).Options))
        {
            await new CheckDispatcher(db).Dispatch();
        }
        Assert.Equal(2, sql.Count);

        await app.AddJudge(JudgeRole.Judge, available: true);
        sql.Clear();
        await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(app.ConnectionString).AddInterceptors(new SqlCapture(sql)).Options))
        {
            await new CheckDispatcher(db).Dispatch();
        }
        Assert.Contains(sql, s => s.Contains("LIMIT", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class SqlCapture(List<string> sink) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            sink.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            sink.Add(command.CommandText);
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    // Регрессия 3.1: ошибка Dispatch после commit не возвращает клиенту 409/500 при зафиксированной операции,
    // логируется, а QueueRecoveryService затем назначает ожидающую заявку.
    [Fact]
    public async Task DispatchFailureAfterCommit_DoesNotFailOperation_LogsError_AndRecoveryResumes()
    {
        await using var app = await TestApp.CreateDatabase();
        var check = await app.AddQueuedCheck(CheckStatus.Queued, formId: 801);
        var logs = new List<string>();
        var failNext = new StrongBoxFlag(false); // при старте хоста пропускаем фоновый проход

        Environment.SetEnvironmentVariable("ConnectionStrings__Default", app.ConnectionString);
        Environment.SetEnvironmentVariable("GameFormsUrl", TestApp.StoppedGameForms);
        Environment.SetEnvironmentVariable("QueueRecoveryIntervalSeconds", "1");
        Environment.SetEnvironmentVariable("OrganizerApiKey", TestApp.TestOrganizerApiKey);
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.ConfigureLogging(l => l.AddProvider(new CapturingLoggerProvider(logs)));
            b.ConfigureServices(s => s.AddScoped<ICheckDispatcher>(sp =>
                new FaultOnceDispatcher(new CheckDispatcher(sp.GetRequiredService<AppDbContext>()), failNext)));
        });
        var http = factory.CreateClient();
        http.DefaultRequestHeaders.Add("X-Organizer-Key", TestApp.TestOrganizerApiKey);

        failNext.Fail = true;
        var createJudge = await http.PostAsJsonAsync("/api/judges", new { name = "Борис", role = "Judge", isAvailable = true });
        Assert.Equal(HttpStatusCode.Created, createJudge.StatusCode);
        string[] snapshot;
        lock (logs) snapshot = [.. logs];
        Assert.Contains(snapshot, m => m.Contains("QueueRecoveryService"));

        var recovered = await app.WaitForCheck(check.Id, c => c.Status == CheckStatus.Assigned, TimeSpan.FromSeconds(15));
        Assert.Equal(CheckStatus.Assigned, recovered.Status);
        Assert.NotNull(recovered.JudgeId);
    }

    private sealed class StrongBoxFlag(bool initial) { public volatile bool Fail = initial; }

    private sealed class FaultOnceDispatcher(ICheckDispatcher inner, StrongBoxFlag flag) : ICheckDispatcher
    {
        public Task Dispatch()
        {
            if (flag.Fail)
            {
                flag.Fail = false;
                throw new PostgresException("could not serialize access", "ERROR", "ERROR", "40001");
            }
            return inner.Dispatch();
        }
    }

    private sealed class CapturingLoggerProvider(List<string> sink) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(sink);
        public void Dispose() { }
        private sealed class CapturingLogger(List<string> sink) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (logLevel >= LogLevel.Error) lock (sink) sink.Add(formatter(state, exception));
            }
        }
    }
}
