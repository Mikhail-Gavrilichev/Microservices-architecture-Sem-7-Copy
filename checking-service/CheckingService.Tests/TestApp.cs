using System.Globalization;
using CheckingService.Data;
using CheckingService.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace CheckingService.Tests;

/// <summary>
/// Отдельная база PostgreSQL на тест и запуск API «Вердикта» поверх неё.
/// Сервер задаётся переменной TEST_POSTGRES. «Листок» в тестах остановлен: адрес указывает на закрытый порт.
/// </summary>
public sealed class TestApp : IAsyncDisposable
{
    private static readonly string Server = Environment.GetEnvironmentVariable("TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=5432;Username=postgres;Password=postgres";
    public const string StoppedGameForms = "http://127.0.0.1:9";
    public const string TestOrganizerApiKey = "test-organizer-key";

    private readonly string database = $"checking_test_{Guid.NewGuid():N}";
    private readonly string contentRoot = Path.Combine(Path.GetTempPath(), "checking-test-" + Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program>? factory;

    public string ConnectionString { get; private set; } = "";

    /// <summary>Каталог тестового приложения; фотохранилище расположено в photos/ внутри него.</summary>
    public string ContentRoot => contentRoot;

    public static async Task<TestApp> CreateDatabase()
    {
        var app = new TestApp();
        await using (var admin = new NpgsqlConnection(Server))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{app.database}\"", admin);
            await create.ExecuteNonQueryAsync();
        }
        app.ConnectionString = new NpgsqlConnectionStringBuilder(Server) { Database = app.database, Pooling = false }.ConnectionString;
        await using var db = app.Db();
        await db.Database.MigrateAsync();
        Directory.CreateDirectory(app.contentRoot);
        return app;
    }

    public AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(ConnectionString).Options);

    /// <summary>Запускает процесс API (миграции, фоновые службы) поверх уже существующей базы.</summary>
    public HttpClient Start(int recoveryIntervalSeconds = 3600, string? gameFormsUrl = null,
        string? organizerApiKey = TestOrganizerApiKey, TimeProvider? timeProvider = null,
        double? assignmentStartTimeoutMinutes = null)
    {
        Environment.SetEnvironmentVariable("ConnectionStrings__Default", ConnectionString);
        Environment.SetEnvironmentVariable("GameFormsUrl", gameFormsUrl ?? StoppedGameForms);
        Environment.SetEnvironmentVariable("QueueRecoveryIntervalSeconds", recoveryIntervalSeconds.ToString());
        var previousOrganizerApiKey = Environment.GetEnvironmentVariable("OrganizerApiKey");
        Environment.SetEnvironmentVariable("OrganizerApiKey", organizerApiKey ?? "");
        var previousAssignmentTimeout = Environment.GetEnvironmentVariable("AssignmentStartTimeoutMinutes");
        if (assignmentStartTimeoutMinutes.HasValue)
            Environment.SetEnvironmentVariable("AssignmentStartTimeoutMinutes",
                assignmentStartTimeoutMinutes.Value.ToString(CultureInfo.InvariantCulture));
        try
        {
            factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            {
                b.UseContentRoot(contentRoot);
                // Управляемые часы: серверные сроки назначения в тестах не привязаны к реальному времени.
                if (timeProvider != null)
                    b.ConfigureServices(s => s.AddSingleton(timeProvider));
            });
            var client = factory.CreateClient();
            if (!string.IsNullOrWhiteSpace(organizerApiKey))
                client.DefaultRequestHeaders.Add("X-Organizer-Key", organizerApiKey);
            return client;
        }
        finally
        {
            // The test host has captured its configuration; do not leak the key to later tests/processes.
            Environment.SetEnvironmentVariable("OrganizerApiKey", previousOrganizerApiKey);
            Environment.SetEnvironmentVariable("AssignmentStartTimeoutMinutes", previousAssignmentTimeout);
        }
    }

    public IServiceProvider Services => factory!.Services;
    public HttpClient CreateAnonymousClient() => factory!.CreateClient();

    /// <summary>Имитирует остановку процесса: хост и его фоновые службы завершаются, база остаётся.</summary>
    public async Task Stop()
    {
        if (factory != null) await factory.DisposeAsync();
        factory = null;
    }

    public async ValueTask DisposeAsync()
    {
        await Stop();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Server);
        await admin.OpenAsync();
        await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)", admin);
        await drop.ExecuteNonQueryAsync();
        try { Directory.Delete(contentRoot, true); } catch (IOException) { }
    }

    public async Task<Submission> AddSubmission(SubmissionStatus status = SubmissionStatus.Created, int formId = 101,
        int taskId = 5, int points = 7, bool pointsCaptured = true)
    {
        await using var db = Db();
        var submission = new Submission
        {
            TeamId = "team-1", GameName = "Игра", GameId = 1, FormId = formId, TaskId = taskId, Answer = "42",
            TaskCondition = "Условие", CorrectAnswer = "42", TaskPoints = points, TaskPointsCaptured = pointsCaptured,
            Status = status
        };
        db.Submissions.Add(submission);
        await db.SaveChangesAsync();
        return submission;
    }

    public async Task<Judge> AddJudge(JudgeRole role = JudgeRole.Judge, bool available = true)
    {
        await using var db = Db();
        var judge = new Judge { Name = $"{role}-{Guid.NewGuid():N}"[..20], Role = role, IsAvailable = available };
        db.Judges.Add(judge);
        await db.SaveChangesAsync();
        return judge;
    }

    /// <summary>Состояние сразу после commit подтверждения фото: решение принято, заявка в очереди, назначения ещё нет.</summary>
    public async Task<CheckRequest> AddQueuedCheck(CheckStatus status = CheckStatus.Queued, int formId = 101)
    {
        var submission = await AddSubmission(SubmissionStatus.AcceptedForChecking, formId);
        await using var db = Db();
        var check = new CheckRequest { SubmissionId = submission.Id, Status = status };
        db.CheckRequests.Add(check);
        await db.SaveChangesAsync();
        return check;
    }

    public async Task<CheckRequest> ReadCheck(int id)
    {
        await using var db = Db();
        return await db.CheckRequests.AsNoTracking().SingleAsync(c => c.Id == id);
    }

    /// <summary>Ждёт условия в БД (без фиксированных задержек в коде приложения).</summary>
    public async Task<CheckRequest> WaitForCheck(int id, Func<CheckRequest, bool> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            var check = await ReadCheck(id);
            if (condition(check) || DateTime.UtcNow > deadline) return check;
            await Task.Delay(50);
        }
    }
}
