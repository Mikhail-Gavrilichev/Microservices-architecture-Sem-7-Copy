using System.Text.Json.Serialization;
using GameFormsService.Data;
using GameFormsService.Services;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Укажите ConnectionStrings__Default в переменных окружения.");

builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<WorkflowService>();
builder.Services.AddSingleton(new BoundedPrintCache<PrintableSet>(
    builder.Configuration.GetValue<int?>("PrintCacheCapacity") ?? 128));
builder.Services.AddScoped<PrintService>();
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.Use(async (context, next) =>
{
    try { await next(context); }
    catch (BusinessException ex)
    {
        context.Response.StatusCode = ex.StatusCode;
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
            : "Конфликт данных: запись уже существует или нарушена связь с другой записью.";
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

// Один экземпляр backend при старте Compose: миграции выполняются до приёма запросов.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();
}

app.Run();

// Точка входа для интеграционных тестов (WebApplicationFactory).
public partial class Program;
