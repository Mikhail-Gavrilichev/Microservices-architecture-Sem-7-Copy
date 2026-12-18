

<!-- PDF page 76 -->

Сначала проверь существующие API и возможность получить нужные данные одним запросом или 
запросом с ограниченным количеством комплектов. 
Используй уже существующие маршруты и модели, если это возможно. 
Не создавай сложную систему кеширования, новые подсистемы загрузки или дополнительные 
зависимости. 
3.3. Замеры 
Проведи замеры на нескольких значениях: 
• 
Q — количество работ в очереди; 
• 
J — количество доступных судей; 
• 
S — количество комплектов. 
Зафиксируй: 
• 
p95 времени выполнения; 
• 
количество SQL-запросов; 
• 
количество HTTP-запросов; 
• 
время осушения очереди. 
Сравни результаты до и после изменений, если исходную реализацию можно проверить без 
нарушения текущего кода. 
Если полноценные замеры до изменений невозможны, честно укажи это. 
Не создавай отдельную систему мониторинга. Достаточно воспроизводимого тестового сценария и 
фиксации результатов. 
3. Небольшие дополнительные исправления 
Обработай только следующие небольшие замечания, если они всё ещё актуальны. 
3.1. Логирование Dispatch после Commit 
В ValidatePhoto, Complete, Decline, CreateJudge и SetJudgeAvailability вызов dispatcher.Dispatch() 
выполняется после CommitAsync(). 
Если диспетчер исчерпывает повторы, клиент может получить HTTP 409, хотя основная операция 
уже успешно зафиксирована. 
Минимально исправить это поведение: 
• 
Не возвращать ошибку основной операции, если она уже успешно зафиксирована. 
• 
Добавить обработку и логирование ошибки Dispatch после commit. 
• 
Оставить QueueRecoveryService ответственным за последующее возобновление очереди. 
Не переписывать механизм диспетчеризации. 
3.2. Документация 
Проверить и исправить только устаревшие фрагменты: 


<!-- PDF page 77 -->

• 
checking-service/README.md: описание предпросмотра фото и маршрута GET 
/api/submissions/{id}/photo?version=…. 
• 
checking-service/README.md: описание получения стоимости задачи при завершении или 
первом чтении результатов. 
Документация должна соответствовать фактическому поведению кода. 
Не переписывать README целиком. 
3.3. Межсервисный контракт 
В корневом README.md уже зафиксирован актуальный контракт передачи формы. 
Проверить возможность добавить один небольшой интеграционный тест, который подтверждает: 
• 
POST /api/submissions действительно обращается к GameFormsService; 
• 
корректно принимает выданную форму; 
• 
отклоняет повторный FormId. 
Не переписывать существующие тесты и не создавать масштабную интеграционную 
инфраструктуру. 
Если можно использовать существующие WebApplicationFactory и тестовые механизмы, используй 
их. 
3.4. Анонимность жюри 
Проверь, соответствует ли печатный лист в gameforms-service/frontend/app.js требованиям 
анонимности жюри. 
Если имя команды отображается непосредственно на области фотографирования и это 
противоречит требованиям проекта, внеси минимальное изменение. 
Не меняй остальную разметку и оформление печатного листа. 
3.5. CI 
Автоматический запуск тестов в CI отсутствует. 
Не создавай сложную CI-инфраструктуру. 
Если в репозитории уже есть подходящая конфигурация, добавь минимальный запуск 
существующих тестов. Если её нет, не создавай масштабную инфраструктуру ради этого замечания. 
4. Что уже исправлено — не переделывать 
Следующие пункты уже исправлены и подтверждены проверками: 
• 
Привязка предпросмотра фото к подтверждаемой версии, включая две вкладки и 
перезагрузку страницы. 
• 
Чтение старых и смешанных результатов при остановленном «Листке» без записи в БД при 
GET. 
• 
Явное идемпотентное восстановление POST /api/results/legacy-points для завершённых 
результатов. 


<!-- PDF page 78 -->

• 
Самостоятельное возобновление очереди после сбоя между commit и Dispatch() при 
рестарте и по таймеру через QueueRecoveryService. 
• 
SOLID S. 
• 
SOLID O в части общих тестов политики назначения. 
• 
SOLID D: отказ от PhysicalFile и физического пути в IPhotoStorage. 
• 
Фиксация актуального контракта передачи формы в корневом README.md. 
Не переписывай эти механизмы. Допускаются только небольшие изменения, если они 
непосредственно необходимы для устранения оставшихся замечаний. 
5. Проверки после исправлений 
Используй существующую тестовую инфраструктуру. 
Обязательно: 
• 
Запусти тесты GameFormsService.Tests. 
• 
Запусти тесты CheckingService.Tests. 
• 
Запусти существующие JS-тесты. 
• 
Проверь синтаксис обоих app.js. 
• 
Проверь сборку обоих backend-проектов. 
• 
Проведи конкурентные тесты на PostgreSQL. 
• 
Проверь восстановление старых незавершённых решений. 
• 
Проверь корректность HTTP-ответов и итоговых записей в БД. 
• 
Проверь замеры Q, J, S. 
Не ограничивайся тестами с моками там, где замечание требует реальной PostgreSQL. 
Не заявляй об успешном выполнении проверки, если она фактически не запускалась. 
6. Ограничения на изменения 
Запрещается: 
• 
переписывать оба сервиса; 
• 
менять архитектуру взаимодействия сервисов; 
• 
объединять две базы данных; 
• 
менять существующие бизнес-процессы без необходимости; 
• 
внедрять объектное хранилище; 
• 
добавлять новые технологии и зависимости без необходимости; 
• 
создавать дополнительные универсальные абстракции; 
• 
проводить массовый рефакторинг; 
• 
менять интерфейс, если это не требуется замечанием; 


<!-- PDF page 79 -->

• 
оптимизировать посторонние участки кода; 
• 
удалять уже работающие тесты; 
• 
подменять реальные проверки имитациями. 
Если можно исправить проблему изменением нескольких строк существующего метода, выбирай 
этот вариант. 
7. Итоговый отчёт 
После завершения работы предоставь краткий отчёт: 
1. Какие замечания исправлены. 
2. Какие файлы изменены. 
3. Какие изменения внесены в каждом файле. 
4. Какие тесты запущены и сколько прошло. 
5. Какие конкурентные сценарии проверены. 
6. Результаты замеров p95, SQL, HTTP и времени осушения очереди. 
7. Какие замечания остались нерешёнными и почему. 
Не приписывай себе проверки, которые не выполнялись. 
ГЛАВНОЕ ТРЕБОВАНИЕ 
Доработай существующий проект, а не создавай новый. Исправь только перечисленные 
оставшиеся проблемы. Максимально используй уже существующий код и механизмы. Не 
усложняй реализацию, не проводи ненужный рефакторинг и не трогай то, что уже работает. 
Результатом должен стать тот же проект с небольшими точечными изменениями, закрывающими 
оставшиеся замечания проверяющего. Результат в zip. https://github.com/Mikhail-
Gavrilichev/Microservices-architecture-Sem-7-Copy 
Начну с изучения текущего состояния проекта в workspace. 
Ran commands1 
Workspace пуст — клонирую репозиторий. 
Ran commands2 
Изучаю ключевые файлы. Начну с WorkflowService.cs (Приоритет 1). 
Explored3 reads 
ReadWorkflowService.cs 
ReadEntities.cs 
ReadFormSetConcurrencyTests.cs 
Теперь CheckingWorkflow.cs (Приоритет 2). 
Thought for 2 seconds 
Explored1 read 


<!-- PDF page 80 -->

