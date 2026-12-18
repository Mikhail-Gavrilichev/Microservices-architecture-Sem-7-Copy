

<!-- PDF page 126 -->

Edittmp_repo/gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.cs×2 
Исправляю паттерн блокировки в тестах (нужен доступ к транзакции для commit). 
Edittmp_repo/gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.cs 
Запускаю тесты GameForms для проверки P1. 
Ran commands1 
Один тест дал 500 вместо 409/200. Отлаживаю — смотрю тело ответа IssueSet. 
Ran commands1 
Временно вывожу тело ответа для диагностики. 
Edittmp_repo/gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.cs 
Ran commands1 
Причина найдена: Serializable + FOR UPDATE даёт 40001, который EF оборачивает в 
InvalidOperationException (не ловится → 500). Меняю изоляцию IssueSet на ReadCommitted — 
блокировка строки уже сериализует переходы. 
Edittmp_repo/gameforms-service/GameFormsService/Services/WorkflowService.cs 
WorkflowService.csPLAIN 
Убираю отладочный код из теста и перезапускаю. 
Edittmp_repo/gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.cs 
Ran commands1 
Все 7 тестов GameForms проходят. Проверяю стабильность конкурентных тестов повторными 
прогонами. 
Ran commands1 
P1 стабилен. Перехожу к P2. Проверяю использование TaskPointsForTask. 
Ran commands1 
Вношу правки P2 в CheckingWorkflow.cs. 
Edittmp_repo/checking-service/CheckingService/Services/CheckingWorkflow.cs×2 
Теперь Small 3.1: добавляю ILogger и помощник DispatchQuietly. 
Edittmp_repo/checking-service/CheckingService/Services/CheckingWorkflow.cs 
Ran commands1 
Sed задел сам помощник — исправляю рекурсию. 
Edittmp_repo/checking-service/CheckingService/Services/CheckingWorkflow.cs 
Ran commands1 
Добавляю регрессионный тест P2 в LegacyResultsTests.cs. 
Edittmp_repo/checking-service/CheckingService.Tests/LegacyResultsTests.cs 


<!-- PDF page 127 -->

Теперь P3.1: LIMIT в CheckDispatcher. 
Edittmp_repo/checking-service/CheckingService/Services/CheckDispatcher.cs 
Теперь P3.2: устранение N+1 в gameforms frontend. 
Edittmp_repo/gameforms-service/frontend/app.js 
Small 3.4: убираю TeamId с печатного листа (анонимность жюри). 
Edittmp_repo/gameforms-service/frontend/app.js 
Проверяю сборку и тесты Checking (P2, P3.1, Small 3.1). 
Ran commands1 
Все 20 тестов Checking проходят. Проверяю JS. 
Ran commands1 
JS в порядке. Теперь Small 3.2: правки checking README. 
Ran commands1 
Edittmp_repo/checking-service/README.md×3 
README.mdMD 
Теперь Small 3.3: интеграционный тест контракта. Сначала добавляю параметр в TestApp.Start. 
Edittmp_repo/checking-service/CheckingService.Tests/TestApp.cs 
TestApp.csPLAIN 
Ran commands1 
Создаю интеграционный тест контракта (реальный GameFormsService подпроцессом). 
Wrotetmp_repo/checking-service/CheckingService.Tests/SubmissionContractTests.cs147 linesopen 
Ran commands1 
Интеграционный тест проходит (реальный HTTP к GameFormsService). Запускаю полный набор 
Checking. 
Ran commands1 
Thought for 1 second 
Ran commands1 
PostgreSQL IS accepting connections! Wait — why did the previous dotnet test take 474 seconds and fail 
21/21?! Let's inspect pg.log and read TestApp.cs and QueueTests.cs! 
Thought for 1 second 
Explored2 reads 
Readpg.log 
ReadTestApp.cs 
Ran commands1 


<!-- PDF page 128 -->

Thought for 2 seconds 
Ran commands1 
Thought for 1 second 
Ran commands4 
Thought for 2 seconds 
Thought for 3 seconds 
Thought for 4 seconds 
Thought for 4 seconds 
Explored5 reads 
ReadGameFormsClient.cs 
ReadProgram.cs 
ReadProgram.cs 
ReadQueueTests.cs 
ReadFormSetConcurrencyTests.cs 
Ran commands1 
Thought for 1 second 
Ran commands1 
Thought for 1 second 
Ran commands1 
Thought for 1 second 
Ran commands1 
Thought for 3 seconds 
Thought for 2 seconds 
Thought for 1 second 
Thought for 1 second 
Explored5 reads 
ReadSubmissionContractTests.cs 
ReadCheckingWorkflow.cs 
ReadEntities.cs 
ReadAppDbContext.cs 
ReadLegacyResultsTests.cs 
Ran commands1 


<!-- PDF page 129 -->

