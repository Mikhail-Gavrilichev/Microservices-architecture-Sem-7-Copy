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
    client.BaseAddress = new Uri(builder.Configuration["GameFormsUrl"] ?? "http://localhost:8080");
    var organizerApiKey = builder.Configuration["OrganizerApiKey"];
    if (!string.IsNullOrEmpty(organizerApiKey))
        client.DefaultRequestHeaders.TryAddWithoutValidation("X-Organizer-Key", organizerApiKey);
});
builder.Services.AddScoped<IPhotoStorage, PhotoStorage>();
builder.Services.AddScoped<ICheckDispatcher, CheckDispatcher>();
builder.Services.AddHostedService<QueueRecoveryService>(); // возобновление очереди после сбоя/перезапуска
builder.Services.AddScoped<CheckingWorkflow>();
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
app.MapGet("/api/health", async (AppDbContext db) =>
    await db.Database.CanConnectAsync() ? Results.Ok(new { status = "ok" }) : Results.StatusCode(503));

// Один экземпляр API в учебном Compose: применяем миграции до запуска HTTP-сервера.
using (var scope = app.Services.CreateScope())
    await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();

app.Run();

// Точка входа для интеграционных тестов (WebApplicationFactory).
public partial class Program;
