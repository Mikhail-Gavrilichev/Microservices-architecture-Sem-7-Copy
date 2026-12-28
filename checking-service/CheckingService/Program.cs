using System.Text.Json.Serialization;
using CheckingService.Data;
using CheckingService.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var connection = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Укажите ConnectionStrings__Default.");
builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connection));
builder.Services.AddHttpClient<IGameFormsClient, GameFormsClient>(client =>
{
    var timeoutSeconds = builder.Configuration.GetValue<double>("GameFormsTimeoutSeconds", 5);
    if (!double.IsFinite(timeoutSeconds) || timeoutSeconds <= 0 || timeoutSeconds > 60)
        throw new InvalidOperationException("GameFormsTimeoutSeconds должен быть > 0 и <= 60.");
    client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
    client.BaseAddress = new Uri(builder.Configuration["GameFormsUrl"] ?? "http://localhost:8080");
    var organizerApiKey = builder.Configuration["OrganizerApiKey"];
    if (!string.IsNullOrEmpty(organizerApiKey))
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Organizer-Key", organizerApiKey);
});
builder.Services.AddScoped<IPhotoStorage, PhotoStorage>();
builder.Services.AddScoped<ICheckDispatcher, CheckDispatcher>();
// Серверные часы сроков назначения (в тестах подменяется управляемым TimeProvider)
// и серверное освобождение просроченных назначений в периодическом QueueRecoveryService.
// Длительность стадии (ожидание начала / ожидания завершения) — одна настройка на всё:
// AssignmentStartTimeoutMinutes (env ASSIGNMENT_START_TIMEOUT_MINUTES), по умолчанию 10.
var assignmentStartTimeoutMinutes = builder.Configuration.GetValue<double>("AssignmentStartTimeoutMinutes", 10);
if (!double.IsFinite(assignmentStartTimeoutMinutes) || assignmentStartTimeoutMinutes <= 0 || assignmentStartTimeoutMinutes > 24 * 60)
    throw new InvalidOperationException("AssignmentStartTimeoutMinutes должен быть > 0 и <= 1440.");
builder.Services.AddSingleton(new AssignmentTiming(TimeSpan.FromMinutes(assignmentStartTimeoutMinutes)));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IAssignmentExpiryService, AssignmentExpiryService>();
builder.Services.AddHostedService<QueueRecoveryService>(); // возобновление очереди после сбоя/перезапуска
builder.Services.AddScoped<CheckingWorkflow>();
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var teamMode = builder.Configuration["TeamAuthentication:Mode"] ?? "Demo";
if (teamMode is not ("Demo" or "Keys"))
    throw new InvalidOperationException("TeamAuthentication:Mode должен быть Demo или Keys.");
if (teamMode == "Keys")
{
    var entries = builder.Configuration.GetSection("TeamAuthentication:Keys").GetChildren().ToArray();
    if (entries.Length == 0 || entries.Any(e => string.IsNullOrWhiteSpace(e.Value) || e.Value.Length < 32)
        || entries.Select(e => e.Value).Distinct().Count() != entries.Length)
        throw new InvalidOperationException("Задайте уникальные секреты команд длиной не менее 32 символов.");
}
var judgeMode = builder.Configuration["JudgeAuthentication:Mode"] ?? "Demo";
if (judgeMode is not ("Demo" or "Keys"))
    throw new InvalidOperationException("JudgeAuthentication:Mode должен быть Demo или Keys.");
if (judgeMode == "Keys")
{
    var entries = builder.Configuration.GetSection("JudgeAuthentication:Keys").GetChildren().ToArray();
    if (entries.Length == 0
        || entries.Any(e => !int.TryParse(e.Key, out var id) || id < 1
            || string.IsNullOrWhiteSpace(e.Value) || e.Value.Length < 32)
        || entries.Select(e => e.Value).Distinct().Count() != entries.Length
        || entries.Select(e => e.Key).Distinct().Count() != entries.Length)
        throw new InvalidOperationException(
            "Задайте JudgeAuthentication:Keys — уникальные секреты судей длиной не менее 32 символов, ключ секции — идентификатор судьи.");
}
var app = builder.Build();
if (teamMode == "Demo")
    app.Logger.LogWarning("TeamAuthentication:Mode=Demo: участнический API открыт. Только локальная демонстрация, не реальный турнир.");
if (judgeMode == "Demo")
    app.Logger.LogWarning("JudgeAuthentication:Mode=Demo: операции судьи принимают ключ организатора и JudgeId из запроса. Только локальная демонстрация; для турнира включите Keys и судейские ключи.");
app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // Client disconnected: do not classify it as an upstream failure or write a response body.
        context.Response.StatusCode = 499;
    }
    catch (BusinessException ex)
    {
        context.Response.StatusCode = ex.Code;
        await context.Response.WriteAsJsonAsync(new { error = ex.Message });
    }
    catch (PostgresException ex) when (ex.SqlState is "40001" or "23505" or "40P01")
    {
        context.Response.StatusCode = 409;
        await context.Response.WriteAsJsonAsync(new { error = "Конфликт PostgreSQL при параллельном изменении данных. Обновите страницу и повторите операцию." });
    }
    catch (DbUpdateException ex)
    {
        context.Response.StatusCode = 409;
        var inner = ex.GetBaseException() as PostgresException;
        var message = inner?.SqlState is "40001" or "23505" or "40P01"
            ? "Конфликт PostgreSQL при параллельном изменении данных. Обновите страницу и повторите операцию."
            : "Конфликт записи: проверка уже существует или жюри занято. Обновите данные.";
        await context.Response.WriteAsJsonAsync(new { error = message });
    }
});
app.UseSwagger();
app.UseSwaggerUI();
app.MapControllers();
app.MapGet("/health/live", () => Results.Ok(new { status = "live" }));
app.MapGet("/health/ready", async (AppDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok(new { status = "ready" }) : Results.StatusCode(503));
app.MapGet("/api/health", async (AppDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503));

// Один экземпляр API в учебном Compose: применяем миграции до запуска HTTP-сервера.
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();

app.Run();

// Точка входа для интеграционных тестов (WebApplicationFactory).
public partial class Program;