Thought for 3 seconds 
Ran commands2 
Thought for 8 seconds 
Edited files2 
CheckingWorkflow.csPLAIN 
Thought for 7 seconds 
Explored1 read 
ReadCheckDispatcher.cs 
Ran commands1 
Thought for 4 seconds 
Thought for 2 seconds 
Edittmp_repo/checking-service/CheckingService/Services/CheckDispatcher.cs 
CheckDispatcher.csPLAIN 
Thought for 2 seconds 
Edited files2 
SubmissionContractTests.csPLAIN 
using System.Diagnostics; using System.Net; using System.Net.Http.Json; using System.Net.Sockets; 
using System.Text.Json; using CheckingService.Models; using Microsoft.EntityFrameworkCore; using 
Npgsql; using Xunit; namespace CheckingService.Tests; // Интеграционный тест контракта: POST 
/api/submissions реально обращается к сервису «Листок» // (отдельный процесс GameFormsService 
на PostgreSQL), принимает выданную форму и отклоняет повторный FormId. public class 
SubmissionContractTests { private static readonly string Server = 
Environment.GetEnvironmentVariable("TEST_POSTGRES") ?? 
"Host=127.0.0.1;Port=5432;Username=postgres;Password=postgres"; private static string RepoRoot() { 
var dir = new DirectoryInfo(AppContext.BaseDirectory); while (dir != null && 
!Directory.Exists(Path.Combine(dir.FullName, "gameforms-service"))) dir = dir.Parent; return 
dir?.FullName ?? throw new InvalidOperationException("Корень репозитория не найден."); } private 
static int FreePort() { var listener = new TcpListener(IPAddress.Loopback, 0); listener.Start(); var port = 
((IPEndPoint)listener.LocalEndpoint).Port; listener.Stop(); return port; } private static async Task<string> 
CreateDatabase(string name) { await using var admin = new NpgsqlConnection(Server); await 
admin.OpenAsync(); await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", 
admin); await create.ExecuteNonQueryAsync(); return new NpgsqlConnectionStringBuilder(Server) { 
Database = name, Pooling = false }.ConnectionString; } private static async Task DropDatabase(string 
name) { NpgsqlConnection.ClearAllPools(); await using var admin = new NpgsqlConnection(Server); 
await admin.OpenAsync(); await using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS 
\"{name}\" WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync(); } private static Process 
StartGameForms(string connectionString, string baseUrl) { var root = RepoRoot(); var config = 
AppContext.BaseDirectory.Contains($"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorCh
ar}", StringComparison.OrdinalIgnoreCase) ? "Release" : "Debug"; var dll = Path.Combine(root, 
"gameforms-service", "GameFormsService", "bin", config, "net8.0", "GameFormsService.dll"); var 
project = Path.Combine(root, "gameforms-service", "GameFormsService", "GameFormsService.csproj"); 


<!-- PDF page 130 -->

var startInfo = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = 
true, UseShellExecute = false, }; if (File.Exists(dll)) { startInfo.ArgumentList.Add(dll); } else { 
startInfo.ArgumentList.Add("run"); startInfo.ArgumentList.Add("--project"); 
startInfo.ArgumentList.Add(project); startInfo.ArgumentList.Add("-c"); 
startInfo.ArgumentList.Add(config); startInfo.ArgumentList.Add("--no-launch-profile"); } 
startInfo.Environment["ConnectionStrings__Default"] = connectionString; 
startInfo.Environment["ASPNETCORE_URLS"] = baseUrl; 
startInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Production"; var process = 
Process.Start(startInfo) ?? throw new InvalidOperationException("Не удалось запустить 
GameFormsService."); process.BeginOutputReadLine(); process.BeginErrorReadLine(); return process; } 
[Fact] public async Task Submit_CallsGameForms_AcceptsIssuedForm_RejectsDuplicateFormId() { var 
gfDatabase = $"gameforms_contract_{Guid.NewGuid():N}"; var gfConnection = await 
CreateDatabase(gfDatabase); var port = FreePort(); var gfBase = $"http://127.0.0.1:{port}"; using var gf = 
StartGameForms(gfConnection, gfBase); try { using var gfHttp = new HttpClient { BaseAddress = new 
Uri(gfBase) }; await WaitForHealth(gfHttp); // Готовим выданную форму в настоящем «Листке». var 
game = await PostJson(gfHttp, "/api/games", new { name = "Игра", description = "" }); var gameId = 
game.GetProperty("id").GetInt32(); await PostJson(gfHttp, $"/api/games/{gameId}/publish", new { }); var 
task = await PostJson(gfHttp, "/api/tasks", new { gameId, title = "Столица", condition = "Назовите 
столицу", correctAnswer = "Париж", points = 7 }); var taskId = task.GetProperty("id").GetInt32(); await 
PostJson(gfHttp, $"/api/tasks/{taskId}/publish", new { }); var sets = await PostJson(gfHttp, 
"/api/formsets/generate", new { gameId, teamIds = new[] { "team-1" } }); var setId = 
sets.EnumerateArray().First().GetProperty("id").GetInt32(); var form = await PostJson(gfHttp, 
"/api/forms", new { formSetId = setId, taskId }); var formId = form.GetProperty("id").GetInt32(); await 
PostJson(gfHttp, $"/api/formsets/{setId}/prepare", new { }); await PostJson(gfHttp, 
$"/api/formsets/{setId}/print", new { }); await PostJson(gfHttp, $"/api/formsets/{setId}/issue", new { }); 
// «Вердикт» обращается к настоящему «Листку» по HTTP. await using var app = await 
TestApp.CreateDatabase(); var http = app.Start(gameFormsUrl: gfBase); var payload = new { teamId = 
"team-1", gameId, formId, taskId, answer = "Париж" }; var created = await 
http.PostAsJsonAsync("/api/submissions", payload); Assert.Equal(HttpStatusCode.Created, 
created.StatusCode); var body = await created.Content.ReadFromJsonAsync<JsonElement>(); 
Assert.Equal(formId, body.GetProperty("formId").GetInt32()); Assert.Equal("team-1", 
body.GetProperty("teamId").GetString()); // Повторный FormId отклоняется. var duplicate = await 
http.PostAsJsonAsync("/api/submissions", payload); Assert.Equal(HttpStatusCode.Conflict, 
duplicate.StatusCode); // В БД «Вердикта» сохранена ровно одна запись со снимком задачи из 
«Листка». await using var db = app.Db(); var saved = await db.Submissions.SingleAsync(); 
Assert.Equal(formId, saved.FormId); Assert.Equal("team-1", saved.TeamId); Assert.Equal("Назовите 
столицу", saved.TaskCondition); Assert.Equal("Париж", saved.CorrectAnswer); Assert.Equal(7, 
saved.TaskPoints); Assert.True(saved.TaskPointsCaptured); Assert.Equal(SubmissionStatus.Created, 
saved.Status); } finally { try { gf.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } await 
DropDatabase(gfDatabase); } } private static async Task WaitForHealth(HttpClient http) { var deadline = 
DateTime.UtcNow.AddSeconds(120); while (DateTime.UtcNow < deadline) { try { var response = await 
http.GetAsync("/api/health"); if (response.IsSuccessStatusCode) return; } catch (HttpRequestException) { 
/* процесс ещё поднимается */ } await Task.Delay(250); } throw new 
TimeoutException("GameFormsService не поднялся за отведённое время."); } private static async 
Task<JsonElement> PostJson(HttpClient http, string url, object body) { var response = await 
http.PostAsJsonAsync(url, body); var text = await response.Content.ReadAsStringAsync(); 
Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {text}"); return 
JsonDocument.Parse(text).RootElement.Clone(); } }  
Open 


<!-- PDF page 131 -->

Thought for 1 second 
Thought for 1 second 
Thought for 1 second 
Edittmp_repo/checking-service/CheckingService.Tests/QueueTests.cs×3 
Ran commands1 
Thought for 1 second 
Thought for 3 seconds 
Edited files2 
FormSetConcurrencyTests.csPLAIN 
Ran commands1 
Thought for 1 second 
Thought for 2 seconds 
Edited files2 
app.jsJS 
Ran commands1 
Thought for 3 seconds 
Ran commands1 
Thought for 1 second 
Thought for 10 seconds 
Explored1 read 
Readvalidate-dialog.test.js 
Thought for 1 second 
Edittmp_repo/checking-service/CheckingService.Tests/QueueTests.cs×2 
QueueTests.csPLAIN 
Ran commands1 
Thought for 4 seconds 
Ran commands1 
Thought for 2 seconds 
Wrote/var/tmp/bench/CheckingBench/CheckingBench.csproj15 lines 
Thought for 3 seconds 
Wrote/var/tmp/bench/CheckingBench/Program.cs350 lines 
Thought for 1 second 


<!-- PDF page 132 -->

Ran commands1 
Thought for 1 second 
Wrote/var/tmp/bench/CheckingBench/Program.cs390 lines 
Thought for 1 second 
Ran commands1 
Thought for 2 seconds 
Edit/var/tmp/bench/CheckingBench/Program.cs×4 
Ran commands1 
Thought for 1 second 
Ran commands1 
Thought for 1 second 
Ran commands1 
Thought for 1 second 
Thought for 1 second 
Explored1 read 
ReadJudgesController.cs 
Thought for 1 second 
Edit/var/tmp/bench/CheckingBench/Program.cs×2 
Thought for 1 second 
Edited files2 
Ran commands1 
Thought for 3 seconds 
Wrote/var/tmp/bench/FormsBenchProgram.cs195 lines 
Thought for 1 second 
Wrote/var/tmp/bench/run_refresh.js98 lines 
Thought for 1 second 
Ran commands1 
Thought for 1 second 
Ran commands1 
Thought for 2 seconds 
Ran commands1 
Thought for 2 seconds 


<!-- PDF page 133 -->

Ran commands1 
Thought for 1 second 
Thought for 1 second 
Edittmp_repo/checking-service/CheckingService.Tests/LegacyResultsTests.cs 
LegacyResultsTests.csPLAIN 
Ran commands1 
Thought for 3 seconds 
Ran commands1 
Thought for 1 second 
Готовый архив проекта с точечными исправлениями сохранён и открыт: Microservices-architecture-
Sem-7-Copy.zip. 
 
1. Какие замечания исправлены 
1. Приоритет 1 — конкурентность переходов комплекта и формы (WorkflowService.cs): 
• 
PrepareForm, PrintForm, PrintSet и IssueSet переведены на транзакции 
ReadCommitted с предварительным захватом существующей строковой блокировки 
LockFormSet(setId) (SELECT ... FOR UPDATE) до проверки статуса и изменения 
записей (CreateForm и PrepareSet сохранены без изменений). 
• 
Устранён конфликт сериализации 40001 при конкурентных PrintSet и IssueSet (за 
счёт единого ReadCommitted + LockFormSet вместо Serializable). 
• 
Добавлены регрессионные конкурентные тесты на реальной PostgreSQL с 
детерминированным ожиданием блокировок в pg_stat_activity. 
2. Приоритет 2 — старые незавершённые решения (CheckingWorkflow.cs): 
• 
RepairLegacyPoints расширен для обработки не только завершённых результатов, но 
и старых незавершённых принятых решений (TaskPointsCaptured = false, Status = 
AcceptedForChecking или наличие CheckRequest без записи в CheckResults), с 
сохранением FOR UPDATE OF s и идемпотентности. 
• 
В Complete убрано повторное обращение к «Листку» за текущей ценой задачи: 
используется только сохранённый снимок стоимости; если TaskPointsCaptured == 
false, возвращается 409 Conflict с требованием сначала восстановить историческую 
стоимость через POST /api/results/legacy-points. 
3. Приоритет 3.1 — ограничение выборки очереди в CheckDispatcher: 
• 
При 0 свободных судей очередь waiting вообще не выбирается из БД. 
• 
При наличии свободных судей выборка ограничена LIMIT по числу свободных 
судей соответствующей роли (SeniorJudge для Escalated, Judge для Queued), 
поэтому ни вся очередь не выгружается в память, ни работы Escalated без 
свободного старшего не блокируют назначение обычных работ Queued. При 


<!-- PDF page 134 -->

конкурентном перехвате выбранной заявки и наличии свободного судьи диспетчер 
делает повторный проход. 
4. Приоритет 3.2 — устранение N+1 на фронтенде «Листка» (gameforms-
service/frontend/app.js): 
• 
В refresh() вместо S отдельных запросов GET /api/formsets/{id} выполняется один 
запрос существующего маршрута GET /api/forms параллельно с /games, /tasks, 
/formsets, после чего формы группируются по formSetId на клиенте (O(S + F)). 
5. Приоритет 3.3 — замеры масштабирования (Q, J, S): 
• 
Проведены воспроизводимые замеры до (коммит 56c3f99) и после изменений на 
реальной PostgreSQL 16.16. 
6. Доп. 3.1 — логирование Dispatch после CommitAsync (CheckingWorkflow.cs): 
• 
Вызовы диспетчера после фиксации транзакции (ValidatePhoto, CreateCheck, 
CreateJudge, SetJudgeAvailability, Decline, Escalate, Complete) обёрнуты в 
DispatchQuietly(): ошибка логируется через ILogger<CheckingWorkflow>, клиенту не 
возвращается ложный 409/500 для уже зафиксированной операции, последующее 
назначение выполняет QueueRecoveryService. 
7. Доп. 3.2 — документация (checking-service/README.md): 
• 
Актуализированы только устаревшие фрагменты: маршрут серверного 
предпросмотра версии фото GET /api/submissions/{id}/photo?version=… и правила 
работы со снимком стоимости задачи / POST /api/results/legacy-points. 
8. Доп. 3.3 — межсервисный контракт (SubmissionContractTests.cs): 
• 
Добавлен интеграционный тест, в котором CheckingService по реальному HTTP 
обращается к запущенному GameFormsService на PostgreSQL, принимает выданную 
форму (201 Created) и отклоняет повторный FormId (409 Conflict). 
9. Доп. 3.4 — анонимность жюри на печатном листе (gameforms-service/frontend/app.js): 
• 
Из printView() (печатного листа, попадающего на фото) убран вывод teamId в 
заголовке и шапке листа при сохранении всей остальной разметки. 
 
2–3. Изменённые файлы и внесённые изменения 
Файл 
Внесённые изменения 
gameforms-
service/GameFormsService/Services/WorkflowService.cs 
В PrepareForm и PrintForm добавлены определе
LockFormSet(formSetId) и перечитывание формы
ReadCommitted и LockFormSet(id); в IssueSet при
gameforms-
service/GameFormsService.Tests/FormSetConcurrencyTests.cs 
Добавлены вспомогательные Get, FormIdOf, Hol
PostgreSQL. 
gameforms-service/frontend/app.js 
В refresh() устранён N+1 через единый GET /api/
отображение detail.teamId на печатном листе. 


<!-- PDF page 135 -->

Файл 
Внесённые изменения 
checking-
service/CheckingService/Services/CheckingWorkflow.cs 
Добавлен ILogger<CheckingWorkflow> и Dispatch
RepairLegacyPoints на незавершённые принятые
Conflict, если !TaskPointsCaptured). 
checking-service/CheckingService/Services/CheckDispatcher.cs 
Выборка очереди ограничена Take(...) по числу 
очереди при 0 свободных судей; повтор при кон
checking-service/README.md 
Добавлен GET /api/submissions/{id}/photo?versio
стоимости задачи и POST /api/results/legacy-poin
checking-service/CheckingService.Tests/LegacyResultsTests.cs 
Добавлен регрессионный тест UncompletedAcce
checking-service/CheckingService.Tests/QueueTests.cs 
Добавлены регрессионные тесты 
Dispatcher_WithLimitByRole_DoesNotStarveQueu
и наличия LIMIT) и DispatchFailureAfterCommit_D
checking-service/CheckingService.Tests/TestApp.cs 
В Start(...) добавлен необязательный параметр g
StoppedGameForms). 
checking-
service/CheckingService.Tests/SubmissionContractTests.cs 
Новый интеграционный тест межсервисного ко
реальной PostgreSQL. 
 