ReadCheckingWorkflow.cs 
Продолжаю изучение — диспетчер, контроллеры и остальные файлы. 
Thought for 1 second 
Explored2 reads 
ReadCheckDispatcher.cs 
ReadAppDbContext.cs 
Ran commands1 
Thought for 1 second 
Thought for 6 seconds 
Thought for 1 second 
Thought for 1 second 
Thought for 4 seconds 
Thought for 1 second 
Thought for 1 second 
Explored15 reads 
Readapp.js 
ReadFormSetsController.cs 
ReadFormsController.cs 
ReadResultsController.cs 
ReadChecksController.cs 
ReadLegacyResultsTests.cs 
ReadTestApp.cs 
ReadQueueTests.cs 
ReadREADME.md 
ReadREADME.md 
ReadSubmissionsController.cs 
ReadGameFormsClient.cs 
ReadEntities.cs 
ReadPhotoVersionTests.cs 
ReadProgram.cs 
Ran commands1 
Thought for 11 seconds 


<!-- PDF page 81 -->

Explored1 read 
ReadREADME.md 
Ran commands1 
Thought for 1 second 
Ran commands1 
Thought for 4 seconds 
PostgreSQL 17 установлен, но кластер не инициализирован; .NET SDK отсутствует. Настраиваю 
окружение. 
Ran commands3 
Thought for 1 second 
Ran commands1 
Thought for 1 second 
Сервер PostgreSQL не установлен (только клиент). Проверяю sudo и ставлю сервер. 
Ran commands2 
Thought for 3 seconds 
Нет root-доступа. Скачаю standalone-бинарники PostgreSQL (без установки в систему). 
Ran commands3 
Thought for 3 seconds 
PostgreSQL работает. Переношу SDK за пределы workspace (чтобы не раздувать снапшот) и 
собираю проекты. 
Ran commands3 
Thought for 1 second 
4 теста CheckingService упали в baseline. Смотрю причины. 
Ran commands3 
Thought for 2 seconds 
Изолированно тест проходит — вероятно, нестабильность из-за медленного песочницы. Запускаю 
весь набор ещё раз с детализацией. 
Ran commands1 
Thought for 3 seconds 
Ran commands2 
Thought for 5 seconds 
Набор стабилен изолированно, но в полном прогоне нестабилен в песочнице. Зафиксирую точные 
сообщения об ошибках при полном прогоне (важно для честного отчёта). 
Ran commands3 


<!-- PDF page 82 -->

Thought for 1 minute and 43 seconds 
Окружение готово, baseline зафиксирован. Проверяю оставшиеся детали: конструкцию workflow в 
тестах, DTO и Program.cs сервисов. 
Ran commands1 
Thought for 1 minute and 54 seconds 
Полная картина ясна. Проверяю csproj-файлы перед началом правок. 
Ran commands1 
Thought for 3 seconds 
Приступаю к правкам. Приоритет 1: WorkflowService.cs — транзакции и блокировки для PrintSet, 
IssueSet, PrepareForm, PrintForm. 
Thought for 1 second 
Editproject/gameforms-service/GameFormsService/Services/WorkflowService.cs×4 
WorkflowService.csPLAIN 
Приоритет 2 + замечание 3.1: CheckingWorkflow.cs — расширение RepairLegacyPoints и 
безопасный Dispatch после commit. 
Thought for 2 seconds 
Editproject/checking-service/CheckingService/Services/CheckingWorkflow.cs×3 
CheckingWorkflow.csPLAIN 
Теперь заменяю пять вызовов dispatcher.Dispatch() после commit на безопасный вариант. 
Ran commands1 
Thought for 1 second 
Остались только CreateCheck и Escalate (не входят в замечание — не трогаю). Теперь Приоритет 
3.1: CheckDispatcher.cs — ограничение выборки очереди. 
Thought for 1 second 
Editproject/checking-service/CheckingService/Services/CheckDispatcher.cs 
CheckDispatcher.csPLAIN 
Проверяю сборку, затем правлю gameforms frontend (N+1 и анонимность печатного листа). 
Ran commands1 
Thought for 1 second 
Editproject/gameforms-service/frontend/app.js×2 
app.jsJS 
Теперь документация checking-service/README.md (замечание 3.2). 
Thought for 1 second 
Editproject/checking-service/README.md×3 


<!-- PDF page 83 -->

