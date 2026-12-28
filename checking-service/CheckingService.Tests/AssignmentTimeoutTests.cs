using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Data;
using CheckingService.Models;
using CheckingService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckingService.Tests;

/// <summary>
/// Автоматическое освобождение назначенной, но не начатой проверки через 10 минут.
/// Все сценарии — на реальном PostgreSQL (отдельная БД на тест, как в TestApp):
/// конкурентные проверки блокировок судьи и условного обновления освобождения
/// на mock-объектах не подменяются. Время — управляемый FakeTimeProvider:
/// тесты не ждут реальные 10 минут, а сдвигают серверные часы и дедлайны в БД.
/// </summary>
public class AssignmentTimeoutTests
{
    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
        public DateTime UtcNow => _now.UtcDateTime;
    }

    private static void AssertDeadlineClose(DateTime expected, DateTime? actual, string what)
    {
        Assert.True(actual.HasValue, $"{what}: срок не задан");
        var diff = Math.Abs((actual!.Value - expected).TotalSeconds);
        Assert.True(diff < 2, $"{what}: ожидался срок около {expected:O}, фактический {actual:O} (разница {diff:0.0} с)");
    }

    private static async Task<CheckRequest> Assign(TestApp app, HttpClient http, int checkId, int judgeId)
    {
        var response = await http.PostAsJsonAsync($"/api/checks/{checkId}/assign", new { judgeId });
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            // Стартовый проход QueueRecoveryService мог успеть назначить работу этому же
            // судье раньше ручного запроса (тот же дедлайн даёт и диспетчер).
            var existing = await app.ReadCheck(checkId);
            if (existing.JudgeId == judgeId && AssignmentTiming.AwaitingStart(existing.Status, existing.JudgeId))
                return existing;
        }
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await app.ReadCheck(checkId);
    }

    private static async Task<HttpResponseMessage> JudgePost(HttpClient http, int checkId, string action, int judgeId) =>
        await http.PostAsJsonAsync($"/api/checks/{checkId}/{action}", new { judgeId });

    private static async Task<int> ReleaseExpired(TestApp app)
    {
        using var scope = app.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IAssignmentExpiryService>()
            .ReleaseExpiredAssignments();
    }

    private static async Task Dispatch(TestApp app)
    {
        using var scope = app.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch();
    }

    private static async Task SetAvailable(TestApp app, int judgeId, bool available)
    {
        await using var db = app.Db();
        var judge = await db.Judges.FindAsync(judgeId);
        Assert.NotNull(judge);
        judge!.IsAvailable = available;
        await db.SaveChangesAsync();
    }

    // (1) После назначения создаётся срок ожидания 10 минут — ручное назначение.
    [Fact]
    public async Task ManualAssignment_CreatesTenMinuteStartDeadline()
    {
        await using var app = await TestApp.CreateDatabase();
        var t0 = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(t0);
        var http = app.Start(timeProvider: clock);
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();

        var assigned = await Assign(app, http, check.Id, judge.Id);

        Assert.Equal(CheckStatus.Assigned, assigned.Status);
        Assert.Equal(judge.Id, assigned.JudgeId);
        AssertDeadlineClose(clock.UtcNow, assigned.AssignedAt, "AssignedAt");
        AssertDeadlineClose(t0.UtcDateTime.AddMinutes(10), assigned.StartDeadlineAt, "StartDeadlineAt");

        var view = await http.GetFromJsonAsync<JsonElement>($"/api/checks/{check.Id}");
        Assert.Equal("Assigned", view.GetProperty("status").GetString());
        AssertDeadlineClose(t0.UtcDateTime.AddMinutes(10),
            view.GetProperty("startDeadlineAt").GetDateTime(), "startDeadlineAt в JudgeView");
        Assert.True(view.TryGetProperty("serverNow", out _), "JudgeView должен отдавать серверное время для калибровки таймера");
    }

    // (1) Тот же срок создаёт автоматический диспетчер.
    [Fact]
    public async Task DispatcherAssignment_CreatesTenMinuteStartDeadline()
    {
        await using var app = await TestApp.CreateDatabase();
        var t0 = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(t0);
        app.Start(timeProvider: clock);
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();

        await Dispatch(app);

        var assigned = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Assigned, assigned.Status);
        Assert.Equal(judge.Id, assigned.JudgeId);
        AssertDeadlineClose(t0.UtcDateTime.AddMinutes(10), assigned.StartDeadlineAt, "StartDeadlineAt диспетчера");
    }

    // (2) До истечения срока работа остаётся назначенной; (6) после — освобождается.
    [Fact]
    public async Task BeforeDeadline_NoRelease_AfterDeadline_ReleaseReturnsWorkToQueue()
    {
        await using var app = await TestApp.CreateDatabase();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var http = app.Start(timeProvider: clock);
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        await Assign(app, http, check.Id, judge.Id);

        clock.Advance(TimeSpan.FromMinutes(9).Add(TimeSpan.FromSeconds(59)));
        Assert.Equal(0, await ReleaseExpired(app));
        var still = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Assigned, still.Status);
        Assert.Equal(judge.Id, still.JudgeId);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(1, await ReleaseExpired(app));
        var released = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Queued, released.Status);
        Assert.Null(released.JudgeId);
        Assert.Null(released.AssignedAt);
        Assert.Null(released.StartDeadlineAt);
    }

    // Открытие страницы/получение работы началом проверки не считается: статус и срок не меняются,
    // и работа всё равно освобождается по истечении 10 минут.
    [Fact]
    public async Task ViewingWork_DoesNotStartCheck_AndStillExpires()
    {
        await using var app = await TestApp.CreateDatabase();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var http = app.Start(timeProvider: clock);
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        await Assign(app, http, check.Id, judge.Id);

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync($"/api/checks/{check.Id}")).StatusCode);
        var mine = await http.GetFromJsonAsync<JsonElement>($"/api/judges/{judge.Id}/checks");
        Assert.Contains(mine.EnumerateArray(), c => c.GetProperty("id").GetInt32() == check.Id);

        var afterView = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Assigned, afterView.Status);
        Assert.NotNull(afterView.StartDeadlineAt);

        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(1, await ReleaseExpired(app));
        Assert.Equal(CheckStatus.Queued, (await app.ReadCheck(check.Id)).Status);
    }

    // (4)+(5) Продление сдвигает дедлайн на 10 минут от текущего серверного времени,
    // и старый дедлайн после этого работу больше не освобождает.
    [Fact]
    public async Task Extend_BeforeDeadline_ShiftsDeadline_AndOldDeadlineDoesNotRelease()
    {
        await using var app = await TestApp.CreateDatabase();
        var t0 = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(t0);
        var http = app.Start(timeProvider: clock);
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        await Assign(app, http, check.Id, judge.Id);

        clock.Advance(TimeSpan.FromMinutes(9)); // t0+9: внутри окна предупреждения
        var extend = await JudgePost(http, check.Id, "extend", judge.Id);
        Assert.Equal(HttpStatusCode.OK, extend.StatusCode);
        var extended = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Assigned, extended.Status);
        Assert.Equal(judge.Id, extended.JudgeId);
        AssertDeadlineClose(t0.UtcDateTime.AddMinutes(19), extended.StartDeadlineAt, "продлённый StartDeadlineAt");

        clock.Advance(TimeSpan.FromMinutes(2)); // t0+11: старый дедлайн (t0+10) уже прошёл
        Assert.Equal(0, await ReleaseExpired(app));
        Assert.Equal(CheckStatus.Assigned, (await app.ReadCheck(check.Id)).Status);

        clock.Advance(TimeSpan.FromMinutes(8).Add(TimeSpan.FromSeconds(1))); // t0+19:01 — прошёл и новый
        Assert.Equal(1, await ReleaseExpired(app));
        Assert.Equal(CheckStatus.Queued, (await app.ReadCheck(check.Id)).Status);
    }

    // Повторный запрос продления не суммирует периоды: срок считается от текущего времени.
    [Fact]
    public async Task RepeatedExtend_DoesNotStackPeriods()
    {
        await using var app = await TestApp.CreateDatabase();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var http = app.Start(timeProvider: clock);
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        await Assign(app, http, check.Id, judge.Id);

        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(HttpStatusCode.OK, (await JudgePost(http, check.Id, "extend", judge.Id)).StatusCode);
        var first = (await app.ReadCheck(check.Id)).StartDeadlineAt;
        Assert.Equal(HttpStatusCode.OK, (await JudgePost(http, check.Id, "extend", judge.Id)).StatusCode);
        var second = (await app.ReadCheck(check.Id)).StartDeadlineAt;

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.True(Math.Abs((second!.Value - first!.Value).TotalSeconds) < 2,
            $"повторное продление сдвинуло срок ещё на {(second.Value - first.Value)}");
    }

    // (7) Проверка, начатая до истечения, автоматическому освобождению не подлежит —
    // даже спустя часы, и по ней можно завершить проверку.
    [Fact]
    public async Task AcceptBeforeDeadline_NeverExpires_AndCanCompleteLater()
    {
        await using var app = await TestApp.CreateDatabase();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var http = app.Start(timeProvider: clock);
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        await Assign(app, http, check.Id, judge.Id);

        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal(HttpStatusCode.OK, (await JudgePost(http, check.Id, "accept", judge.Id)).StatusCode);
        var accepted = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Accepted, accepted.Status);
        Assert.Null(accepted.StartDeadlineAt);

        clock.Advance(TimeSpan.FromHours(2));
        Assert.Equal(0, await ReleaseExpired(app));
        Assert.Equal(CheckStatus.Accepted, (await app.ReadCheck(check.Id)).Status);

        var complete = await http.PostAsJsonAsync($"/api/checks/{check.Id}/complete",
            new { judgeId = judge.Id, isCorrect = true });
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        Assert.Equal(CheckStatus.Completed, (await app.ReadCheck(check.Id)).Status);
    }

    // (8) Конкурентные продление и освобождение на реальном PostgreSQL: ровно один
    // когерентный исход — либо продление закоммитилось раньше и работа осталась за судьёй
    // с новым будущим сроком, либо освобождение раньше, и продление получило 409.
    [Fact]
    public async Task ConcurrentExtendAndRelease_ExactlyOneCoherentOutcome()
    {
        await using var app = await TestApp.CreateDatabase();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var http = app.Start(timeProvider: clock);
        var judge = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        await Assign(app, http, check.Id, judge.Id);
        clock.Advance(TimeSpan.FromMinutes(10).Add(TimeSpan.FromSeconds(30))); // срок прошёл, освобождение ещё не выполнялось

        var extendTask = JudgePost(http, check.Id, "extend", judge.Id);
        var releaseTask = ReleaseExpired(app);
        var extend = await extendTask;
        var released = await releaseTask;
        var final = await app.ReadCheck(check.Id);

        if (extend.StatusCode == HttpStatusCode.OK)
        {
            Assert.Equal(0, released);
            Assert.Equal(CheckStatus.Assigned, final.Status);
            Assert.Equal(judge.Id, final.JudgeId);
            AssertDeadlineClose(clock.UtcNow.AddMinutes(10), final.StartDeadlineAt, "дедлайн после выигравшего продления");
        }
        else
        {
            Assert.Equal(HttpStatusCode.Conflict, extend.StatusCode);
            Assert.Equal(1, released);
            Assert.Equal(CheckStatus.Queued, final.Status);
            Assert.Null(final.JudgeId);
            Assert.Null(final.StartDeadlineAt);
        }
        // Смешанного состояния (очередь с чужим сроком / назначение без срока) быть не должно.
        Assert.Equal(final.JudgeId != null, final.StartDeadlineAt != null);
    }

    // (9) Старый дедлайн не снимает работу после переназначения другому проверяющему,
    // даже если момент старого срока наступает уже после переназначения.
    [Fact]
    public async Task OldDeadline_DoesNotRelease_AfterReassignmentToAnotherJudge()
    {
        await using var app = await TestApp.CreateDatabase();
        var t0 = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(t0);
        var http = app.Start(timeProvider: clock);
        var first = await app.AddJudge();
        var second = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        var assignedToFirst = await Assign(app, http, check.Id, first.Id);
        var oldDeadline = assignedToFirst.StartDeadlineAt;
        Assert.NotNull(oldDeadline);

        // Освобождение по сроку + переназначение второму судье до истечения его срока.
        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(1, await ReleaseExpired(app));
        var assignedToSecond = await Assign(app, http, check.Id, second.Id);
        Assert.Equal(second.Id, assignedToSecond.JudgeId);
        AssertDeadlineClose(t0.UtcDateTime.AddMinutes(21), assignedToSecond.StartDeadlineAt, "дедлайн второго судьи");

        // «Старый таймер» первого назначения срабатывает повторно — работа второго не тронута.
        Assert.Equal(0, await ReleaseExpired(app));
        var current = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Assigned, current.Status);
        Assert.Equal(second.Id, current.JudgeId);
        AssertDeadlineClose(oldDeadline!.Value.AddMinutes(11), current.StartDeadlineAt, "дедлайн второго судьи после старого таймера");
    }

    // (10) Несколько реплик: два сервиса освобождения одновременно освобождают ровно один раз,
    // а два диспетчера после этого назначают работу ровно одному проверяющему.
    [Fact]
    public async Task ConcurrentReplicas_ReleaseOnce_DispatchAssignsOnce()
    {
        await using var app = await TestApp.CreateDatabase();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var http = app.Start(timeProvider: clock);
        var judge1 = await app.AddJudge();
        var judge2 = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        await Assign(app, http, check.Id, judge1.Id);
        clock.Advance(TimeSpan.FromMinutes(11));

        var replicaA = new AssignmentExpiryService(app.Db(), clock);
        var replicaB = new AssignmentExpiryService(app.Db(), clock);
        var released = await Task.WhenAll(
            replicaA.ReleaseExpiredAssignments(),
            replicaB.ReleaseExpiredAssignments());
        Assert.Equal(1, released.Sum());
        var queued = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Queued, queued.Status);
        Assert.Null(queued.JudgeId);

        using var scopeA = app.Services.CreateScope();
        using var scopeB = app.Services.CreateScope();
        await Task.WhenAll(
            scopeA.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch(),
            scopeB.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch());
        var assigned = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Assigned, assigned.Status);
        Assert.True(assigned.JudgeId == judge1.Id || assigned.JudgeId == judge2.Id,
            $"работа должна быть назначена ровно одному судье, назначена: {assigned.JudgeId}");
        Assert.NotNull(assigned.StartDeadlineAt);
        await using var db = app.Db();
        var activeCount = await db.CheckRequests.CountAsync(c => c.SubmissionId == assigned.SubmissionId
            && (c.Status == CheckStatus.Assigned || c.Status == CheckStatus.Accepted || c.Status == CheckStatus.Escalated));
        Assert.Equal(1, activeCount);
    }

    // (11) После перезапуска сервиса просроченное назначение обрабатывается стартовым
    // проходом восстановления: работа освобождается и назначается другому свободному судье.
    [Fact]
    public async Task ExpiredAssignment_AfterRestart_IsReleasedAndRedispatched()
    {
        await using var app = await TestApp.CreateDatabase();
        var t0 = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(t0);
        // Маркёрная работа + доступный судья: их назначение стартовым проходом доказывает,
        // что первый проход восстановления уже выполнился и не помешает ручной подготовке.
        var markerJudge = await app.AddJudge();
        var markerCheck = await app.AddQueuedCheck(formId: 4201);
        // Второй судья создан раньше первого (меньший Id): диспетчер после освобождения выберет его.
        // До перезапуска он недоступен, поэтому освободить работу может только рестарт.
        var otherJudge = await app.AddJudge(available: false);
        var judge = await app.AddJudge(available: false);
        var check = await app.AddQueuedCheck();
        app.Start(timeProvider: clock); // интервал 3600: работает только стартовый проход, который докажет маркёр
        await app.WaitForCheck(markerCheck.Id, c => c.Status == CheckStatus.Assigned, TimeSpan.FromSeconds(15));

        await SetAvailable(app, judge.Id, true);
        await Dispatch(app); // только judge свободен из пары: работа уходит ему с дедлайном t0+10
        var assignedToJudge = await app.ReadCheck(check.Id);
        Assert.Equal(judge.Id, assignedToJudge.JudgeId);
        AssertDeadlineClose(t0.UtcDateTime.AddMinutes(10), assignedToJudge.StartDeadlineAt, "дедлайн до перезапуска");

        clock.Advance(TimeSpan.FromMinutes(11));
        await app.Stop(); // процесс остановлен до освобождения; база и дедлайн в БД остаются
        await SetAvailable(app, otherJudge.Id, true);

        app.Start(timeProvider: clock); // старт: освобождение просроченного, затем диспетчер
        var assigned = await app.WaitForCheck(check.Id,
            c => c.JudgeId == otherJudge.Id && c.Status == CheckStatus.Assigned, TimeSpan.FromSeconds(15));
        Assert.Equal(otherJudge.Id, assigned.JudgeId);
        AssertDeadlineClose(t0.UtcDateTime.AddMinutes(21), assigned.StartDeadlineAt, "дедлайн после перезапуска");
    }

    // (12) После освобождения работа исчезает из списка прежнего проверяющего,
    // видна в очереди и снова назначается другому.
    [Fact]
    public async Task ReleasedWork_DisappearsFromOldJudgeList_AndIsAssignableToAnother()
    {
        await using var app = await TestApp.CreateDatabase();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var http = app.Start(timeProvider: clock);
        var judge1 = await app.AddJudge();
        var judge2 = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        await Assign(app, http, check.Id, judge1.Id);

        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(1, await ReleaseExpired(app));

        var oldJudgeChecks = await http.GetFromJsonAsync<JsonElement>($"/api/judges/{judge1.Id}/checks");
        Assert.DoesNotContain(oldJudgeChecks.EnumerateArray(), c => c.GetProperty("id").GetInt32() == check.Id);
        var queue = await http.GetFromJsonAsync<JsonElement>("/api/checks/queue");
        Assert.Contains(queue.EnumerateArray(), c => c.GetProperty("id").GetInt32() == check.Id
            && c.GetProperty("status").GetString() == "Queued");

        var reassigned = await Assign(app, http, check.Id, judge2.Id);
        Assert.Equal(judge2.Id, reassigned.JudgeId);
        Assert.Equal(CheckStatus.Assigned, reassigned.Status);
    }

    // (13) Чужим/бывшим судьёй продлить или начать проверку нельзя; его запоздалые запросы
    // не меняют ни назначение, ни дедлайн нового проверяющего.
    [Fact]
    public async Task FormerJudge_CannotExtendOrAccept_AndNewAssignmentUnchanged()
    {
        await using var app = await TestApp.CreateDatabase();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var http = app.Start(timeProvider: clock);
        var judge1 = await app.AddJudge();
        var judge2 = await app.AddJudge();
        var check = await app.AddQueuedCheck();
        await Assign(app, http, check.Id, judge1.Id);

        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(1, await ReleaseExpired(app));
        Assert.Equal(HttpStatusCode.Conflict, (await JudgePost(http, check.Id, "extend", judge1.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await JudgePost(http, check.Id, "accept", judge1.Id)).StatusCode);

        var assignedToSecond = await Assign(app, http, check.Id, judge2.Id);
        var deadline = assignedToSecond.StartDeadlineAt;
        Assert.Equal(HttpStatusCode.Conflict, (await JudgePost(http, check.Id, "extend", judge1.Id)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await JudgePost(http, check.Id, "accept", judge1.Id)).StatusCode);

        var current = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Assigned, current.Status);
        Assert.Equal(judge2.Id, current.JudgeId);
        Assert.Equal(deadline, current.StartDeadlineAt);

        // А действующий проверяющий продлевает без ограничений.
        Assert.Equal(HttpStatusCode.OK, (await JudgePost(http, check.Id, "extend", judge2.Id)).StatusCode);
    }

    // Назначенная старшему работа по истечении срока возвращается не в общую очередь,
    // а в очередь эскалации (Escalated без судьи) — как при Decline/недоступности судьи.
    [Fact]
    public async Task SeniorAssignment_ExpiresBackToEscalatedQueue()
    {
        await using var app = await TestApp.CreateDatabase();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var http = app.Start(timeProvider: clock);
        var senior1 = await app.AddJudge(JudgeRole.SeniorJudge);
        var senior2 = await app.AddJudge(JudgeRole.SeniorJudge);
        var check = await app.AddQueuedCheck(CheckStatus.Escalated);
        var assigned = await Assign(app, http, check.Id, senior1.Id);
        Assert.Equal(CheckStatus.Escalated, assigned.Status);
        Assert.Equal(senior1.Id, assigned.JudgeId);
        Assert.NotNull(assigned.StartDeadlineAt);

        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal(1, await ReleaseExpired(app));
        var released = await app.ReadCheck(check.Id);
        Assert.Equal(CheckStatus.Escalated, released.Status);
        Assert.Null(released.JudgeId);
        Assert.Null(released.StartDeadlineAt);

        var queue = await http.GetFromJsonAsync<JsonElement>("/api/checks/queue");
        Assert.Contains(queue.EnumerateArray(), c => c.GetProperty("id").GetInt32() == check.Id);
        var reassigned = await Assign(app, http, check.Id, senior2.Id);
        Assert.Equal(senior2.Id, reassigned.JudgeId);
        Assert.Equal(CheckStatus.Escalated, reassigned.Status);
    }

    // Совместимость со старыми данными: назначение без StartDeadlineAt освобождается
    // по AssignedAt + 10 минут, а свежее старое назначение с дедлайном в будущем — нет.
    [Fact]
    public async Task LegacyAssignmentWithoutDeadline_ExpiresByAssignedAtPlusTenMinutes()
    {
        await using var app = await TestApp.CreateDatabase();
        var t0 = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(t0);
        app.Start(timeProvider: clock);
        var staleJudge = await app.AddJudge();
        var freshJudge = await app.AddJudge();

        async Task<CheckRequest> SeedLegacyAssigned(int judgeId, DateTime assignedAt, int formId)
        {
            var submission = await app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId);
            await using var db = app.Db();
            var check = new CheckRequest
            {
                SubmissionId = submission.Id,
                JudgeId = judgeId,
                Status = CheckStatus.Assigned,
                AssignedAt = assignedAt,
                StartDeadlineAt = null
            };
            db.CheckRequests.Add(check);
            await db.SaveChangesAsync();
            return check;
        }

        var stale = await SeedLegacyAssigned(staleJudge.Id, t0.UtcDateTime.AddMinutes(-11), 4101);
        var fresh = await SeedLegacyAssigned(freshJudge.Id, t0.UtcDateTime.AddMinutes(-5), 4102);

        Assert.Equal(1, await ReleaseExpired(app));
        Assert.Equal(CheckStatus.Queued, (await app.ReadCheck(stale.Id)).Status);
        var stillFresh = await app.ReadCheck(fresh.Id);
        Assert.Equal(CheckStatus.Assigned, stillFresh.Status);
        Assert.Equal(freshJudge.Id, stillFresh.JudgeId);
    }
}