4. Запущенные проверки и результаты 
• 
Сборка GameFormsService.csproj: успешно (0 предупреждений, 0 ошибок). 
• 
Сборка CheckingService.csproj: успешно (0 предупреждений, 0 ошибок). 
• 
dotnet test gameforms-service/GameFormsService.Tests (PostgreSQL 16.16): 7 / 7 прошло. 
• 
dotnet test checking-service/CheckingService.Tests (PostgreSQL 16.16): 23 / 23 прошло. 
• 
JS-тесты node --test checking-service/frontend/tests/: 3 / 3 прошло. 
• 
Проверка синтаксиса node --check gameforms-service/frontend/app.js и node --check 
checking-service/frontend/app.js: оба OK. 
 
5. Проверенные конкурентные сценарии (на реальной PostgreSQL, без искусственных задержек) 
Во всех сценариях точка гонки воспроизводится удержанием строковой блокировки SELECT 1 
FROM "FormSets" WHERE "Id" = @id FOR UPDATE во внешней транзакции и ожиданием реальных 
ожидающих транзакций в pg_stat_activity (wait_event_type = 'Lock'): 
1. Два параллельных PrintSet (ParallelPrintSet_OnlyOneSucceeds_AndSetStaysPrinted) — ровно 
один 200 OK и один 409 Conflict; комплект и формы остаются Printed. 
2. Два параллельных PrepareForm (ParallelPrepareForm_OnlyOneSucceeds_FormStaysPrepared) 
— ровно один 200 OK и один 409 Conflict; форма остаётся Prepared. 
3. Конкурентные PrintSet и IssueSet (ConcurrentPrintSetAndIssueSet_NeverRollsBackIssuedSet): 
• 
из состояния Prepared: согласованный итог (Issued только при 200 OK выдачи, иначе 
409 и Printed); 