README.mdMD 
Регрессионные тесты П1 — новый partial-файл с конкурентными сценариями переходов. 
Wroteproject/gameforms-service/GameFormsService.Tests/FormSetTransitionTests.cs198 linesopen 
Thought for 14 seconds 
Замечаю ошибки в черновике тестов (индекс пути, тип id, двойной успех PrepareSet+PrepareForm 
— легальный исход). Исправляю файл. 
Wroteproject/gameforms-service/GameFormsService.Tests/FormSetTransitionTests.cs206 linesopen 
Thought for 3 seconds 
Добавляю регрессионный тест П2 в LegacyResultsTests.cs. 
Thought for 1 second 
Editproject/checking-service/CheckingService.Tests/LegacyResultsTests.cs 
LegacyResultsTests.csPLAIN 
Обновляю TestApp.Start (необязательный параметр URL «Листка») и добавляю интеграционный 
тест межсервисного контракта (замечание 3.3). 
Edited files2 
Thought for 17 seconds 
Добавляю параметр логирования в TestApp.Start и создаю бенчмарки (запуск вручную через 
BENCHMARKS=1, обычный dotnet test их не выполняет). 
Edited files2 
DispatchBenchmark.csPLAIN 
using System.Data; using System.Diagnostics; using CheckingService.Data; using 
CheckingService.Models; using CheckingService.Services; using 
Microsoft.Extensions.DependencyInjection; using Microsoft.Extensions.Logging; using Npgsql; using 
Xunit; namespace CheckingService.Tests; // Замер масштабирования диспетчера: Q работ в очереди, 
J доступных судей. // Запуск вручную: BENCHMARKS=1 dotnet test --filter DispatchBenchmark 
(методика и результаты — MEASUREMENTS.md). // Обычный прогон тестов замеры не выполняет. 
public class DispatchBenchmark { private static bool Enabled => 
Environment.GetEnvironmentVariable("BENCHMARKS") == "1"; private const int TaskId = 5; private const 
string SeedFormBase = "1000000"; /// <summary>Считает SQL-команды EF Core через стандартное 
логирование.</summary> private sealed class SqlCounter : ILoggerProvider { public long Commands; 
public ILogger CreateLogger(string categoryName) => new Inner(categoryName, this); public void 
Dispose() { } public void Reset() => Commands = 0; private sealed class Inner(string category, SqlCounter 
owner) : ILogger { public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null; 
public bool IsEnabled(LogLevel logLevel) => true; public void Log<TState>(LogLevel logLevel, EventId 
eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { if (category == 
"Microsoft.EntityFrameworkCore.Database.Command" && logLevel == LogLevel.Information) 
Interlocked.Increment(ref owner.Commands); } } } private static async Task SeedAsync(string 
connectionString, int judges, bool senior, int queue, bool escalated) { await using var db = new 
NpgsqlConnection(connectionString); await db.OpenAsync(); await using (var clean = new 
NpgsqlCommand("DELETE FROM \"CheckRequests\"; DELETE FROM \"Judges\";", db)) await 


<!-- PDF page 84 -->

clean.ExecuteNonQueryAsync(); var role = senior ? "SeniorJudge" : "Judge"; await using (var seedJudges 
= new NpgsqlCommand( "INSERT INTO \"Judges\" (\"Name\", \"Role\", \"IsAvailable\") " + "SELECT 
'judge-' || g, @role, true FROM generate_series(1, @judges) g", db)) { 
seedJudges.Parameters.AddWithValue("role", role); seedJudges.Parameters.AddWithValue("judges", 
judges); await seedJudges.ExecuteNonQueryAsync(); } // Каждая заявка требует уникального решения 
(индекс SubmissionId), поэтому решения также генерируются. await using (var seedQueue = new 
NpgsqlCommand(""" INSERT INTO "Submissions" 
("TeamId","GameName","GameId","FormId","TaskId","TaskPoints","TaskPointsCaptured","Answer","Task
Condition","CorrectAnswer","Status","CreatedAt") SELECT 'team-' || g, 'Игра', 1, 1000000 + g, 5, 7, true, 
'42', 'Условие', '42', 'AcceptedForChecking', now() FROM generate_series(1, @queue) g; INSERT INTO 
"CheckRequests" ("SubmissionId","JudgeId","Status","CreatedAt") SELECT s."Id", NULL, @status, now() 
FROM "Submissions" s WHERE s."FormId" >= 1000000 ORDER BY s."Id"; """, db)) { 
seedQueue.Parameters.AddWithValue("queue", queue); seedQueue.Parameters.AddWithValue("status", 
escalated ? "Escalated" : "Queued"); await seedQueue.ExecuteNonQueryAsync(); } } private static async 
Task<long> WaitingCountAsync(string connectionString) { await using var db = new 
NpgsqlConnection(connectionString); await db.OpenAsync(); await using var cmd = new 
NpgsqlCommand( "SELECT count(*) FROM \"CheckRequests\" WHERE \"Status\" = 'Queued' OR 
(\"Status\" = 'Escalated' AND \"JudgeId\" IS NULL)", db); return (long)(await cmd.ExecuteScalarAsync())!; 
} private static async Task CompleteAssignedAsync(string connectionString) { await using var db = new 
NpgsqlConnection(connectionString); await db.OpenAsync(); await using var cmd = new 
NpgsqlCommand( "UPDATE \"CheckRequests\" SET \"Status\" = 'Completed', \"JudgeId\" = NULL, 
\"CompletedAt\" = now() WHERE \"Status\" = 'Assigned'", db); await cmd.ExecuteNonQueryAsync(); } 
private static int P95(List<int> samples) { var sorted = samples.OrderBy(x => x).ToList(); return 
sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(0.95 * sorted.Count) - 1)]; } private static async Task 
RunConfig(TestApp app, SqlCounter counter, string label, int queue, int judges, bool escalated, int reps) { 
var connectionString = app.ConnectionString; var dispatchTimes = new List<int>(); long 
dispatchCommands = 0; int lastAssigned = 0; for (var rep = 0; rep < reps; rep++) { await 
SeedAsync(connectionString, judges, escalated, queue, escalated); counter.Reset(); var stopwatch = 
Stopwatch.StartNew(); using (var scope = app.Services.CreateScope()) await 
scope.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch(); stopwatch.Stop(); 
dispatchTimes.Add((int)stopwatch.Elapsed.TotalMilliseconds); dispatchCommands += 
counter.Commands; var assigned = queue - (int)await WaitingCountAsync(connectionString); 
Assert.Equal(Math.Min(queue, judges), assigned); // назначено ровно по числу свободных судей 
lastAssigned = assigned; } // Осушение очереди: назначаем, завершаем назначенное, повторяем до 
пустой очереди. await SeedAsync(connectionString, judges, escalated, queue, escalated); 
counter.Reset(); var drain = Stopwatch.StartNew(); var rounds = 0; long drainCommands; while (true) { 
using (var scope = app.Services.CreateScope()) await 
scope.ServiceProvider.GetRequiredService<ICheckDispatcher>().Dispatch(); rounds++; if (await 
WaitingCountAsync(connectionString) == 0) break; await CompleteAssignedAsync(connectionString); } 
drain.Stop(); drainCommands = counter.Commands; var drained = await 
WaitingCountAsync(connectionString); Assert.Equal(0, drained); Console.WriteLine($"DISPATCH-BENCH 
{label}; Q={queue}; J={judges}; escalated={escalated}"); Console.WriteLine($" p95 dispatch ({reps} reps): 
{P95(dispatchTimes)} ms; SQL за один dispatch (среднее): {dispatchCommands / (double)reps:F1}; 
HTTP: 0 (внутренний вызов)"); Console.WriteLine($" drain: {drain.Elapsed.TotalMilliseconds:F0} ms; 
rounds: {rounds}; SQL за drain: {drainCommands}; назначено в прогоне: {lastAssigned}"); } [Fact] public 
async Task Dispatch_Measurements() { if (!Enabled) return; // обычный прогон тестов не тратит время 
на замеры var configs = new[] { (Queue: 100, Judges: 1), (Queue: 1000, Judges: 1), (Queue: 1000, 
Judges: 5), (Queue: 1000, Judges: 20), (Queue: 2500, Judges: 1), (Queue: 2500, Judges: 5), (Queue: 2500, 
Judges: 20) }; await using var app = await TestApp.CreateDatabase(); var counter = new SqlCounter(); 
app.Start(configureLogging: b => b.AddProvider(counter)); foreach (var (queue, judges) in configs) await 


<!-- PDF page 85 -->

RunConfig(app, counter, "queued", queue, judges, escalated: false, reps: 7); await RunConfig(app, 
counter, "escalated", 1000, 5, escalated: true, reps: 7); } }  
Open 
TestApp.csPLAIN 
Thought for 8 seconds 
Исправляю бенчмарк диспетчера (очистка Submissions между прогонами, лишние using). 
Ran commands1 
Wroteproject/gameforms-service/GameFormsService.Tests/FrontendLoadBenchmark.cs164 linesopen 
Thought for 7 seconds 
Переписываю бенчмарк фронтенда: исправляю out в async-методе, добавляю повторы для p95 и 
проверку фактического числа HTTP-запросов. 
Wroteproject/gameforms-service/GameFormsService.Tests/FrontendLoadBenchmark.cs169 linesopen 
FrontendLoadBenchmark.csPLAIN 
using System.Diagnostics; using System.Net.Http.Json; using Microsoft.AspNetCore.Hosting; using 
Microsoft.AspNetCore.Mvc.Testing; using Microsoft.Extensions.Logging; using Npgsql; using Xunit; 
namespace GameFormsService.Tests; // Замер масштабирования загрузки данных фронтендом 
«Листка»: S комплектов. // Сравниваются два рецепта того же refresh(): прежний (3 запроса, затем 
GET /api/formsets/{id} для // каждого комплекта) и новый (4 запроса: /games, /tasks, /formsets, 
/forms). Запуск вручную: // BENCHMARKS=1 dotnet test --filter FrontendLoadBenchmark (методика и 
результаты — MEASUREMENTS.md). public class FrontendLoadBenchmark { private static bool Enabled 
=> Environment.GetEnvironmentVariable("BENCHMARKS") == "1"; private const int Reps = 7; /// 
<summary>Считает SQL-команды EF Core через стандартное логирование.</summary> private 
sealed class SqlCounter : ILoggerProvider { public long Commands; public ILogger CreateLogger(string 
categoryName) => new Inner(categoryName, this); public void Dispose() { } public void Reset() => 
Commands = 0; private sealed class Inner(string category, SqlCounter owner) : ILogger { public 
IDisposable? BeginScope<TState>(TState state) where TState : notnull => null; public bool 
IsEnabled(LogLevel logLevel) => true; public void Log<TState>(LogLevel logLevel, EventId eventId, TState 
state, Exception? exception, Func<TState, Exception?, string> formatter) { if (category == 
"Microsoft.EntityFrameworkCore.Database.Command" && logLevel == LogLevel.Information) 
Interlocked.Increment(ref owner.Commands); } } } /// <summary>HttpClient-обработчик, считающий 
фактические HTTP-запросы к приложению.</summary> private sealed class CountingHandler : 
DelegatingHandler { public long Requests; protected override Task<HttpResponseMessage> 
SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) { 
Interlocked.Increment(ref Requests); return base.SendAsync(request, cancellationToken); } } private 
sealed class BenchApp : IAsyncDisposable { private static readonly string Server = 
Environment.GetEnvironmentVariable("TEST_POSTGRES") ?? 
"Host=127.0.0.1;Port=5432;Username=postgres;Password=postgres"; private readonly string database = 
$"gameforms_bench_{Guid.NewGuid():N}"; private WebApplicationFactory<Program>? factory; public 
SqlCounter Counter { get; } = new(); public CountingHandler Handler { get; private set; } = null!; public 
async Task<HttpClient> StartAsync() { await using (var admin = new NpgsqlConnection(Server)) { await 
admin.OpenAsync(); await using var create = new NpgsqlCommand($"CREATE DATABASE 
\"{database}\"", admin); await create.ExecuteNonQueryAsync(); } var connectionString = new 
NpgsqlConnectionStringBuilder(Server) { Database = database, Pooling = false }.ConnectionString; 
Environment.SetEnvironmentVariable("ConnectionStrings__Default", connectionString); factory = new 


<!-- PDF page 86 -->

WebApplicationFactory<Program>().WithWebHostBuilder(b => b.ConfigureLogging(logging => 
logging.AddProvider(Counter))); Handler = new CountingHandler { InnerHandler = 
factory.Server.CreateHandler() }; return new HttpClient(Handler) { BaseAddress = new 
Uri("http://localhost/") }; } public async ValueTask DisposeAsync() { factory?.Dispose(); 
NpgsqlConnection.ClearAllPools(); await using var admin = new NpgsqlConnection(Server); await 
admin.OpenAsync(); await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS 
\"{database}\" WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync(); } } private static int 
P95(List<int> samples) { var sorted = samples.OrderBy(x => x).ToList(); return 
sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(0.95 * sorted.Count) - 1)]; } /// 
<summary>Замеряет refresh: один прогрев вне статистики, затем Reps измерений времени и 
SQL.</summary> private static async Task<(List<int> Times, List<long> Sql)> Measure(Func<Task> 
refresh, SqlCounter counter) { var times = new List<int>(); var sql = new List<long>(); await refresh(); // 
прогрев for (var rep = 0; rep < Reps; rep++) { counter.Reset(); var stopwatch = Stopwatch.StartNew(); 
await refresh(); stopwatch.Stop(); times.Add((int)stopwatch.Elapsed.TotalMilliseconds); 
sql.Add(counter.Commands); } return (times, sql); } private static async Task RunConfig(int sets) { await 
using var app = new BenchApp(); var client = await app.StartAsync(); await SeedAsync(client, sets); // 
Прежний рецепт refresh(): 3 запроса (games, tasks, formsets), затем GET /api/formsets/{id} для 
каждого комплекта. var beforeRequestsStart = app.Handler.Requests; var before = await Measure(async 
() => { await Task.WhenAll(client.GetAsync("/api/games"), client.GetAsync("/api/tasks"), 
client.GetAsync("/api/formsets")); await Task.WhenAll(Enumerable.Range(1, sets).Select(i => 
client.GetAsync($"/api/formsets/{i}"))); }, app.Counter); var beforeRequests = app.Handler.Requests - 
beforeRequestsStart; Assert.Equal((long)sets + 3, beforeRequests / (Reps + 1)); // Новый рецепт 
refresh(): те же данные за 4 запроса (/games, /tasks, /formsets, /forms). var afterRequestsStart = 
app.Handler.Requests; var after = await Measure(async () => { await 
Task.WhenAll(client.GetAsync("/api/games"), client.GetAsync("/api/tasks"), 
client.GetAsync("/api/formsets"), client.GetAsync("/api/forms")); }, app.Counter); var afterRequests = 
app.Handler.Requests - afterRequestsStart; Assert.Equal(4, (int)(afterRequests / (Reps + 1))); 
Console.WriteLine($"FRONTEND-BENCH S={sets}: before: p95 {P95(before.Times)} ms, HTTP {sets + 3}, 
SQL на refresh (среднее) {before.Sql.Average():F1}; " + $"after: p95 {P95(after.Times)} ms, HTTP 4, SQL 
на refresh (среднее) {after.Sql.Average():F1}"); } private static async Task SeedAsync(HttpClient client, int 
sets) { var game = await client.PostAsJsonAsync("/api/games", new { name = "Игра", description = "" }); 
var gameId = (await 
game.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetInt32(); 
await client.PostAsJsonAsync($"/api/games/{gameId}/publish", new { }); var task = await 
client.PostAsJsonAsync("/api/tasks", new { gameId, title = "T1", condition = "Условие", correctAnswer = 
"42", points = 7 }); var taskId = (await 
task.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetInt32(); await 
client.PostAsJsonAsync($"/api/tasks/{taskId}/publish", new { }); var setsResponse = await 
client.PostAsJsonAsync("/api/formsets/generate", new { gameId, teamIds = Enumerable.Range(1, 
sets).Select(i => $"team-{i}").ToArray() }); Assert.True(setsResponse.IsSuccessStatusCode, await 
setsResponse.Content.ReadAsStringAsync()); var setIds = (await 
setsResponse.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()) 
.EnumerateArray().Select(x => x.GetProperty("id").GetInt32()).ToArray(); foreach (var setId in setIds) { var 
form = await client.PostAsJsonAsync("/api/forms", new { formSetId = setId, taskId }); 
Assert.True(form.IsSuccessStatusCode, await form.Content.ReadAsStringAsync()); } } [Fact] public async 
Task FrontendRefresh_Measurements() { if (!Enabled) return; // обычный прогон тестов не тратит 
время на замеры foreach (var sets in new[] { 50, 100, 200 }) await RunConfig(sets); } }  
Open 
Thought for 1 second 


<!-- PDF page 87 -->

Теперь минимальный CI (замечание 3.5) — один workflow с запуском существующих тестов. 
Wroteproject/.github/workflows/tests.yml38 linesopen 
tests.ymlYAML 
# Минимальный запуск существующих тестов (PostgreSQL для интеграционных тестов поднимается 
сервис-контейнером). name: tests on: push: pull_request: jobs: tests: runs-on: ubuntu-latest services: 
postgres: image: postgres:16 env: POSTGRES_USER: postgres POSTGRES_PASSWORD: postgres ports: - 
5432:5432 options: >- --health-cmd "pg_isready -U postgres" --health-interval 5s --health-timeout 3s --
health-retries 15 steps: - uses: actions/checkout@v4 - uses: actions/setup-dotnet@v4 with: dotnet-
version: 8.0.x - uses: actions/setup-node@v4 with: node-version: 20 - name: GameFormsService tests 
run: dotnet test gameforms-service/GameFormsService.Tests - name: CheckingService tests run: dotnet 
test checking-service/CheckingService.Tests - name: Frontend JS tests run: node --test checking-
service/frontend/tests/  
Open 
Ran commands1 
Thought for 1 second 
Edited files2 
GameFormsContractTests.csPLAIN 
FormSetConcurrencyTests.csPLAIN 
Ran commands1 
Thought for 4 seconds 
Ran commands1 
Thought for 1 second 
Сборка чистая. Запускаю тесты GameFormsService (включая новые конкурентные переходы) на 
PostgreSQL. 
Ran commands1 
Thought for 3 seconds 
Похоже, сервер PostgreSQL упал во время тестов. Проверяю. 
Ran commands1 
Thought for 8 seconds 
Сервер жив, а ошибка сериализации в логе — ожидаемый 40001. Смотрю реальные сообщения об 
ошибках тестов. 
Ran commands1 
Thought for 20 seconds 
500 вместо 409 — исключение не перехватилось middleware. Добавлю тело ответа в диагностику 
теста и посмотрю исключение. 
Editproject/gameforms-service/GameFormsService.Tests/FormSetTransitionTests.cs 


<!-- PDF page 88 -->

FormSetTransitionTests.csPLAIN 
Ran commands3 
Thought for 23 seconds 
Ясно: EF Core оборачивает 40001 (Serializable + FOR UPDATE) в InvalidOperationException, и 
middleware его не распознаёт. Минимальное исправление — научить существующий middleware 
распознавать обёрнутые конфликты PostgreSQL. 
Editproject/gameforms-service/GameFormsService/Program.cs 
Program.csPLAIN 
Ran commands1 
Thought for 2 seconds 
Опять падения, включая ранее стабильный тест — похоже на проблемы соединений. Собираю 
полный лог. 
Ran commands2 
Thought for 2 seconds 
Все 10 прошли за 17 секунд. Прогон ещё дважды для оценки стабильности. 
Ran commands1 
Thought for 1 second 
GameForms: 10/10 стабильно. Запускаю полный набор CheckingService с новыми тестами. 
Ran commands1 
Thought for 2 seconds 
Ran commands1 
Thought for 2 seconds 
22/22. Теперь проверка синтаксиса JS и запуск JS-тестов. 
Ran commands1 
Теперь замеры. Сначала «после» (текущий код с LIMIT), затем временно восстановлю исходный 
диспетчер для «до». 
Ran commands1 
Stopped 
1h 18m 17s | 1 hour ago 
 
Проверь работу над замечаниями: 
text 
Требуется доработка. Проверил оба сервиса на коммите a702d056, база PR 51f63a3. Сквозной 
сценарий от выдачи формы до результата проходит. Остались ошибки в подтверждении фото, 


<!-- PDF page 89 -->

чтении старых результатов и целостности комплекта при параллельной работе. Отдельно отмечен 
риск восстановления очереди после сбоя. 
 
Границы сервисов и взаимодействие 
Сервис Ответственность и данные 
API и зависимости 
Проверенные сценарии 
«Листок» 
Владеет играми, задачами, комплектами и выданными формами. Пишет в свою 
PostgreSQL. 
/api/games, /api/tasks, /api/formsets, /api/forms. Справочник выданных форм и 
параметры задачи доступны «Вердикту» по HTTP. 
Публикация → назначение задач → 
подготовка → печать → выдача. 
«Вердикт» 
Владеет решениями, фото, очередью, назначениями и результатами. Своя 
PostgreSQL и отдельное файловое хранилище. 
/api/submissions, /api/checks, /api/judges, 
/api/results. При приёме читает выданную форму и задачу, затем хранит снимок условия, эталона и 
стоимости. 
Приём → подтверждение фото → назначение → вердикт. Отказ, перевод старшему 
и явная недоступность судьи. 
Граница проходит по двум самостоятельным процессам. У каждого сервиса свой владелец данных, 
зависимости между БД отсутствуют. Синхронная сверка формы перед приёмом решения 
оправдана. Два последовательных HTTP-чтения можно свести к одному, если чтения станут узким 
местом. Списки команд в демонстрации задаются вручную. Выбор роли в UI демонстрационный. 
Для реального турнира потребуется серверное разграничение доступа к эталонам, работам и 
оценкам. Если в задании обязательна анонимность жюри, отдельно проверьте её на самом 
изображении. Поле TeamId из представления жюри убрано, но печатный лист содержит имя 
команды. 
 
Результаты повторной проверки 
Сценарий 
Уровень и утверждение 
Результат 
Выдача и приём 
HTTP обоих сервисов + PostgreSQL. Созданы 52 решения из выданных форм. 
Повтор той же формы отклонён, два самых старых решения доступны на второй странице.
 
Прошло 
Снятие публикации и назначение задачи 
PostgreSQL + конкурентный HTTP. В каждой из 12 пар 
ровно одна операция успешна. 
Прошло 
Фото 
HTTP отклоняет устаревшую версию с 409. Отдельная проверка функции UI с имитацией 
DOM выявила расхождение между показанным фото и отправляемой версией. 
Есть замечание 
Жюри и баллы HTTP + PostgreSQL. Отказ переводит работу старшему, отключение судьи 
освобождает назначение. Все 12 параллельных завершений вернули 200 и сохранили 12 
результатов. За зачёт начислено 7, за незачёт 0, повторное завершение вернуло 409. 
Прошло 
Отказ соседнего сервиса 
В тестовой БД смоделирована запись без сохранённой стоимости. 
При остановленном «Листке» отдельный современный результат доступен, общий список и 
отдельный старый результат возвращают 502. 
Есть замечание 
Оба backend-проекта собраны и запущены в изоляции на .NET 8.0.34 и PostgreSQL 16.15. 
Проверены синтаксис обоих JS-файлов и конфигурация Compose. Полный Compose и сквозной 
браузерный сценарий не запускались. Автоматических тестов в дереве PR и проверок CI для 
данного SHA не обнаружено. Добавьте воспроизводимые регрессии для фото, переходов 


<!-- PDF page 90 -->

состояния комплекта, отказа между фиксацией данных и назначением и чтения старых записей. 
Для конкурентных тестов используйте PostgreSQL и проверяйте итоговые строки, статусы HTTP и 
число результатов. 
 
SOLID 
S — нарушение подтверждено. Изменение политики восстановления исторических баллов требует 
менять HTTP-контроллер результатов, потому что он сам восстанавливает снимки, вызывает 
соседний сервис и обновляет БД при чтении. Вынесите восстановление из пути чтения. 
O — риск при добавлении роли или нового режима очереди. Правила выбора судьи по роли и 
занятости есть в workflow ручного назначения и в автоматическом диспетчере. При таком 
изменении потребуются согласованные правки в обоих местах. Проверьте это общими тестами 
политики назначения. 
L — нарушений в проверенной области не выявлено. Проверен действующий HTTP-адаптер. 
Контрактных тестов, подтверждающих поведение заменяемых реализаций при сбоях и 
отсутствующих данных, нет. 
I — нарушений в проверенной области не выявлено. Клиент форм и диспетчер дают узкие 
интерфейсы. Возврат физического пути из хранилища относится к следующему замечанию. 
D — нарушение на границе выдачи фото сохраняется частично. Запись файла и декодирование 
вынесены, однако ExistingPath возвращает физический путь, а контроллер вызывает PhysicalFile. 
Переход к объектному хранилищу затронет и адаптер, и выдачу фото. Контракт чтения с 
содержимым и типом файла позволит оставить политику выдачи прежней. 
Масштабирование 
При каждом назначении диспетчер целиком читает очередь длиной Q и список доступных судей 
длиной J. При очереди без свободных судей внутренний перебор даёт до Q×J проверок 
кандидатов за проход. На странице «Листка» S комплектов порождают S дополнительных HTTP-
запросов при обновлении. Это оценки по коду. Измерьте p95, число SQL/HTTP-вызовов и время 
осушения очереди на нескольких значениях Q, J и S. По результатам ограничьте выборку 
диспетчера числом свободных судей и загрузку комплектов размером страницы. На нескольких 
узлах локальный том требует общей схемы хранения фото. Перед добавлением реплик вынесите 
миграции в отдельный шаг. Диспетчер, загрузка комплектов. 
 
Сопоставление с Sapientum 
Сценарий 
Sapientum на d4fdbae3 
Сдача 
Идентификация листа Сохранённый код листа и QR при печати. 
Печатный FormId и ручная 
сверка допустимы в учебном сценарии. Предпросмотр должен быть привязан к подтверждаемой 
версии. 
Приём и оценка 
Хранение фото и задания отделено от фоновой обработки и решения жюри. 
В проектных требованиях предусмотрены восстановление и идемпотентность. 
Подтверждение 
создаёт запись очереди в одной транзакции. Результат выставляет жюри. После сбоя между 
фиксацией и назначением нужен самостоятельный повтор обработки. 
Источники сравнения: AnswerSheetPrintPdfService.cs и docs/2026-11-08-answer-sheets-and-
spectator-scale.md. 


<!-- PDF page 91 -->

 
Инструкции для ИИ 
Обязательный материал приложен. В PDF есть исходные постановки с бизнес-правилами, 
раздельными БД и контрактами, а также задания на исправления по предыдущему отзыву и 
интеграцию. В постановке исправлений перечислены конкурентные сценарии и есть требование 
сообщать фактически выполненные проверки. Для следующего прохода зафиксируйте единый 
актуальный сценарий передачи формы и проверяемые результаты при сбое, на старых данных и 
при нескольких вкладках участника. В поздней части истории описан вариант, при котором первый 
сервис отправляет заполненную работу. В итоговом коде второй сервис принимает решение и сам 
сверяет форму. Укажите, какой контракт был принят и какими проверками это подтверждено. 
Промты.pdf. 
 
checking-service/frontend/app.js 
  form.elements.submissionId.value = id; 
  // Подтверждается ровно та версия файла, которую вернул сервер в списке решений. 
  form.elements.photoVersion.value = sub?.photoPath || ''; 
  const preview = state.previews[id]; 
@etyumentcev 
etyumentcev 
3 days ago 
[P1] Подтверждается версия фото, отличная от предпросмотра. Версия берётся из свежей записи 
на сервере, а картинка из локального кэша по ID решения. После замены фото в другой вкладке и 
обновления списка этот диалог показывает фото A и отправляет текущую версию B. Сервер 
принимает B, поскольку версия актуальна. Расхождение подтверждено вызовом функции с 
имитацией DOM. Загружайте предпросмотр по тому же идентификатору версии, который уходит 
при подтверждении, и блокируйте подтверждение до показа этой версии. Регрессия должна 
проверить две вкладки и открытие диалога после перезагрузки страницы. 
 
@Mikhail-Gavrilichev Reply... 
checking-service/CheckingService/Controllers/ResultsController.cs 
    { 
        var results = await db.CheckResults.Include(x => x.CheckRequest).ThenInclude(x => x.Submission) 
            .OrderByDescending(x => x.Id).ToListAsync(); 
        await RepairLegacyPoints(results); 
@etyumentcev 
etyumentcev 
3 days ago 


<!-- PDF page 92 -->

[P1] Старая запись делает недоступным весь список результатов при отказе «Листка». 
Подтверждено на PostgreSQL со смоделированной старой записью. При остановленном «Листке» 
список возвращает 502, хотя современную запись можно получить отдельно. Кроме того, GET 
сохраняет изменения в уже опубликованных баллах по текущей цене задачи. Чтение должно 
возвращать сохранённый результат. Вынесите восстановление в явную, повторяемую операцию с 
определённым источником исторической цены. Проверьте чтение смешанного набора при 
отключённом соседнем сервисе и отсутствие изменений в БД после GET. 
 
@Mikhail-Gavrilichev Reply... 
gameforms-service/GameFormsService/Services/WorkflowService.cs 
    { 
        await using var transaction = await 
db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted); 
        var task = await LockTask(request.TaskId) ?? throw Missing("Задача"); 
        var set = await db.FormSets.FindAsync(request.FormSetId) ?? throw Missing("Набор форм"); 
@etyumentcev 
etyumentcev 
3 days ago 
[P1] Добавление формы может пересечься с подготовкой комплекта. Здесь блокируется задача, но 
состояние комплекта читается без общей блокировки с PrepareSet. Если CreateForm прочитал 
Created, а PrepareSet до вставки новой формы подготовил уже существующие формы и комплект, 
оба запроса могут завершиться успешно. В Prepared-комплекте останется Created-форма, а PrintSet 
откажет в печати. Это вывод по коду. Согласуйте проверку статуса и переходы через общую 
блокировку строки комплекта или проверку версии. Добавьте конкурентный тест на PostgreSQL с 
начальным комплектом, в котором уже есть одна форма. 
 
@Mikhail-Gavrilichev Reply... 
checking-service/CheckingService/Services/CheckingWorkflow.cs 
            await db.SaveChangesAsync(); 
            await tx.CommitAsync(); 
        } 
        await dispatcher.Dispatch(); 
@etyumentcev 
etyumentcev 
3 days ago 
[P2] Зафиксированная очередь может ждать постороннего запроса после сбоя. Подтверждение 
фото сохраняет заявку и затем запускает диспетчер. Если процесс остановится после commit или 
диспетчер исчерпает повторы, старт приложения сам очередь не подхватывает. Повтор 


<!-- PDF page 93 -->

подтверждения вернёт 409, так как фото уже принято. Эта ветка прослежена по коду. Сохраните 
раздельные транзакции и добавьте независимый способ возобновить назначение. Проверьте 
перезапуск в точке после commit при наличии свободного судьи. 
https://github.com/Mikhail-Gavrilichev/Microservices-architecture-Sem-7-Copy 
Thought for 1 second 
Ran commands2 
Thought for 1 second 
Ran commands2 
Thought for 2 seconds 
Ran commands2 
Thought for 1 second 
Ran commands2 
Thought for 2 seconds 
Ran commands2 
Thought for 2 seconds 
Ran commands3 
Thought for 1 second 
Ran commands3 
Thought for 1 second 
Ran commands2 
Thought for 1 second 
Ran commands2 
Thought for 1 second 
Ran commands1 
Thought for 2 seconds 
Thought for 1 second 
Thought for 2 seconds 
Thought for 1 second 
Thought for 1 second 
Thought for 18 seconds 
Thought for 26 seconds 
Explored30 reads 
ReadLegacyResultsTests.cs 


<!-- PDF page 94 -->

ReadPhotoVersionTests.cs 
ReadQueueTests.cs 
ReadTestApp.cs 
Readvalidate-dialog.test.js 
ReadFormSetConcurrencyTests.cs 
ReadCheckingWorkflow.cs 
ReadCheckDispatcher.cs 
ReadWorkflowService.cs 
ReadPhotoStorage.cs 
ReadGameFormsClient.cs 
Readdocker-compose.yml 
ReadFormSetsController.cs 
ReadFormsController.cs 
Readapp.js 
Readnginx.conf 
Readindex.html 
ReadSubmissionsController.cs 
ReadAppDbContext.cs 
Readapp.js 
Readapp.js 
ReadProgram.cs 
ReadREADME.md 
ReadREADME.md 
ReadProgram.cs 
ReadAppDbContext.cs 
ReadEntities.cs 
ReadEntities.cs 
ReadPROJECT_OVERVIEW.md 
ReadREADME.md 
Ran commands1 
Thought for 5 seconds 
Ran commands2 


<!-- PDF page 95 -->

Thought for 1 second 
Ran commands1 
Thought for 5 seconds 
Ran commands3 
Thought for 1 second 
Ran commands1 
Thought for 4 seconds 
Ran commands1 
Thought for 3 seconds 
Ran commands2 
Thought for 1 second 
Ran commands1 
Thought for 1 second 
Ran commands1 
Thought for 15 seconds 
Проверил доработку в репозитории Microservices-architecture-Sem-7-Copy на коммите 56c3f997 в 
сравнении с ревьюированным коммитом a702d056 (база PR 51f63a3, дельта — 20 файлов, +1042 / -
50). 
Краткий вердикт 
Почти готово, но требуется небольшая доработка по переходам состояний комплекта/формы 
([P1]) и незавершённым старым работам (крайний случай [P2/P3]), плюс не закрыт блок 
масштабирования/замеров. 
• 
Исправлены полностью: 
• 
[P1] привязка предпросмотра фото к подтверждаемой версии (2 вкладки и 
перезагрузка страницы); 
• 
[P1] чтение старых и смешанных результатов при остановленном «Листке» без 
записи в БД при GET + явное идемпотентное восстановление POST 
/api/results/legacy-points; 
• 
[P2] самостоятельное возобновление очереди после сбоя между commit и 
Dispatch() при рестарте и по таймеру (QueueRecoveryService); 
• 
SOLID по пунктам S, O (общие тесты политики назначения) и D (отказ от PhysicalFile 
и физического пути в IPhotoStorage); 
• 
в корневом README.md явно зафиксирован принятый контракт передачи формы. 
• 
Остались проблемы / недоработки: 


<!-- PDF page 96 -->

1. 
[P1] Частичное исправление конкурентности комплекта в WorkflowService.cs: блокировка 
LockFormSet добавлена только в CreateForm и PrepareSet, но не добавлена в PrintSet, IssueSet, 
PrepareForm, PrintForm. На живой PostgreSQL 16 воспроизведены: 
• 
двойной 200 OK при параллельном PrintSet (9/12 пар) и PrepareForm (9/12 
пар); 
• 
откат статуса уже выданного комплекта назад из Issued в Printed (1/30 
прогонов при конкурентных PrintSet + IssueSet), из-за чего выданный 
комплект пропадает из /api/forms/issued и допускает повторную выдачу. 
2. 
Крайний случай старых записей в CheckingWorkflow.Complete: POST /api/results/legacy-
points чинит только уже завершённые результаты (EXISTS CheckResults). Если в БД осталось старое 
незавершённое решение (TaskPointsCaptured = false, статус Accepted), при остановленном «Листке» 
его завершение (POST /api/checks/{id}/complete) по-прежнему падает с 502, а при работающем — 
берёт текущую, а не историческую цену задачи. 
3. 
Блок «Масштабирование» не выполнялся: выборка очереди в CheckDispatcher не 
ограничена числом свободных судей, N+1 запросов комплектов (GET /api/formsets/{id}) во 
фронтенде «Листка» сохраняется, замеры p95 / SQL / HTTP на сетке Q, J, S отсутствуют. 
 
Фактически выполненные проверки в этой среде 
Проверки выполнены вживую на .NET SDK 8.0.428 (runtime .NET 8.0.34), PostgreSQL 16.16 и Node.js 
v20.20.2: 
Проверка 
Уровень 
Результат 
dotnet test gameforms-
service/GameFormsService.Tests 
HTTP 
(WebApplicationFactory) + 
PostgreSQL 16.16 
Прошло (2/2): удержание FOR UPDATE с 
ожиданием 2 транзакций в pg_stat_activity 
параллельных раундов CreateForm + 
PrepareSet с последующей печатью 
dotnet test checking-
service/CheckingService.Tests 
HTTP 
(WebApplicationFactory) + 
PostgreSQL 16.16 
Прошло (19/19): PhotoVersionTests (1), 
LegacyResultsTests (2), QueueRecoveryTests (
AssignmentPolicyTests (14) 
node --test checking-
service/frontend/tests/validate-
dialog.test.js и node --check обоих 
app.js 
vm + имитация DOM и 
fetch, проверка синтаксиса 
JS 
Прошло (3/3): две вкладки, перезагрузка 
страницы, блокировка кнопки при ошибке 
загрузки 
Сквозной прогон двух отдельных 
процессов (GameFormsService + 
CheckingService) 
Реальные HTTP-процессы + 
2 отдельные БД PostgreSQL 
16.16 
Прошло: 52 выданные формы → 52 решен
повтор формы — 409, на page=2&pageSize=
— 2 старейших решения; UnpublishTask vs 
CreateForm — 12/12 пар ровно с одним 
победителем; 12 параллельных complete —
12×200, сумма баллов верна, повтор — 409
Дополнительная проверка 
переходов комплекта и старых 
незавершённых работ 
Реальные HTTP-процессы + 
PostgreSQL 16.16 
Выявлены замечания (см. пп. 3 и 2 ниже) 


<!-- PDF page 97 -->

(Полный Docker Compose и реальный браузер не запускались; проверены docker-compose.yml и 
nginx.conf. CI workflows в репозитории отсутствуют.) 
 
Детальный разбор по пунктам ревью 
1. [P1] checking-service/frontend/app.js — версия фото и предпросмотр 
• 
Статус: Исправлено. 
• 
Что изменилось: 
• 
В backend добавлен GET /api/submissions/{id}/photo?version=… 
(SubmissionsController.PhotoPreview → CheckingWorkflow.PhotoForSubmission), 
который сверяет version с текущим submission.PhotoPath и возвращает 409 при 
пустой или устаревшей версии. 
• 
В checking-service/frontend/app.js локальный кэш миниатюр списка переведён с 
submission.id на photoPath (state.previews[updated.photoPath]). 
• 
openValidateDialog(id) больше не обращается к state.previews: кнопка 
«Подтвердить» (confirmButton.disabled = true) и form.dataset.shownVersion = '' 
заблокированы до срабатывания load на <img 
src="/api/submissions/${id}/photo?version=…">. При error (например, 409 после 
замены фото во второй вкладке) кнопка остаётся заблокированной; дублирующая 
проверка добавлена и в обработчик submit формы #validateForm. 
• 
Мелкая неточность в документации: корневой README.md обновлён, но в checking-
service/README.md (строка 104 и таблица API) осталось старое описание про 
«предпросмотр файла, загруженного в текущем браузере» и не указан маршрут GET 
/api/submissions/{id}/photo?version=…. 
 
2. [P1] ResultsController.cs — чтение старых результатов при отказе «Листка» и запись при GET 
• 
Статус: Исправлено на пути чтения и для завершённых результатов (с небольшим 
крайним случаем в Complete). 
• 
Что изменилось: 
• 
Из ResultsController полностью удалён RepairLegacyPoints: GET /api/results и GET 
/api/results/{id} выполняют только AsNoTracking()-чтение без вызова «Листка» и без 
SaveChangesAsync(). 
• 
Добавлен явный идемпотентный маршрут POST /api/results/legacy-points ({ taskId, 
points }), вызывающий CheckingWorkflow.RepairLegacyPoints: историческая 
стоимость передаётся организатором явно, строки Submissions с NOT 
"TaskPointsCaptured" блокируются FOR UPDATE в транзакции ReadCommitted. 
Повторный вызов (даже с другой ценой) возвращает repaired = 0 и не меняет БД. 
• 
Что стоит дочистить: 
• 
В RepairLegacyPoints стоит условие AND EXISTS (SELECT 1 FROM "CheckRequests" c 
JOIN "CheckResults" r ...), а в CheckingWorkflow.Complete (строки 393–397) осталась 


<!-- PDF page 98 -->

ветка if (!submission.TaskPointsCaptured) submission.TaskPoints = await 
TaskPointsForTask(submission.TaskId);. 
• 
Проверено на PostgreSQL при остановленном «Листке»: если старое решение 
(TaskPointsCaptured = false) было принято в очередь до обновления, но ещё не 
завершено жюри, POST /api/results/legacy-points его не трогает, а POST 
/api/checks/{id}/complete падает с 502 (при работающем «Листке» — берёт текущую 
цену вместо исторической внутри транзакции). Если позволить RepairLegacyPoints 
обновлять также незавершённые Submissions с NOT "TaskPointsCaptured", этот хвост 
полностью закроется. 
• 
В checking-service/README.md (строка 148) осталась устаревшая фраза «получают 
цену из сервиса форм при завершении или первом чтении результатов». 
 
3. [P1] WorkflowService.cs — целостность комплекта и переходы его состояния при параллельной 
работе 
• 
Статус: Исправлена только пара CreateForm ↔ PrepareSet; остальные переходы 
комплекта/формы требуют той же блокировки. 
• 
Что сделано хорошо: 
• 
Введён LockFormSet(id) (SELECT * FROM "FormSets" WHERE "Id" = {id} FOR UPDATE), 
применён в CreateForm и PrepareSet внутри транзакции ReadCommitted. Порядок 
блокировок (LockTask → LockFormSet) не создаёт дедлоков с UnpublishTask и 
PrepareSet. Тест FormSetConcurrencyTests написан качественно (через реальное 
ожидание блокировки в pg_stat_activity, без sleep). 
• 
Что осталось несогласованным (gameforms-
service/GameFormsService/Services/WorkflowService.cs, строки 159–222): 
• 
PrintSet, PrepareForm и PrintForm выполняются без транзакции, без LockFormSet и 
без проверки версии, а IssueSet выполняется в Serializable без LockFormSet (в 
PostgreSQL READ COMMITTED-транзакция PrintSet не вызывает SSI-конфликта 40001 
у Serializable-транзакции IssueSet, если прочитала строку раньше). 
• 
Фактически воспроизведено по HTTP + PostgreSQL 16: 
1. Параллельный POST /api/formsets/{id}/print × 2: в 9 из 12 пар оба запроса 
вернули 200 OK. 
2. Параллельный POST /api/forms/{id}/prepare × 2: в 9 из 12 пар оба запроса 
вернули 200 OK. 
3. Конкурентные PrintSet + IssueSet: в 1 из 30 прогонов (без искусственных 
блокировок) после успешного IssueSet (200 OK, статус Issued) 
завершившийся следом параллельный PrintSet выполнил UPDATE 
"FormSets" SET "Status" = 'Printed' WHERE "Id" = @p0 и откатил статус 
выданного комплекта обратно в Printed. Аналогично параллельный 
PrepareForm может откатить уже напечатанную форму из Printed обратно в 
Prepared. 


<!-- PDF page 99 -->

• 
Рекомендация: обернуть PrintSet, IssueSet, PrepareForm и PrintForm в транзакцию с 
LockFormSet(setId) перед проверкой статусов и добавить на переходы PrepareSet → 
PrintSet → IssueSet конкурентный тест на PostgreSQL. 
 
4. [P2] CheckingWorkflow.cs / CheckDispatcher.cs — возобновление очереди после сбоя 
• 
Статус: Исправлено. 
• 
Что изменилось: 
• 
Раздельные транзакции подтверждения фото и назначения сохранены. 
• 
Добавлена фоновая служба QueueRecoveryService : BackgroundService 
(CheckDispatcher.cs, регистрация в Program.cs), которая вызывает 
ICheckDispatcher.Dispatch() сразу при старте процесса (после 
Database.MigrateAsync(), так как миграции выполняются до app.Run()) и далее 
каждые QueueRecoveryIntervalSeconds секунд (по умолчанию 30). 
• 
Оба сценария (подхват после рестарта без входящих HTTP-запросов и 
периодический подхват в живом процессе) подтверждены тестами 
QueueRecoveryTests на PostgreSQL. 
• 
Небольшой совет (не блокер): в ValidatePhoto, Complete, Decline, CreateJudge, 
SetJudgeAvailability вызов await dispatcher.Dispatch() идёт уже после tx.CommitAsync(), но 
без try/catch. Если Dispatch() исчерпает 5 повторов при пиковой конкуренции, клиент 
получит HTTP 409, хотя его основная операция уже зафиксирована в БД (а назначение всё 
равно доделает QueueRecoveryService). Логирование ошибки Dispatch() после commit без 
превращения успешного ответа в 409 сделает контракт чище. 
 
Проверка остальных разделов ревью 
• 
SOLID: 
• 
S — закрыто (ResultsController теперь только читает). 
• 
O — требование ревью закрыто общими тестами AssignmentPolicyTests (7 
комбинаций × 2 пути = 14 тестов для ручного Assign и автоматического 
CheckDispatcher). Сами правила по-прежнему находятся в двух классах, но их 
синхронность теперь контролируется тестами. 
• 
L — отдельных контрактных тестов для реализаций IGameFormsClient и 
IPhotoStorage на сбои/невалидные ответы/отсутствующие данные не добавлялось. 
• 
I — без замечаний (IPhotoStorage стал компактнее). 
• 
D — закрыто: ExistingPath стал private, из IPhotoStorage убрана утечка физического 
пути, введён PhotoFile? Open(string? filename) (Content + ContentType), 
ChecksController и SubmissionsController отдают File(photo.Content, 
photo.ContentType) вместо PhysicalFile. 
• 
Масштабирование (Q, J, S): 
• 
Не дорабатывалось. В CheckDispatcher.DispatchOnce при 0 свободных судей всё так 
же вычитывается вся очередь waiting без LIMIT (на живом замере при Q = 200 и 12 


<!-- PDF page 100 -->

занятых судьях каждый запуск диспетчера выполняет 4 SQL-запроса, включая 
чтение всех 200 строк очереди, причём теперь это происходит и каждые 30 с в 
QueueRecoveryService). На фронтенде «Листка» refresh() по-прежнему делает S 
запросов GET /api/formsets/{id}. Замеры p95, числа вызовов и времени осушения 
очереди в репозитории не приведены. 
• 
Контракт передачи формы и документация («Инструкции для ИИ»): 
• 
В корневом README.md явно зафиксирован единый актуальный контракт: 
«Листок» работу не пересылает, «Вердикт» принимает POST /api/submissions, 
синхронно читает /api/forms/issued?formId=… и /api/tasks/{id} и сохраняет снимок 
условия, эталона и цены. 
• 
Уточнение к формулировке в README.md: указано, что контракт подтверждён 
регрессионными тестами, но в CheckingService.Tests все тесты создают Submission 
напрямую в БД при остановленном «Листке» (http://127.0.0.1:9) — автоматического 
межсервисного теста POST /api/submissions → GameFormsService в наборе dotnet 
test нет (стоит добавить хотя бы 1 тест с заглушкой/живым GameFormsService на 
приём и дубликат FormId). 
• 
Прочее из прошлого отзыва: 
• 
Печатный лист в gameforms-service/frontend/app.js (printView) по-прежнему 
выводит Команда: <teamId> — если по требованиям турнира нужна полная 
анонимность жюри на самом фото бланка, имя команды нужно вынести за область 
фотографирования или убрать с бланка задачи. 
• 
Автозапуска тестов в CI (.github/workflows) нет. 
18m 56s | 2 hours ago22:39 
Проверь ещё раз: ++https://github.com/Mikhail-Gavrilichev/Microservices-architecture-Sem-7-
Copy++ 
Thought for 1 second 
Ran commands2 
Thought for 2 seconds 
Ran commands3 
Thought for 2 seconds 
Ran commands1 
Thought for 1 second 
Explored3 reads 
ReadSubmissionContractTests.cs 
ReadCheckingWorkflow.cs 
ReadQueueTests.cs 
Ran commands1 
Thought for 1 second 