<!-- PDF page 136 -->

• 
из состояния Printed: IssueSet возвращает 200 OK, параллельный PrintSet — 409 
Conflict, комплект остаётся Issued (не откатывается в Printed) и присутствует в 
/api/forms/issued. 
4. Конкурентные PrepareForm и PrintForm 
(ConcurrentPrepareFormAndPrintForm_PrintCannotJumpAhead): 
• 
на новой форме в новом наборе: PrepareForm → 200 OK, PrintForm → 409 Conflict; 
• 
на подготовленной форме в подготовленном наборе: PrintForm → 200 OK, 
параллельный PrepareForm → 409 Conflict, напечатанная форма остаётся Printed (не 
откатывается в Prepared). 
5. Последовательность PrepareSet → PrintSet → IssueSet 
(SequencePreparePrintIssue_IssuesOnce_AndStaysIssued) — переходы проходят штатно, 
форма доступна в /api/forms/issued, повторный IssueSet возвращает 409 Conflict, статус 
остаётся Issued. 
6. Существующие конкурентные тесты CreateForm + PrepareSet (включая 25 раундов) — без 
регрессий. 
 
6. Результаты замеров p95, SQL, HTTP и времени осушения очереди (ДО 56c3f99 vs ПОСЛЕ) 
Среда: PostgreSQL 16.16, .NET 8.0.428, Node.js (реальный app.js в vm), прогрев 3 прогона перед 
серией измерений, подсчёт SQL через DbCommandInterceptor. 
6.1. Одиночный вызов CheckDispatcher.Dispatch() (в системе постоянно 10 занятых судей + J_free 
свободных; 25 прогонов) 
Q (в очереди) 
J (свободных судей) 
p95 ДО, мс 
p95 ПОСЛЕ, мс 
SQL/вызов ДО 
SQL/вызов
100 
0 
2.21 
1.54 
3 
2 
500 
0 
4.19 
1.48 
3 
2 
2000 
0 
10.60 
1.86 
3 
2 
5000 
0 
20.19 
1.49 
3 
2 
500 
2 
9.02 
8.06 
9 
9 
2000 
5 
16.50 
13.28 
18 
18 
5000 
5 
36.14 
10.01 
18 
18 
2000 
20 
33.73 
28.52 
63 
63 
6.2. HTTP-операция с вызовом Dispatch() после commit при J = 0 (PUT /api/judges/{id}/availability, 
25 прогонов) 
Q 
J p95 ДО, мс 
p95 ПОСЛЕ, мс 
SQL/вызов ДО 
SQL/вызов ПОСЛЕ 
Прочитано строк w
100 
0 3.26 
2.69 
6 
5 
100 
500 
0 4.76 
3.60 
6 
5 
500 


<!-- PDF page 137 -->

Q 
J p95 ДО, мс 
p95 ПОСЛЕ, мс 
SQL/вызов ДО 
SQL/вызов ПОСЛЕ 
Прочитано строк w
2000 0 10.22 
2.96 
6 
5 
2000 
5000 0 13.91 
2.77 
6 
5 
5000 
6.3. Полное осушение очереди по HTTP API (GET /api/judges/{id}/checks → POST /accept → POST 
/complete до завершения всех Q работ) 
Q 
J 
Осушение ДО, мс 
Осушение ПОСЛЕ, мс 
Complete p95 ДО, мс 
Complete p95 ПОСЛЕ, м
40 
2 564.7 
575.9 
7.01 
6.27 
100 5 991.6 
987.6 
7.24 
7.00 
250 10 2331.6 
2409.6 
7.02 
7.00 
800 10 12166.0 
12024.3 
12.46 
10.15 
6.4. Фронтенд «Листка» refresh() (по 5 форм на комплект, 20 прогонов реального gameforms-
service/frontend/app.js) 
S (комплектов) 
Форм всего 
p95 ДО, мс 
p95 ПОСЛЕ, мс 
SQL на refresh() ДО 
SQL на r
10 
50 
97.46 
57.81 
23 
4 
50 
250 
137.12 
55.13 
103 
4 
200 
1000 
335.54 
69.88 
403 
4 
500 
2500 
568.22 
59.09 
1003 
4 
 
7. Какие замечания остались нерешёнными и почему 
• 
Пункт 3.5 (CI): в репозитории отсутствует каталог .github/workflows или иная готовая 
конфигурация CI. В соответствии с прямым указанием в задании («Если её нет, не создавай 
масштабную инфраструктуру ради этого замечания») отдельная CI-инфраструктура с 
поднятием СУБД и пайплайнами не создавалась. Все остальные замечания устранены и 
подтверждены проверками. 
 


<!-- PDF page 138 -->

Напиши промт для этого: Требуется доработка. 
Основной сценарий от выдачи формы до проверки работы описан в README. Межсервисный тест 
проверяет приём выданной формы, отказ при повторном FormId и сохранение снимка задачи. 
Инструкции для ИИ приложены, требование к этому артефакту выполнено. Сценарий · Тест 
1. [P1] Сделайте вердикт обязательным полем запроса. Сейчас при пропуске isCorrect 
десериализация подставляет false. Если остальные данные корректны, неполный запрос 
может завершить проверку незачётом. Добавьте регрессию, в которой запрос без этого 
поля получает 400, статус работы сохраняется и результат не создаётся. Модель запроса 
2. [P2] Добавьте исправление ошибочного назначения в новом комплекте. После 
добавления формы API не позволяет удалить её или заменить задачу даже до подготовки 
комплекта. Разрешите одну из этих операций в статусе Created под существующей 
блокировкой комплекта. Проверьте, что после подготовки изменение отклоняется. API 
форм 
3. [P2] Ограничьте объём данных при обновлении «Листка». Число HTTP-запросов 
сократилось до четырёх, но при каждом обновлении браузер получает задачи, комплекты 
и формы всех игр. При 500 комплектах по пять форм это 2 500 форм в одном ответе. 
Загружайте комплекты выбранной игры страницами, а формы — для открытого комплекта 
или текущей страницы. При повторном замере укажите SHA, размер ответа и время 
отрисовки.  
4. [P1 для стенда, доступного участникам] Ограничьте доступ к эталонам и операциям 
организатора. API задач возвращает CorrectAnswer, а операция восстановления 
исторических баллов доступна без серверной проверки роли. Для локальной 
демонстрации привяжите опубликованные порты к 127.0.0.1. Перед использованием на 
турнире добавьте серверную авторизацию и проверьте, что участник не может получить 
эталон или изменить баллы. ·  
Синтаксис JS «Листка» и конфигурация Compose прошли проверку. Интеграционные тесты не 
запустились из-за тайм-аута восстановления NuGet-зависимостей. Выводы основаны на 
статической проверке файлов в пределах разрешённого объёма. 
Ниже готовый промт. Он ориентирован на точечное исправление четырёх замечаний, с 
сохранением уже работающей реализации. Отдельно ограничил пункт с авторизацией, чтобы ИИ 
не начал без необходимости перестраивать всю систему безопасности. 
 
Задача: устранение оставНапиши промт для этого: Требуется доработка. 
Основной сценарий от выдачи формы до проверки работы описан в README. Межсервисный тест 
проверяет приём выданной формы, отказ при повторном FormId и сохранение снимка задачи. 
Инструкции для ИИ приложены, требование к этому артефакту выполнено. Сценарий · Тест 
1. [P1] Сделайте вердикт обязательным полем запроса. Сейчас при пропуске isCorrect 
десериализация подставляет false. Если остальные данные корректны, неполный запрос 
может завершить проверку незачётом. Добавьте регрессию, в которой запрос без этого 
поля получает 400, статус работы сохраняется и результат не создаётся. Модель запроса 
2. [P2] Добавьте исправление ошибочного назначения в новшихся замечаний 
проверяющего 
Необходимо доработать существующий проект на основании замечаний ниже. 


<!-- PDF page 139 -->

1. Основной принцип работы 
Исправляй только то, что прямо указано в замечаниях. Не переписывай существующий проект, 
не усложняй архитектуру и не добавляй функциональность, которая не требуется для 
исправления выявленных проблем. 
Работай с текущим кодом и вноси минимальные необходимые изменения. 
Обязательные правила: 
1. Сначала изучи актуальное состояние проекта и проверь соответствующие участки кода. 
2. Убедись, что замечания всё ещё актуальны и не были исправлены ранее. 
3. Используй существующие классы, методы, интерфейсы, модели, транзакции и механизмы 
блокировок. 
4. Если проблему можно устранить изменением существующего метода, не создавай новый 
сервис. 
5. Не переписывай работающие части системы. 
6. Не меняй архитектуру взаимодействия двух микросервисов. 
7. Не объединяй базы данных и не меняй существующие API-контракты без необходимости. 
8. Не переименовывай файлы, классы и методы без необходимости. 
9. Не удаляй существующую функциональность и тесты. 
10. Не исправляй посторонние проблемы, не указанные в замечаниях. 
11. Не добавляй новые библиотеки и зависимости без прямой необходимости. 
12. Не проводи массовый рефакторинг ради SOLID или других архитектурных принципов. 
13. Не создавай сложную систему авторизации, если достаточно минимально необходимого 
разграничения доступа. 
14. Не утверждай, что тесты пройдены, если они фактически не запускались. 
Приоритет — небольшие изменения существующего кода, полностью устраняющие конкретные 
замечания. 
2. Исправление замечаний 
2.1. [P1] Сделать вердикт обязательным полем запроса 
Файл: checking-service/CheckingService/Models/Requests.cs 
Проблема: 
Сейчас при отсутствии поля isCorrect десериализация автоматически подставляет false. В 
результате неполный запрос при корректности остальных данных может успешно завершить 
проверку незачётом. 
Необходимо: 
• 
Сделать isCorrect обязательным полем входного запроса. 
• 
Отсутствие этого поля должно приводить к HTTP 400. 


<!-- PDF page 140 -->

• 
Не допускать автоматической подстановки false, если поле не передано. 
• 
Сохранить возможность передавать как true, так и false. 
• 
Не менять существующую бизнес-логику выставления результатов. 
Добавить регрессионный интеграционный тест: 
1. Создать работу в состоянии, допускающем завершение проверки. 
2. Отправить запрос на завершение без поля isCorrect. 
3. Убедиться, что сервер возвращает HTTP 400. 
4. Проверить, что статус работы не изменился. 
5. Проверить, что запись результата не появилась в БД. 
6. Отправить корректный запрос с isCorrect = false и убедиться, что он обрабатывается 
штатно. 
Используй существующую инфраструктуру тестирования. 
2.2. [P2] Исправить ошибочное назначение формы в новом комплекте 
Файл: gameforms-service/GameFormsService/Controllers/FormsController.cs 
Также изучи соответствующую бизнес-логику в WorkflowService.cs. 
Проблема: 
После добавления формы API не позволяет удалить её или заменить назначенную задачу, даже 
если комплект ещё находится в состоянии Created. 
Необходимо реализовать возможность исправления ошибочного назначения до подготовки 
комплекта. 
Требования: 
• 
Разрешить удаление формы или замену назначенной задачи в состоянии Created. 
• 
Выбрать наиболее простой вариант, который лучше соответствует существующей структуре 
API и моделей. 
• 
Использовать существующую блокировку комплекта LockFormSet. 
• 
Все изменения выполнять с соблюдением существующих транзакционных механизмов. 
• 
Проверять состояние комплекта перед изменением. 
• 
После перехода комплекта в Prepared запретить удаление формы и изменение её задачи. 
• 
Сохранить текущую логику подготовки, печати и выдачи комплекта. 
• 
Не допускать нарушения целостности комплекта при параллельных запросах. 
Добавить регрессионные тесты на PostgreSQL: 
1. Создать комплект в состоянии Created. 
2. Добавить форму с одной задачей. 
3. Изменить назначенную задачу или удалить форму. 


<!-- PDF page 141 -->

4. Проверить корректность результата в БД. 
5. Подготовить комплект. 
6. Попробовать повторно изменить или удалить форму. 
7. Убедиться, что операция отклоняется. 
8. Проверить, что состояние комплекта и формы не повреждено. 
Не добавляй одновременно удаление и замену задачи, если для выполнения замечания 
достаточно одного из этих вариантов. 
2.3. [P2] Ограничить объём данных при обновлении «Листка» 
Файл: gameforms-service/frontend/app.js 
Проблема: 
Число HTTP-запросов сократилось до четырёх, однако при каждом обновлении браузер получает 
задачи, комплекты и формы всех игр. 
При 500 комплектах по пять форм это приводит к передаче примерно 2500 форм за одно 
обновление. 
Необходимо уменьшить объём загружаемых данных. 
Требования: 
1. Загружать комплекты только выбранной игры. 
2. Использовать постраничную загрузку комплектов. 
3. Загружать формы только для открытого комплекта или текущей отображаемой страницы. 
4. Не загружать формы всех комплектов заранее. 
5. Сохранить существующий пользовательский интерфейс и его поведение. 
6. Не менять оформление страниц без необходимости. 
7. Использовать существующие API, если они подходят. 
8. Если необходима поддержка пагинации на backend, реализовать её минимальным 
изменением существующего маршрута или добавлением небольшого параметра. 
9. Не создавать сложную систему кеширования или новую подсистему управления 
состоянием. 
Особенно важно: 
• 
Корректно переключать страницы. 
• 
Не загружать повторно уже отображаемые данные без необходимости. 
• 
Не показывать формы другого комплекта при переключении. 
• 
Сохранить существующие операции подготовки, печати и выдачи. 
• 
Не допустить ситуации, когда изменение данных отображается некорректно из-за 
устаревшего ответа предыдущего запроса. 


<!-- PDF page 142 -->

После реализации провести повторный замер. 
В отчёте указать: 
• 
SHA проверенного коммита. 
• 
Количество HTTP-запросов. 
• 
Размер ответа в байтах. 
• 
Количество загруженных комплектов и форм. 
• 
Время отрисовки интерфейса. 
• 
Сравнение с предыдущим вариантом, если доступны исходные измерения. 
Для воспроизводимости используй одинаковые исходные данные при сравнении. 
Не придумывай результаты замеров. 
2.4. [P1 для стенда, доступного участникам] Ограничить доступ к эталонам и операциям 
организатора 
Файлы: 
• 
gameforms-service/GameFormsService/Controllers/TasksController.cs 
• 
checking-service/CheckingService/Controllers/ResultsController.cs 
• 
docker-compose.yml 
Проблема: 
API задач возвращает CorrectAnswer, а операция восстановления исторических баллов доступна 
без серверной проверки роли. 
Необходимо учитывать два сценария. 
Сценарий A. Локальная демонстрация 
Для текущего локального демонстрационного сценария: 
• 
Привязать опубликованные порты сервисов в Compose к 127.0.0.1. 
• 
Сохранить существующую конфигурацию сервисов. 
• 
Не менять внутреннее взаимодействие контейнеров. 
• 
Не ломать существующие URL и настройки Nginx. 
• 
Проверить, что локальный запуск продолжает работать. 
Не добавляй сложную систему авторизации только ради локальной демонстрации. 
Сценарий B. Использование на турнире 
Проверить минимально необходимое серверное разграничение доступа. 
Требуется: 
• 
Участник не должен иметь возможности получить CorrectAnswer через API задач. 
• 
Участник не должен иметь возможности запускать восстановление исторических баллов. 


<!-- PDF page 143 -->

• 
Операции организатора должны быть доступны только после серверной проверки 
соответствующих прав. 
• 
Нельзя полагаться исключительно на скрытие кнопок или элементов интерфейса. 
• 
Проверка доступа должна выполняться на backend. 
Перед реализацией изучи существующие механизмы авторизации, роли и конфигурацию проекта. 
Если полноценной авторизации пока нет, не создавай масштабную систему пользователей, 
регистрации, восстановления паролей и управления аккаунтами. 
Реализуй только минимальный механизм, необходимый для разграничения доступа к указанным 
операциям, либо чётко зафиксируй, что для реального турнира требуется отдельная настройка 
авторизации. 
Добавить проверки: 
1. Участник не может получить эталон через API. 
2. Участник не может вызвать восстановление исторических баллов. 
3. Организатор с необходимыми правами может выполнить соответствующую операцию. 
4. Запрос без авторизации не получает доступ к защищённым операциям. 
Не ломай демонстрационный сценарий, в котором выбор роли в интерфейсе используется только 
для демонстрации. 
3. Что не нужно делать 
Запрещается: 
• 
переписывать оба микросервиса; 
• 
менять существующую архитектуру; 
• 
объединять базы данных; 
• 
внедрять новые технологии авторизации без необходимости; 
• 
создавать полноценную систему аккаунтов, если для замечания достаточно минимального 
разграничения доступа; 
• 
внедрять объектное хранилище; 
• 
создавать новую систему кеширования; 
• 
менять алгоритмы назначения судей; 
• 
переделывать уже исправленные механизмы фото и очереди; 
• 
проводить массовый рефакторинг; 
• 
менять дизайн интерфейса; 
• 
оптимизировать участки, не связанные с замечаниями. 
Если для решения проблемы достаточно небольшого изменения существующего контроллера, 
сервиса или JS-функции, выбирай именно этот способ. 
4. Проверка результата 


<!-- PDF page 144 -->

После внесения изменений: 
1. Собери оба backend-проекта. 
2. Запусти существующие тесты GameFormsService.Tests. 
3. Запусти существующие тесты CheckingService.Tests. 
4. Запусти необходимые новые регрессионные тесты. 
5. Используй PostgreSQL для конкурентных и интеграционных сценариев. 
6. Проверь синтаксис обоих app.js. 
7. Проверь конфигурацию Docker Compose. 
8. Проверь работу пагинации и загрузки форм. 
9. Проверь доступ к эталонам и операциям организатора. 
10. Проведи повторные замеры объёма данных и времени отрисовки. 
Если NuGet или другая внешняя зависимость не позволяет выполнить тесты, не обходи проблему 
искусственными заглушками и не заявляй об успешном прохождении. Укажи, какие проверки не 
удалось выполнить и почему. 
5. Итоговый отчёт 
После завершения работы предоставь: 
• 
Список исправленных замечаний. 
• 
Список изменённых файлов. 
• 
Краткое описание изменений. 
• 
Результаты новых и существующих тестов. 
• 
Результаты проверки Docker Compose. 
• 
Замеры загрузки «Листка» до и после изменений. 
• 
Проверку разграничения доступа. 
• 
Список оставшихся ограничений, если они есть. 
Не включай в отчёт изменения, которые фактически не выполнялись. 
 
ГЛАВНОЕ ТРЕБОВАНИЕ 
Не создавай новый проект и не переписывай существующий. Не трогай то, что уже работает. 
Исправь четыре перечисленных замечания минимальными изменениями, используя 
существующий код и инфраструктуру. 
Особенно важно сохранить работоспособность основного сценария: 
Публикация задачи → назначение задач → подготовка комплекта → печать → выдача формы → 
приём работы → подтверждение фото → назначение судьи → вынесение вердикта → получение 
результата. 


<!-- PDF page 145 -->

После доработки весь существующий функционал должен продолжать работать. 
 
Задача: устранение оставшихся замечаний проверяющего 
Необходимо доработать существующий проект на основании замечаний ниже. 
1. Основной принцип работы 
Исправляй только то, что прямо указано в замечаниях. Не переписывай существующий 
проект, не усложняй архитектуру и не добавляй функциональность, которая не требуется 
для исправления выявленных проблем. 
Работай с текущим кодом и вноси минимальные необходимые изменения. 
Обязательные правила: 
Сначала изучи актуальное состояние проекта и проверь соответствующие участки кода. 
Убедись, что замечания всё ещё актуальны и не были исправлены ранее. 
Используй существующие классы, методы, интерфейсы, модели, транзакции и механизмы 
блокировок. 
Если проблему можно устранить изменением существующего метода, не создавай новый 
сервис. 
Не переписывай работающие части системы. 
Не меняй архитектуру взаимодействия двух микросервисов. 
Не объединяй базы данных и не меняй существующие API-контракты без необходимости. 
Не переименовывай файлы, классы и методы без необходимости. 
Не удаляй существующую функциональность и тесты. 
Не исправляй посторонние проблемы, не указанные в замечаниях. 
Не добавляй новые библиотеки и зависимости без прямой необходимости. 
Не проводи массовый рефакторинг ради SOLID или других архитектурных принципов. 
Не создавай сложную систему авторизации, если достаточно минимально необходимого 
разграничения доступа. 
Не утверждай, что тесты пройдены, если они фактически не запускались. 
Приоритет — небольшие изменения существующего кода, полностью устраняющие 
конкретные замечания. 
2. Исправление замечаний 
2.1. [P1] Сделать вердикт обязательным полем запроса 
Файл: checking-service/CheckingService/Models/Requests.cs 
Проблема: 
Сейчас при отсутствии поля isCorrect десериализация автоматически подставляет false. В 
результате неполный запрос при корректности остальных данных может успешно 
завершить проверку незачётом. 
Необходимо: 
Сделать isCorrect обязательным полем входного запроса. 
Отсутствие этого поля должно приводить к HTTP 400. 
Не допускать автоматической подстановки false, если поле не передано. 
Сохранить возможность передавать как true, так и false. 
Не менять существующую бизнес-логику выставления результатов. 
Добавить регрессионный интеграционный тест: 
Создать работу в состоянии, допускающем завершение проверки. 
Отправить запрос на завершение без поля isCorrect. 
Убедиться, что сервер возвращает HTTP 400. 
Проверить, что статус работы не изменился. 
Проверить, что запись результата не появилась в БД. 


<!-- PDF page 146 -->

Отправить корректный запрос с isCorrect = false и убедиться, что он обрабатывается 
штатно. 
Используй существующую инфраструктуру тестирования. 
2.2. [P2] Исправить ошибочное назначение формы в новом комплекте 
Файл: gameforms-service/GameFormsService/Controllers/FormsController.cs 
Также изучи соответствующую бизнес-логику в WorkflowService.cs. 
Проблема: 
После добавления формы API не позволяет удалить её или заменить назначенную задачу, 
даже если комплект ещё находится в состоянии Created. 
Необходимо реализовать возможность исправления ошибочного назначения до 
подготовки комплекта. 
Требования: 
Разрешить удаление формы или замену назначенной задачи в состоянии Created. 
Выбрать наиболее простой вариант, который лучше соответствует существующей структуре 
API и моделей. 
Использовать существующую блокировку комплекта LockFormSet. 
Все изменения выполнять с соблюдением существующих транзакционных механизмов. 
Проверять состояние комплекта перед изменением. 
После перехода комплекта в Prepared запретить удаление формы и изменение её задачи. 
Сохранить текущую логику подготовки, печати и выдачи комплекта. 
Не допускать нарушения целостности комплекта при параллельных запросах. 
Добавить регрессионные тесты на PostgreSQL: 
Создать комплект в состоянии Created. 
Добавить форму с одной задачей. 
Изменить назначенную задачу или удалить форму. 
Проверить корректность результата в БД. 
Подготовить комплект. 
Попробовать повторно изменить или удалить форму. 
Убедиться, что операция отклоняется. 
Проверить, что состояние комплекта и формы не повреждено. 
Не добавляй одновременно удаление и замену задачи, если для выполнения замечания 
достаточно одного из этих вариантов. 
2.3. [P2] Ограничить объём данных при обновлении «Листка» 
Файл: gameforms-service/frontend/app.js 
Проблема: 
Число HTTP-запросов сократилось до четырёх, однако при каждом обновлении браузер 
получает задачи, комплекты и формы всех игр. 
При 500 комплектах по пять форм это приводит к передаче примерно 2500 форм за одно 
обновление. 
Необходимо уменьшить объём загружаемых данных. 
Требования: 
Загружать комплекты только выбранной игры. 
Использовать постраничную загрузку комплектов. 
Загружать формы только для открытого комплекта или текущей отображаемой страницы. 
Не загружать формы всех комплектов заранее. 
Сохранить существующий пользовательский интерфейс и его поведение. 
Не менять оформление страниц без необходимости. 
Использовать существующие API, если они подходят. 
Если необходима поддержка пагинации на backend, реализовать её минимальным 
изменением существующего маршрута или добавлением небольшого параметра. 


<!-- PDF page 147 -->

Не создавать сложную систему кеширования или новую подсистему управления 
состоянием. 
Особенно важно: 
Корректно переключать страницы. 
Не загружать повторно уже отображаемые данные без необходимости. 
Не показывать формы другого комплекта при переключении. 
Сохранить существующие операции подготовки, печати и выдачи. 
Не допустить ситуации, когда изменение данных отображается некорректно из-за 
устаревшего ответа предыдущего запроса. 
После реализации провести повторный замер. 
В отчёте указать: 
SHA проверенного коммита. 
Количество HTTP-запросов. 
Размер ответа в байтах. 
Количество загруженных комплектов и форм. 
Время отрисовки интерфейса. 
Сравнение с предыдущим вариантом, если доступны исходные измерения. 
Для воспроизводимости используй одинаковые исходные данные при сравнении. 
Не придумывай результаты замеров. 
2.4. [P1 для стенда, доступного участникам] Ограничить доступ к эталонам и операциям 
организатора 
Файлы: 
gameforms-service/GameFormsService/Controllers/TasksController.cs 
checking-service/CheckingService/Controllers/ResultsController.cs 
docker-compose.yml 
Проблема: 
API задач возвращает CorrectAnswer, а операция восстановления исторических баллов 
доступна без серверной проверки роли. 
Необходимо учитывать два сценария. 
Сценарий A. Локальная демонстрация 
Для текущего локального демонстрационного сценария: 
Привязать опубликованные порты сервисов в Compose к 127.0.0.1. 
Сохранить существующую конфигурацию сервисов. 
Не менять внутреннее взаимодействие контейнеров. 
Не ломать существующие URL и настройки Nginx. 
Проверить, что локальный запуск продолжает работать. 
Не добавляй сложную систему авторизации только ради локальной демонстрации. 
Сценарий B. Использование на турнире 
Проверить минимально необходимое серверное разграничение доступа. 
Требуется: 
Участник не должен иметь возможности получить CorrectAnswer через API задач. 
Участник не должен иметь возможности запускать восстановление исторических баллов. 
Операции организатора должны быть доступны только после серверной проверки 
соответствующих прав. 
Нельзя полагаться исключительно на скрытие кнопок или элементов интерфейса. 
Проверка доступа должна выполняться на backend. 
Перед реализацией изучи существующие механизмы авторизации, роли и конфигурацию 
проекта. 
Если полноценной авторизации пока нет, не создавай масштабную систему пользователей, 
регистрации, восстановления паролей и управления аккаунтами. 


<!-- PDF page 148 -->

Реализуй только минимальный механизм, необходимый для разграничения доступа к 
указанным операциям, либо чётко зафиксируй, что для реального турнира требуется 
отдельная настройка авторизации. 
Добавить проверки: 
Участник не может получить эталон через API. 
Участник не может вызвать восстановление исторических баллов. 
Организатор с необходимыми правами может выполнить соответствующую операцию. 
Запрос без авторизации не получает доступ к защищённым операциям. 
Не ломай демонстрационный сценарий, в котором выбор роли в интерфейсе используется 
только для демонстрации. 
3. Что не нужно делать 
Запрещается: 
переписывать оба микросервиса; 
менять существующую архитектуру; 
объединять базы данных; 
внедрять новые технологии авторизации без необходимости; 
создавать полноценную систему аккаунтов, если для замечания достаточно минимального 
разграничения доступа; 
внедрять объектное хранилище; 
создавать новую систему кеширования; 
менять алгоритмы назначения судей; 
переделывать уже исправленные механизмы фото и очереди; 
проводить массовый рефакторинг; 
менять дизайн интерфейса; 
оптимизировать участки, не связанные с замечаниями. 
Если для решения проблемы достаточно небольшого изменения существующего 
контроллера, сервиса или JS-функции, выбирай именно этот способ. 
4. Проверка результата 
После внесения изменений: 
Собери оба backend-проекта. 
Запусти существующие тесты GameFormsService.Tests. 
Запусти существующие тесты CheckingService.Tests. 
Запусти необходимые новые регрессионные тесты. 
Используй PostgreSQL для конкурентных и интеграционных сценариев. 
Проверь синтаксис обоих app.js. 
Проверь конфигурацию Docker Compose. 
Проверь работу пагинации и загрузки форм. 
Проверь доступ к эталонам и операциям организатора. 
Проведи повторные замеры объёма данных и времени отрисовки. 
Если NuGet или другая внешняя зависимость не позволяет выполнить тесты, не обходи 
проблему искусственными заглушками и не заявляй об успешном прохождении. Укажи, 
какие проверки не удалось выполнить и почему. 
5. Итоговый отчёт 
После завершения работы предоставь: 
Список исправленных замечаний. 
Список изменённых файлов. 
Краткое описание изменений. 
Результаты новых и существующих тестов. 


<!-- PDF page 149 -->

Результаты проверки Docker Compose. 
Замеры загрузки «Листка» до и после изменений. 
Проверку разграничения доступа. 
Список оставшихся ограничений, если они есть. 
Не включай в отчёт изменения, которые фактически не выполнялись. 
ГЛАВНОЕ ТРЕБОВАНИЕ 
Не создавай новый проект и не переписывай существующий. Не трогай то, что уже 
работает. Исправь четыре перечисленных замечания минимальными изменениями, 
используя существующий код и инфраструктуру. 
Особенно важно сохранить работоспособность основного сценария: 
Публикация задачи → назначение задач → подготовка комплекта → печать → выдача 
формы → приём работы → подтверждение фото → назначение судьи → вынесение 
вердикта → получение результата. 
После доработки весь существующий функционал должен продолжать работать. Результат 
в zip. Код: https://github.com/Mikhail-Gavrilichev/Microservices-architecture-Sem-
7/tree/development ветка - development 
Ran commands27 
Edited files11 
Program.csPLAIN 
FormsController.csPLAIN 
FormSetsController.csPLAIN 
WorkflowService.csPLAIN 
CompleteRequestTests.csPLAIN 
using System.Net; using System.Net.Http.Json; using System.Text.Json; using CheckingService.Models; 
using Microsoft.EntityFrameworkCore; using Xunit; namespace CheckingService.Tests; // Регрессия P1: 
отсутствующий вердикт не превращается в незачёт и не меняет состояние работы. public class 
CompleteRequestTests { [Fact] public async Task Complete_RequiresIsCorrect_AndAcceptsExplicitFalse() 
{ await using var app = await TestApp.CreateDatabase(); var submission = await 
app.AddSubmission(SubmissionStatus.AcceptedForChecking); var judge = await app.AddJudge(); int 
checkId; await using (var db = app.Db()) { var check = new CheckRequest { SubmissionId = submission.Id, 
JudgeId = judge.Id, Status = CheckStatus.Accepted, AssignedAt = DateTime.UtcNow }; 
db.CheckRequests.Add(check); await db.SaveChangesAsync(); checkId = check.Id; } var http = app.Start(); 
var missingVerdict = await http.PostAsJsonAsync($"/api/checks/{checkId}/complete", new { judgeId = 
judge.Id, comment = "" }); Assert.Equal(HttpStatusCode.BadRequest, missingVerdict.StatusCode); await 
using (var db = app.Db()) { var check = await db.CheckRequests.AsNoTracking().SingleAsync(x => x.Id == 
checkId); var savedSubmission = await db.Submissions.AsNoTracking().SingleAsync(x => x.Id == 
submission.Id); Assert.Equal(CheckStatus.Accepted, check.Status); 
Assert.Equal(SubmissionStatus.AcceptedForChecking, savedSubmission.Status); Assert.Empty(await 
db.CheckResults.ToListAsync()); } var explicitFalse = await 
http.PostAsJsonAsync($"/api/checks/{checkId}/complete", new { judgeId = judge.Id, isCorrect = false, 
comment = "" }); Assert.Equal(HttpStatusCode.OK, explicitFalse.StatusCode); var result = await 
explicitFalse.Content.ReadFromJsonAsync<JsonElement>(); 
Assert.False(result.GetProperty("isCorrect").GetBoolean()); Assert.Equal(0, 
result.GetProperty("pointsAwarded").GetInt32()); await using (var db = app.Db()) { var check = await 
db.CheckRequests.AsNoTracking().SingleAsync(x => x.Id == checkId); var savedSubmission = await 


<!-- PDF page 150 -->

db.Submissions.AsNoTracking().SingleAsync(x => x.Id == submission.Id); var savedResult = await 
db.CheckResults.AsNoTracking().SingleAsync(x => x.CheckRequestId == checkId); 
Assert.Equal(CheckStatus.Completed, check.Status); Assert.Equal(SubmissionStatus.Completed, 
savedSubmission.Status); Assert.False(savedResult.IsCorrect); Assert.Equal(0, 
savedResult.PointsAwarded); } } }  
Open 
CheckingWorkflow.csPLAIN 
Requests.csPLAIN 
Ran commands1 
Edited files10 
.env.examplePLAIN 
docker-compose.ymlYAML 
docker-compose.ymlYAML 
docker-compose.ymlYAML 
LegacyResultsTests.csPLAIN 
app.jsJS 
index.htmlHTML 
Ran commands1 
Edited files3 
README.mdMD 
README.mdMD 
Ran commands2 
Edited files4 
FormSetConcurrencyTests.csPLAIN 
ResultsController.csPLAIN 
TasksController.csPLAIN 
README.mdMD 
Ran commands22 
Edit/tmp/gameforms-bench/run_bench.py 
Ran commands1 
Edit/tmp/gameforms-bench/run_bench.py 
Ran commands1 
Edit/tmp/gameforms-bench/run_bench.py 
Ran commands3 
