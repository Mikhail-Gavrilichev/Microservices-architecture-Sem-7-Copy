Редактировать
repo/checking-service/frontend/checking.js
× 2

Выполнены команды
3
Тест сессии упал только на межреалмном deepStrictEqual. Заменяю на проверку ключей и перезапускаю.


Выполнены команды
2
Коммит 3 (f54c896). Далее полная выгрузка каталога: фильтрация по команде/игре/задаче на стороне «Листка» в EF-запросе, «Вердикт» передаёт команду только из проверенной сессии.


Отредактированные файлы
3
FormsController.cs
ПРОСТОЙ

Выполнены команды
2
Добавляю тест каталога на стороне «Вердикта»: команда берётся из сессии, подмена ?teamId= игнорируется, провайдер получает отфильтрованный запрос.

Написал
repo/checking-service/CheckingService.Tests/CatalogFilteringTests.cs
83 строки
открыть
CatalogFilteringTests.cs
ПРОСТОЙ
использование System.Net; использование System.Net.Http.Headers; использование System.Net.Http.Json; используя System.Text.Json; использование Microsoft.AspNetCore.Builder; использование Microsoft.AspNetCore.Hosting; использование Microsoft.AspNetCore.Hosting.Server; использование Microsoft.AspNetCore.Hosting.Server.Features; использование Microsoft.AspNetCore.Http; использование Microsoft.Extensions.DependencyInjection; использование Xunit; пространство имен CheckingService.Tests; // Каталог форм: «Вердикт» не выгружает весь каталог «Листка», а передаёт команду // из проверенной сессии; фильтрация качества на стороне «Листка». public class CatalogFilteringTests { private static readonly CheckingService.Services.IssuedForm[] All = { new(101, 1, "Игра", "team-1", 5, "Условие 5"), new(102, 1, "Игра", "team-2", 5, "Условие 5"), new(103, 2, "Игра 2", "team-1", 6, "Условие 6"), }; [Fact] public async Task Catalog_RequestsOnlyAuthenticatedTeam_AndIgnoresSpoofedTeamId() { var seenQueries = new List<string>(); var builder = WebApplication.CreateBuilder(); builder.WebHost.UseUrls("http://127.0.0.1:0"); var provider = builder.Build(); provider.MapGet("/api/forms/issued", (HttpContext context) => { seenQueries.Add(context.Request.QueryString.ToString()); var q = context.Request.Query; var result = All.Where(f => (!q.TryGetValue("teamId", out var team) || f.TeamId == team.ToString()) && (!q.TryGetValue("gameId", out var game) || f.GameId == int.Parse(game.ToString())) && (!q.TryGetValue("taskId", out var task) || f.TaskId == int.Parse(task.ToString())) && (!q.TryGetValue("formId", out var form) || f.FormId == int.Parse(form.ToString()))).ToArray(); return Results.Json(result); }); provider.MapGet("/api/tasks/{id:int}", (int id) => Results.Json(new CheckingService.Services.TaskReference("42", "Условие задач", 7))); await provider.StartAsync(); var address = provider.Services.GetRequiredService<IServer>().Features .Get<IServerAddressesFeature>()!.Addresses.Single(); await using var providerDisposable = provider; await using var app = await TestApp.CreateDatabase(); Environment.SetEnvironmentVariable("TeamAuthentication__Mode", "Keys"); Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", "secret-one-012345678901234567890123456789"); Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", "secret-two-012345678901234567890123456789"); try { using var http = app.Start(gameFormsUrl:адрес); используя var team1 = app.CreateAnonymousClient(); team1.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-one-012345678901234567890123456789"); var catalog = await team1.GetFromJsonAsync<JsonElement>("/api/catalog/forms"); Assert.Equal(2, catalog.GetArrayLength()); Assert.All(catalog.EnumerateArray(), f => Assert.Equal("team-1", f.GetProperty("teamId").GetString())); Assert.Contains(seenQueries, q => q.Contains("teamId=team-1")); // Подмена параметра в запросе участника не меняет команду из проверенной сессии. var spoofed = await team1.GetFromJsonAsync<JsonElement>("/api/catalog/forms?teamId=team-2"); Assert.Equal(2, подделано.GetArrayLength()); Assert.All(spoofed.EnumerateArray(), f => Assert.Equal("team-1", f.GetProperty("teamId").GetString())); Assert.DoesNotContain(seenQueries, q => q.Contains("teamId=team-2")); } Наконец { Environment.SetEnvironmentVariable("TeamAuthentication__Mode", null); Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", null); Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", null); } } }нулевой); } } }нулевой); } } }
Открыть

Выполнены команды
2
Коммит 4 (1c5e5d8). Теперь согласованность файлов фото и БД: периодическая сверка orphan-файлов с grace-периодом против параллельных загрузок + атомарная запись через temp-файл.


Отредактированные файлы
5
TestApp.cs
ПРОСТОЙ
CheckDispatcher.cs
ПРОСТОЙ
PhotosController.cs
ПРОСТОЙ
using CheckingService.Security; using CheckingService.Services; using Microsoft.AspNetCore.Mvc; namespace CheckingService.Controllers; // Ручной запуск той же сверки, которая периодически выполняет QueueRecoveryService. [ApiController] [Route("api/photos")] [RequireOrganizerKey] public class PhotosController(CheckingWorkflow workflow) : ControllerBase { [HttpPost("cleanup")] public async Task<IActionResult> Cleanup(CancellationToken cancellationToken) { var graceMinutes = HttpContext.RequestServices .GetRequiredService<IConfiguration>().GetValue("PhotoCleanupGraceMinutes", 10.0); if (!double.IsFinite(graceMinutes) || graceMinutes < 0) graceMinutes = 10; var deleted = await workflow.CleanupOrphanPhotos(TimeSpan.FromMinutes(graceMinutes), cancellationToken); return Ok(new { Deleted = deleted, GraceMinutes = graceMinutes }); } }
Открыть
CheckingWorkflow.cs
ПРОСТОЙ
PhotoStorage.cs
ПРОСТОЙ
Пишу тест сверки: подтверждённая версия сохраняется, старый orphan удаляется, свежий файл параллельной загрузки не трогается, повтор идемпотентен.

Написал
repo/checking-service/CheckingService.Tests/PhotoCleanupTests.cs
79 строк
открыть
PhotoCleanupTests.cs
ПРОСТОЙ
использование System.Net; использование System.Net.Http.Json; используя System.Text.Json; использование CheckingService.Models; использование Microsoft.EntityFrameworkCore; использование Xunit; пространство имен CheckingService.Tests; // Аварийное завершение между файлом и БД: сверка реставрации только неподтверждённые // и достаточно старые файлы, подтверждённые версии не трогает. общественный класс PhotoCleanupTests {частная статическая строка PhotoPath (приложение TestApp, имя строки) => Path.Combine (app.ContentRoot, «фотографии», имя); Private static void WritePhoto(TestApp app, string name, DateTime LastWriteUtc) { Directory.CreateDirectory(Path.Combine(app.ContentRoot, "photos")); File.WriteAllBytes(PhotoPath(приложение, имя), новый байт[] { 1, 2, 3 }); File.SetLastWriteTimeUtc(PhotoPath(app, name), lastWriteUtc); } [Fact] public async Task Cleanup_RemovesOrphansFromCrashPoints_KeepsConfirmedAndFresh_AndIsRepeatable() { await using var app = await TestApp.CreateDatabase(); var submission = await app.AddSubmission(SubmissionStatus.PhotoAttached); await using (var db = app.Db()) { var row = await db.Submissions.SingleAsync(s => s.Id == submission.Id); row.PhotoPath = "confirmed.png"; db.SubmissionPhotoVersions.Add(new SubmissionPhotoVersion { SubmissionId = submission.Id, FileName = "confirmed.png", CreatedAt = DateTime.UtcNow }); ждут db.SaveChangesAsync(); } вар старый = DateTime.UtcNow.AddHours(-2); WritePhoto(приложение, "confirmed.png", старый); // Точка 1: файл создан, запись версии не зафиксирована (процесс упал). WritePhoto(app, "orphan-before-commit.png", old); // Точка 2: записана новая версия, старый файл не удалось удалить после фиксации. WritePhoto(app, "orphan-after-commit.png", старый); // Свежий файл параллельной загрузки ещё не связан с БД — сверка обязала его сохранить. WritePhoto(приложение, "inflight.png", DateTime.UtcNow); используя var http = app.Start(); var first = await http.PostAsync("/api/photos/cleanup", content: null); Assert.Equal(HttpStatusCode.OK, first.StatusCode); var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>(); Assert.Equal(2, firstBody.GetProperty("deleted").GetInt32()); Assert.True(File.Exists(PhotoPath(app, "confirmed.png"))); Assert.True(File.Exists(PhotoPath(app, "inflight.png"))); Assert.False(File.Exists(PhotoPath(app, "orphan-before-commit.png"))); Assert.False(File.Exists(PhotoPath(app, "orphan-after-commit.png"))); // Подтверждаемая версия по-прежнему доступна участнику. var preview = await http.GetAsync($"/api/submissions/{submission.Id}/photo?version=confirmed.png"); Assert.Равно(HttpStatusCode.OK, просмотр.StatusCode); // Повторная сверка безопасна и ничего не удалено. var второй = ждут http.PostAsync("/api/photos/cleanup", content: null); Assert.Equal(0, (ожидайте секунду.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deleted").GetInt32()); // Когда параллельная загрузка завершена или прервана, файл тоже будет преобразован. File.SetLastWriteTimeUtc(PhotoPath(app, "inflight.png"), старый); var третий = ожидайте http.PostAsync("/api/photos/cleanup", content: null); Assert.Equal(1, (await third.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deleted").GetInt32()); Assert.False(File.Exists(PhotoPath(app, "inflight.png"))); Assert.True(File.Exists(PhotoPath(app, "confirmed.png"))); // Без подключения организатора сверка не запускается. Assert.Equal(HttpStatusCode.Unauthorized, (await app.CreateAnonymousClient().PostAsync("/api/photos/cleanup", content: null)).StatusCode); } }
Открыть

Выполнены команды
2
Коммит 5 (0a53073). Теперь кэш печати между репликами: валидация подписи комплекта по общей БД при каждом HIT, без Redis и без схемы.


Отредактированные файлы
2
PrintService.cs
ПРОСТОЙ

Выполнены команды
3
Коммит 6 (6f0489f). Теперь идемпотентность ручного приёма: ключ на самой записи Submission (без новой таблицы), replay без обращений к «Листку», хэш фото для проверки совпадения данных.


Выполнены команды
1

Исследовано
1 просмотр
Читать
AppDbContextModelSnapshot.cs

Выполнены команды
2
Скрипт правки упёрся в несовпадение текста. Смотрю фактический фрагмент CreateManual.


Выполнены команды
1

Отредактированные файлы
2
ManualSubmissionsController.cs
ПРОСТОЙ
CheckingWorkflow.Manual.cs
ПРОСТОЙ
Бэкенд идемпотентности готов. Добавляю ключ на frontend ручной формы: генерируется один раз на операцию, сохраняется при ошибке сети, сбрасывается после успеха.


Отредактированные файлы
2
ManualIdempotencyTests.cs
ПРОСТОЙ
использование System.Net; использование System.Net.Http.Headers; использование System.Net.Http.Json; используя System.Text.Json; использование Microsoft.AspNetCore.Builder; использование Microsoft.AspNetCore.Hosting; использование Microsoft.AspNetCore.Hosting.Server; использование Microsoft.AspNetCore.Hosting.Server.Features; использование Microsoft.AspNetCore.Http; использование Microsoft.Extensions.DependencyInjection; использование Microsoft.EntityFrameworkCore; использование SkiaSharp; использование Xunit; пространство имен CheckingService.Tests; // Потеря получения ответа на ручное получение: повторение с тем же ключом возвращает исходную // квитанцию ​​без обращения к «Листку» и без второй работы. общественный класс ManualIdempotencyTests {частный статический байт [] Png () {с использованием var растрового изображения = новый SKBitmap (32, 32); bitmap.Erase(SKColors.Gray); using var image = SKImage.FromBitmap(bitmap); return image.Encode(SKEncodedImageFormat.Png, 100).ToArray(); } private static MultipartFormDataContent Form(string answer, string idempotencyKey) { var content = new MultipartFormDataContent { { new StringContent("team-1"), "teamId" }, { new StringContent("1"), "gameId" }, { new StringContent("5"), "taskId" }, { new StringContent(answer), "answer" }, { new StringContent("Бланк повреждён"), "note" }, { new StringContent(idempotencyKey), "idempotencyKey" } }; var file = new ByteArrayContent(Png()); file.Headers.ContentType = new MediaTypeHeaderValue("image/png"); content.Add(file, "photo", "broken.png"); return content; } [Fact] public async Task LostResponseRetryWithSameKey_ReturnsOriginalReceipt_WithoutGameForms() { var builder = WebApplication.CreateBuilder(); builder.WebHost.UseUrls("http://127.0.0.1:0"); var provider = builder.Build(); provider.MapGet("/api/forms/issued", (int? formId, string? teamId, int? gameId, int? taskId) => Results.Json(new[] { new CheckingService.Services.IssuedForm(101, 1, "Игра", "team-1", 5, "Условие") })); provider.MapGet("/api/tasks/5", () => Results.Json(new CheckingService.Services.TaskReference("42", "Условие задач", 7))); await provider.StartAsync(); var address = provider.Services.GetRequiredService<IServer>().Features .Get<IServerAddressesFeature>()!.Addresses.Single(); await using var app = await TestApp.CreateDatabase(); using var http = app.Start(gameFormsUrl: address); using var firstForm = Form("42", "manual-op-1"); var first = await http.PostAsync("/api/manual/submissions", firstForm); Assert.Equal(HttpStatusCode.Created, first.СтатусКод); var firstBody = await first.Content.ReadFromJsonAsync<JsonElement>(); var submitId = firstBody.GetProperty("отправка").GetProperty("id").GetInt32(); var checkId = firstBody.GetProperty("checkId").GetInt32(); // Другой ключ для той же формы: это уже другая операция — упоминается конфликт. используя varotherForm = Form("42", "manual-op-other"); Assert.Equal(HttpStatusCode.Conflict, (ожидайте http.PostAsync("/api/manual/submissions",otherForm)).StatusCode); // «Листок» становится недоступен, оператор повторяет тот же запрос. ждут поставщика.DisposeAsync(); используя var retryForm = Form("42", "manual-op-1"); var retry = ожидайте http.PostAsync("/api/manual/submissions", retryForm); Assert.Equal(HttpStatusCode.OK, retry.StatusCode); вар retryBody = ждут повтора.Content.ReadFromJsonAsync<JsonElement>(); Assert.Equal(submissionId, retryBody.GetProperty("отправка").GetProperty("id").GetInt32()); Assert.Equal(checkId, retryBody.GetProperty("checkId").GetInt32()); // Тот же ключ с другими данными — не чужая квитанция, конфликт. используя var mismatchedForm = Form("43", "manual-op-1"); Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsync("/api/manual/submissions", mismatchedForm)).StatusCode); // Новый ключ без «Листка» не может выполниться. using var unknownForm = Form("42", "manual-op-new"); Assert.Equal(HttpStatusCode.BadGateway, (await http.PostAsync("/api/manual/submissions", unknownForm)).StatusCode); await using var db = app.Db(); Assert.Equal(1, await db.Submissions.CountAsync()); Assert.Equal(1, await db.CheckRequests.CountAsync()); } }ReadFromJsonAsync<JsonElement>(); Assert.Equal(submissionId, retryBody.GetProperty("отправка").GetProperty("id").GetInt32()); Assert.Equal(checkId, retryBody.GetProperty("checkId").GetInt32()); // Тот же ключ с другими данными — не чужая квитанция, конфликт. используя var mismatchedForm = Form("43", "manual-op-1"); Assert.Equal(HttpStatusCode.Conflict, (ожидайте http.PostAsync("/api/manual/submissions", mismatchedForm)).StatusCode); // Новый ключ без «Листки» не может быть настроен. используя varknownForm = Form("42", "manual-op-new"); Assert.Equal(HttpStatusCode.BadGateway, (await http.PostAsync("/api/manual/submissions", unknownForm)).StatusCode); await using var db = app.Db(); Assert.Equal(1, await db.Submissions.CountAsync()); Assert.Equal(1, await db.CheckRequests.CountAsync()); } }ReadFromJsonAsync<JsonElement>(); Assert.Equal(submissionId, retryBody.GetProperty("отправка").GetProperty("id").GetInt32()); Assert.Equal(checkId, retryBody.GetProperty("checkId").GetInt32()); // Тот же ключ с другими данными — не чужая квитанция, конфликт. используя var mismatchedForm = Form("43", "manual-op-1"); Assert.Equal(HttpStatusCode.Conflict, (ожидайте http.PostAsync("/api/manual/submissions", mismatchedForm)).StatusCode); // Новый ключ без «Листки» не может быть настроен. используя varknownForm = Form("42", "manual-op-new"); Assert.Equal(HttpStatusCode.BadGateway, (await http.PostAsync("/api/manual/submissions", unknownForm)).StatusCode); await using var db = app.Db(); Assert.Equal(1, await db.Submissions.CountAsync()); Assert.Equal(1, await db.CheckRequests.CountAsync()); } }
Открыть
events.js
JS

Выполнены команды
2
Тест replay зелёный. Добавляю проверку ключа в существующий frontend-тест ручного ввода и коммичу.


Выполнены команды
1
Коммит 7 (b23b921). Теперь снятые работы судьи: authoritative-обновление пула при fetch, локально завершённая история не удаляется.


Редактировать
repo/checking-service/frontend/checking.js
× 2
checking.js
JS

Выполнены команды
2
Коммит 8 (97ffa87). Далее доступ к старым результатам: серверная пагинация + поиск по решению на /api/results (без параметров — прежний массив), кнопки страниц на экране организатора.


Редактировать
repo/checking-service/CheckingService/Controllers/ResultsController.cs
ResultsController.cs
ПРОСТОЙ

Выполнены команды
1
Написал
repo/checking-service/CheckingService.Tests/ResultsPaginationTests.cs
75 строк
открыть
ResultsPaginationTests.cs
ПРОСТОЙ
использование System.Net; использование System.Net.Http.Json; используя System.Text.Json; использование CheckingService.Models; использование Microsoft.EntityFrameworkCore; использование Xunit; пространство имен CheckingService.Tests; // Старая история результатов: серверная пагинация и поиск по решению // о самых ранних результатах, доступных для одиночной перепроверки. общественный классResultPaginationTests {[Факт] общественная асинхронная задача OldestResult_IsReachableByPaginationAndSearch_AndCanBeRechecked() {ожидайте использования var app = ждем TestApp.CreateDatabase(); дождитесь использования (var db = app.Db()) {var submits = new List<Submission>(); for (var i = 0; i < 101; i++) { submissions.Add(new Submission { TeamId = "team-1", GameName = "Игра", GameId = 1, FormId = 900 + i, TaskId = 5, Answer = "42", TaskCondition = "Условие", CorrectAnswer = "42", TaskPoints = 7, TaskPointsCaptured = true, Status = SubmissionStatus.Completed }); } db.Submissions.AddRange(submissions); await db.SaveChangesAsync(); var checks = submissions.Select(s => new CheckRequest { SubmissionId = s.Id, Status = CheckStatus.Completed, CompletedAt = DateTime.UtcNow }).ToList(); db.CheckRequests.AddRange(checks); ждут db.SaveChangesAsync(); db.CheckResults.AddRange(checks.Select(c => new CheckResult { CheckRequestId = c.Id, IsCorrect = true, PointsAwarded = 7 })); ждут db.SaveChangesAsync(); } с помощью var http = app.Start(); // Совместимость: без параметров прежний массив полный. var all = await http.GetFromJsonAsync<JsonElement>("/api/results"); Assert.Equal(101, all.GetArrayLength()); var page2 = await http.GetFromJsonAsync<JsonElement>("/api/results?page=2&pageSize=100"); Assert.Equal(101, page2.GetProperty("totalCount").GetInt32()); Assert.Equal(2, page2.GetProperty("page").GetInt32()); var oldest = Assert.Single(page2.GetProperty("items").EnumerateArray()); var oldestCheckId = oldest.GetProperty("checkRequestId").GetInt32(); var oldestSubmissionId = oldest.GetProperty("submissionId").GetInt32(); Assert.Equal(all.EnumerateArray().Last().GetProperty("id").GetInt32(), oldest.GetProperty("id").GetInt32()); var searched = await http.GetFromJsonAsync<JsonElement>( $"/api/results?submissionId={oldestSubmissionId}"); Assert.Equal(1, searched.GetProperty("totalCount").GetInt32()); Assert.Equal(oldestCheckId, searched.GetProperty("items").EnumerateArray().First().GetProperty("checkRequestId").GetInt32()); // Одиночная перепроверка предыдущего результата работает. var recheck = await http.PostAsJsonAsync($"/api/checks/{oldestCheckId}/recheck", new { moderatorComment = "Апелляция старого результата" }); Assert.Equal(HttpStatusCode.OK, перепроверить.StatusCode); var newCheck = ожидайте повторной проверки.Content.ReadFromJsonAsync<JsonElement>(); Assert.Equal("В очереди", newCheck.GetProperty("статус").GetString()); Assert.Equal(2, newCheck.GetProperty("попытка").GetInt32()); } }
Открыть

Выполнены команды
2
В harness-контексте нет URLSearchParams — добавляю его в имитацию браузера теста.


Выполнены команды
3
Коммит 9 (12387bf). Теперь массовая перепроверка: одна блокирующая выборка всех решений задачи, пакетные чтения проверок/результатов и одно сохранение вместо запросов на каждую работу.


Отредактированные файлы
2
BulkRecheckConcurrencyTests.cs
ПРОСТОЙ
использование System.Net; использование System.Net.Http.Json; используя System.Text.Json; использование CheckingService.Models; использование Microsoft.EntityFrameworkCore; использование Xunit; пространство имен CheckingService.Tests; // Массовая и одиночная перепроверка конкурирует за одну работу в PostgreSQL: // в любом порядке завершается ровно одна новая активная проверка решения. общественный класс BulkRecheckConcurrencyTests {[Факт] общественная асинхронная задача BulkAndSingleRecheckRace_CreatesExactlyOneActiveRecheckPerSubmission () {ждем с помощью var app = ждем TestApp.CreateDatabase (); константное число = 50; дождитесь использования (var db = app.Db()) {var submits = new List<Submission>(); for (var i = 0; i < count; i++) { submissions.Add(new Submission { TeamId = "team-1", GameName = "Игра", GameId = 1, FormId = 1000 + i, TaskId = 5, Answer = "42", TaskCondition = "Условие", CorrectAnswer = "42", TaskPoints = 7, TaskPointsCaptured = true, Status = SubmissionStatus.Completed }); } db.Submissions.AddRange(submissions); await db.SaveChangesAsync(); var checks = submissions.Select(s => new CheckRequest { SubmissionId = s.Id, Status = CheckStatus.Completed, CompletedAt = DateTime.UtcNow }).ToList(); db.CheckRequests.AddRange(checks); ждут db.SaveChangesAsync(); db.CheckResults.AddRange(checks.Select(c => new CheckResult { CheckRequestId = c.Id, IsCorrect = true, PointsAwarded = 7 })); ждут db.SaveChangesAsync(); // Цель одиночной гонки — первое решение. вар targetCheckId = проверяет [0].Id; вар targetSubmissionId = submits[0].Id; используя var http = app.Start(); var Bulk = http.PostAsJsonAsync("/api/checks/recheck-task", new { TaskId = 5, moderatorComment = "Массовая перепроверка" }); var single = http.PostAsJsonAsync($"/api/checks/{targetCheckId}/recheck", new { moderatorComment = "Одиночная перепроверка" }); вар BulkResponse = ожидание массовой загрузки; вар SingleResponse = ожидание сингла; Assert.Equal(HttpStatusCode.OK, BulkResponse.StatusCode); Assert.True(singleResponse.StatusCode — HttpStatusCode.OK или HttpStatusCode.Conflict, $"Неожиданный статус одиночной проверки: {singleResponse.StatusCode}"); var BulkBody = ждут BulkResponse.Content.ReadFromJsonAsync<JsonElement>(); var BulkCount = BulkBody.GetProperty("requeued").GetInt32(); Assert.True(bulkCount — это количество или количество — 1,$"requeued={bulkCount}"); await using var verify = app.Db(); var targetChecks = await verify.CheckRequests.AsNoTracking() .Where(c => c.SubmissionId == targetSubmissionId).ToListAsync(); Assert.Equal(2, targetChecks.Count); Assert.Single(targetChecks, c => c.Attempt == 2 && c.Status == CheckStatus.Queued); Assert.All(await verify.Submissions.AsNoTracking().Where(s => s.TaskId == 5).ToListAsync(), s => Assert.Equal(SubmissionStatus.AcceptedForChecking, s.Status)); Assert.Equal(count, await verify.CheckRequests.AsNoTracking().CountAsync(c => c.Attempt == 2)); } } }
Открыть
CheckingWorkflow.Jury.cs
ПРОСТОЙ

Выполнены команды
1
Гонка массовой и одиночной перепроверки проходит. Замеряю фактическое время на 50/500 работ временным тестом (не в коммит) для честного отчёта.


Выполнены команды
2
Коммит 10 (23621ae), замер зафиксирован для отчёта. Теперь декодирование фото: проверка до транзакции под семафором на 2 параллельных декодирования, повторная проверка состояния под блокировкой.


Выполнены команды
1
Написал
repo/checking-service/CheckingService.Tests/PhotoDecodeLimitTests.cs
106 строк
открыть
PhotoDecodeLimitTests.cs
ПРОСТОЙ
использование System.Net; использование System.Net.Http.Headers; использование CheckingService.Models; использование Microsoft.EntityFrameworkCore; использование SkiaSharp; использование Xunit; пространство имен CheckingService.Tests; // Загрузка фото: декодирование вынесено до блокировки строки; параллельные загрузки // передают корректно, недопустимые файлы отклоняются, состояние, изменённое // к моменту сохранения, снова затем под блокировку. общественный класс PhotoDecodeLimitTests {частный статический байт [] Png (int size = 48) {с использованием var растрового изображения = новый SKBitmap (размер, размер); растровое изображение.Стереть(SKColors.Blue); используя var image = SKImage.FromBitmap(растровое изображение); return image.Encode(SKEncodedImageFormat.Png, 100).ToArray(); } private static MultipartFormDataContent Photo(byte[] bytes, string fileName, int formId) { var content = new MultipartFormDataContent(); var file = new ByteArrayContent(bytes); file.Headers.ContentType = new MediaTypeHeaderValue("image/png"); content.Add(file, "file", fileName); content.Add(new StringContent(formId.ToString()), "photoFormId"); return content; } [Fact] public async Task ParallelValidUploads_AllSucceed_WithCorrectVersions() { await using var app = await TestApp.CreateDatabase(); var submissions = new List<Submission>(); for (var i = 0; i < 4; i++) submissions.Add(await app.AddSubmission(formId: 3000 + i)); using var http = app.Start(); var tasks = submissions.Select(async s => { using var content = Photo(Png(), "photo.png", s.FormId); return await http.PostAsync($"/api/submissions/{s.Id}/photo", content); }).ToList(); var responses = await Task.WhenAll(tasks); Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode)); await using var db = app.Db(); foreach (var s in submissions) { var saved = await db.Submissions.AsNoTracking().SingleAsync(x => x.Id == s.Id); Assert.Equal(SubmissionStatus.PhotoAttached, saved.Status); Assert.NotNull(saved.PhotoPath); Assert.True(File.Exists(Path.Combine(app.ContentRoot, "photos", saved.PhotoPath!))); } } [Fact] public async Task InvalidFormatAndOversize_AreRejectedAndMarkPhotoInvalid() { await using var app = await TestApp.CreateDatabase(); var badFormat = await app.AddSubmission(formId: 3101); var oversize = await app.AddSubmission(formId: 3102); using var http = app.Start(); используя (var content = Photo("not-an-image"u8.ToArray(), "photo.png", badFormat.FormId)) Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync($"/api/submissions/{badFormat.Id}/photo", content)).StatusCode); using (var content = Photo(new byte[8_000_001], "photo.png", oversize.FormId)) Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsync($"/api/submissions/{oversize.Id}/photo", content)).StatusCode); await using var db = app.Db(); Assert.Equal(SubmissionStatus.PhotoInvalid, (await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == badFormat.Id)).Status); Assert.Equal(SubmissionStatus.PhotoInvalid, (await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == oversize.Id)).Status); } [Факт] public async Task UploadAfterStateChanged_IsRejectedUnderLock_WithoutSavingFileOrMarkingInvalid() {ждём использования var app = ждем TestApp.CreateDatabase(); // Решение, уже принятое при проверке: загрузка в любом случае запрещена. // Проверка производительности после декодирования под блокировку строки. вар принят = ждут app.AddSubmission(SubmissionStatus.AcceptedForChecking, formId: 3103); используя var http = app.Start(); var photosDir = Path.Combine(app.ContentRoot, «фотографии»); var filesBefore = Directory.Exists(photosDir)? Directory.GetFiles(photosDir).Длина: 0; используя var content = Photo(Png(), "photo.png", Accepted.FormId); Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsync($"/api/submissions/{accepted.Id}/photo", content)).StatusCode); await using var db = app.Db(); var saved = await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == accepted.Id); Assert.Equal(SubmissionStatus.AcceptedForChecking, saved.Status); Assert.Null(saved.PhotoPath); var filesAfter = Directory.Exists(photosDir) ? Directory.GetFiles(photosDir).Length : 0; Assert.Equal(filesBefore, filesAfter); } }ContentRoot, "photos"); var filesBefore = Directory.Exists(photosDir) ? Directory.GetFiles(photosDir).Length : 0; using var content = Photo(Png(), "photo.png", accepted.FormId); Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsync($"/api/submissions/{accepted.Id}/photo", content)).StatusCode); await using var db = app.Db(); var saved = await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == accepted.Id); Assert.Equal(SubmissionStatus.AcceptedForChecking, saved.Status); Assert.Null(saved.PhotoPath); var filesAfter = Directory.Exists(photosDir) ? Directory.GetFiles(photosDir).Length : 0; Assert.Equal(filesBefore, filesAfter); } }ContentRoot, "photos"); var filesBefore = Directory.Exists(photosDir) ? Directory.GetFiles(photosDir).Length : 0; using var content = Photo(Png(), "photo.png", accepted.FormId); Assert.Equal(HttpStatusCode.Conflict, (await http.PostAsync($"/api/submissions/{accepted.Id}/photo", content)).StatusCode); await using var db = app.Db(); var saved = await db.Submissions.AsNoTracking().SingleAsync(s => s.Id == accepted.Id); Assert.Equal(SubmissionStatus.AcceptedForChecking, saved.Status); Assert.Null(saved.PhotoPath); var filesAfter = Directory.Exists(photosDir) ? Directory.GetFiles(photosDir).Length : 0; Assert.Equal(filesBefore, filesAfter); } }
Открыть

Выполнены команды
2
Коммит 11 (c397371). Последний пункт: удаляю game-publish-lock.patch — все его добавленные строки дословно присутствуют в HEAD, а LockGame с тех пор расширен.


Выполнены команды
1
Все 12 пунктов реализованы отдельными коммитами. Финальная проверка по разделу 9: сборка обоих сервисов, полные suites, frontend, проверка Compose/YAML и git diff от базового коммита.


Выполнены команды
5
Полные прогоны зелёные: GameForms 39/39, Checking 59/59, frontend 20/20 и 7/7. Пишу итоговый отчёт по разделу 10 и собираю ZIP.

Написал
repo/REVIEW-FIXES-REPORT.md
253 строки
открыть
Отчёт: комплексная доработка «Листка» и «Вердикта» по отзыву
MD
Отчёт: комплексная доработка «Листка» и «Вердикта» по отзыву
Основание: ветка development, проверенный commit 89fb654f03455246384661ea6b1efc3a68836082
(base 51f63a346f5fc9b29197e883a1eee2490f77943d). Каждое исправление — отдельный коммит:

Коммит	Исправление
08aa040	P1 Разделение полномочий жюри и организатора
1ae1b7e	P1 Запрет генерации комплектов без опубликованных задач
f54c896	P1 Очистка данных при завершении/смене сессии
1c5e5d8	P2 Фильтрация каталога форм на стороне «Листка»
0a53073	P2 Согласованность файлов фотографий и БД после аварийного завершения
6f0489f	P2 Согласованность кэша печати между репликами
b23b921	P2 Идемпотентность ручного приёма
97ffa87	P2 Удаление снятых назначений из активного списка судьи
12387bf	P2 Пагинация и поиск истории результатов
23621ae	P2 Пакетная массовая перепроверка
c397371	P2 Декодирование фото до блокировки, лимит параллельности
7f4bcac	Удаление полностью отражённого game-publish-lock.patch
SHA кодовых исправлений: 7f4bcacef9b8fe67431375ea47356852249b3225
(этот отчёт добавлен следующим документационным коммитом; итоговый HEAD — git log -1 в архиве).

Архитектура сохранена: два сервиса, две БД, HTTP между ними, снимок задания и баллов в «Вердикте»,
очередь и диспетчер без изменений по смыслу. Redis, новые сервисы/очереди/таблицы не вводились.
Единственная новая миграция — две колонки на существующих Submissions для идемпотентности ручного ввода.

1. P1. Разделение полномочий жюри и организатора
Риск: браузер жюри запрашивал ключ организатора по 401; сервер принимал JudgeId из запроса —
полномочия ролей смешаны, личность судьи не аутентифицирована.
Причина подтверждена: да. app.js для не-участника просил X-Organizer-Key; Accept/Decline/Complete
и GET /judges/{id}/checks доверяли JudgeId из браузера; ChecksController/JudgesController целиком
закрыты ключом организатора.
Решение: по образцу существующего режима командных ключей (TeamAuthentication:Keys) добавлен
JudgeAuthentication:Mode=Demo|Keys и JudgeAuthentication:Keys:<judgeId>=<секрет ≥32 симв.>.
Новый RequireJudgeKeyAttribute: в Keys судья аутентифицируется только собственным ключом
(X-Judge-Key или Bearer), сервер кладёт judgeId в аутентифицированный контекст; несовпадение
с JudgeId в теле/маршруте — 403. Операции судьи: GET /judges/me, GET /judges/{id}/checks,
accept/decline/complete, чтение своей проверки и её фото. Организаторские операции
(очередь, назначение, эскалация, перепроверки, судьи, результаты, ручной ввод) — только
RequireOrganizerKey, как раньше. GET /judges: судья видит только себя, организатор — всех.
Frontend: роли judge/senior запрашивают и хранят собственный verdict.judgeApiKey, роль не определяет
ключ организатора; loadCheck сначала пробует /judges/me. В Demo-режиме (только локальная демонстрация,
с предупреждением при старте) сохранено прежнее поведение для совместимости тестов и демо;
для турнира требуется JudgeAuthentication:Mode=Keys (проброшен в Compose как JUDGE_AUTH_MODE).
Минимальность: расширён существующий механизм ключей и атрибутов авторизации; пользователей/паролей нет.
Тест: JudgeAuthorizationTests.JudgeInKeysMode_SeesOnlyOwnWork_CannotSpoofOrActAsOrganizer —
два судьи в Keys: видят только свои работы, подмена id в URL/теле — 403, организаторские операции судьи — 401,
ключ организатора для операций судьи в Keys — 401, организатор сохраняет очередь/результаты/список судей,
аноним и неверный ключ — 401. Плюс существующие CheckAuthorizationTests (Demo) — зелёные.
Остаточный риск: в Demo-режиме JudgeId по-прежнему из запроса (явно помечено предупреждением в логе и README-конфиге);
секреты судей задаются окружением, ротация — перезапуск с новым значением.
2. P1. Запрет генерации комплектов без опубликованных задач
Риск: комплекты генерировались для игры без опубликованных задач, после чего задачи нельзя
было ни создать, ни опубликовать — тупиковое состояние.
Причина подтверждена: да, в GenerateSets проверялись только статус игры и отсутствие комплектов.
Решение: внутри той же транзакции и под той же LockGame добавлена проверка
EXISTS (задача Published и GameId совпадает), иначе 409. Существующие проверки сохранены.
Минимальность: одна проверка в существующей транзакции; нового механизма блокировок нет.
Тест: GenerateSets_WithoutPublishedTasks_IsRejected_ThenSucceedsAfterPublish (отклонение → публикация задачи → успешная генерация)
и ParallelPublishTaskAndGenerateSets_LeavesConsistentState (гонка публикации и генерации на PostgreSQL —
допустимы только два целостных исхода). Два старых теста, генерировавших комплекты без задач
(GeneratedSets_LockGameRulesTasksAndNewTasks, CatalogPages), адаптированы: сначала публикуется задача
(утверждения про блокировки не изменены).
Остаточный риск: нет.
3. P1. Очистка данных команды при завершении/смене сессии
Риск: после выхода в состоянии оставались список работ и каталог; запоздавший async-ответ
мог обновить экран новой команды данными предыдущей.
Причина подтверждена: да, logout() чистил только ключ команды, Object URL и часть состояния жюри.
Решение: введён state.sessionGeneration; logout() и startSession() увеличивают поколение
и вызывают clearSessionData() (работы, каталог, результаты, очередь, судьи, пул жюри, превью и история фото,
pending photo/file, DOM-списки и форма отправки). Загрузчики loadParticipant/loadOrganizer/loadCheck/fetchServerWork
и кэш Object URL фото применяют ответ только если поколение не изменилось (не полагаясь на AbortController).
Минимальность: один счётчик и одна функция очистки; запросы не перестраивались.
Тест: три frontend-сценария в judge-workflow.test.js: полный logout-сброс состояния и DOM;
запоздавший успешный ответ team-1 игнорируется после входа team-2, свежий ответ применяется;
ошибка старого запроса после смены сессии не показывает старые данные.
Остаточный риск: in-flight POST-операции (например, отправка фото) начатой сессии не отменяются —
применяется только к загрузкам списков, как требовалось замечанием.
4. P2. Полная выгрузка каталога форм
Риск: «Вердикт» получал все выданные формы всех команд и фильтровал в памяти; ответ рос с чужими формами.
Причина подтверждена: да (CatalogController фильтровал после загрузки; ручной ввод брал весь каталог).
Решение: GET /api/forms/issued в «Листке» принимает teamId/gameId/taskId и применяет их в EF-запросе
до проекции/материализации. «Вердикт» передаёт команду только из проверенной сессии (RequireTeam Items;
параметр ?teamId= от участника игнорируется): каталог — по команде сессии; ручной поиск — команда+игра+задача;
submit — форма+команда+игра+задача. Фильтрация в памяти из «Вердикта» убрана.
Минимальность: расширен существующий endpoint и клиент; контракт без фильтров прежний.
Тест: GameForms: IssuedForms_AreFilteredByTeamGameAndTask_InDatabaseQuery (две команды, выдача второй не увеличивает
ответ первой; фильтры по задаче и чужой игре). Checking: CatalogFilteringTests (провайдер фиксирует, что запрос уходит
с teamId из сессии; подмена ?teamId=team-2 игнорируется). Плюс существующий реальный контрактный тест
Submit_CallsGameForms_AcceptsIssuedForm_ReplaysReceipt с настоящим процессом «Листка» — зелёный.
Остаточный риск: без фильтров endpoint по-прежнему может вернуть весь каталог (совместимость и внутреннее/server-to-server использование).
5. P2. Согласованность файлов фотографий и записей БД после аварийного завершения
Риск: файл, созданный до commit, оставался orphan'ом; старые файлы после commit могли не удалиться
при падении процесса, и лимит версий в БД не ограничивал диск.
Причина подтверждена: да, Save() писал файл до транзакции, удаление старых — после commit, сверки не было.
Решение: Save() пишет *.tmp и атомарно переименовывает. CleanupOrphanPhotos(grace) удаляет только файлы,
не представленные ни в PhotoPath, ни в SubmissionPhotoVersions, и старше grace-периода (по умолчанию 10 минут —
свежие файлы параллельных загрузок не трогаются). Периодический проход — в существующем QueueRecoveryService
рядом с диспетчером очереди; ручной запуск — POST /api/photos/cleanup (только организатор, PhotoCleanupGraceMinutes).
Существующая логика версий (последние 3) не изменена.
Минимальность: существующее файловое хранилище + существующая фоновая служба; новой инфраструктуры нет.
Тест: PhotoCleanupTests — обе точки падения (файл до commit и не удалённый после commit), подтверждённая версия
остаётся доступной по HTTP, свежий in-flight файл сохраняется, повторная очистка идемпотентна (deleted=0),
устаревший in-flight затем убирается. Существующие PhotoHistoryTests (лимит 3 версий) — зелёные.
Остаточный риск: orphan моложе grace-периода лежит на диске до следующей сверки (по замыслу — защита параллельных загрузок).
6. P2. Согласованность кэша печати между репликами
Риск: локальный кэш изменённого через другую реплику комплекта продолжал отдавать старый документ.
Причина подтверждена: да, инвалидация только внутри процесса.
Решение: при каждом HIT PrintService сверяет документ с «подписью» из общей БД: статус комплекта +
состав/статусы форм (id, taskId, status). Содержимое документа (правила, условия, баллы) после генерации
комплектов существующими блокировками игры не меняется, поэтому подпись покрывает всё изменяемое через API.
Без изменений кэш работает как раньше (HIT); Redis и схема БД не нужны.
Минимальность: одна дополнительная лёгкая проверка на HIT вместо распределённого кэша.
Тест: PrintCache_OtherReplicaChange_IsNotServedStale — две изолированные пары (DbContext + кэш):
первая реплика кэширует, вторая (HTTP-приложение) меняет состав и статус — первая пересобирает (MISS, актуальные данные),
затем снова HIT. Существующие тесты кэша — зелёные.
Остаточный риск: между проверкой подписи и ответом возможна гонка с параллельным изменением (как у любого кэша без распределённой инвалидации);
последовательный сценарий из замечания закрыт. Две реплики проверялись двумя экземплярами сервиса, а не двумя процессами.
7. P2. Возврат исходной квитанции при повторном ручном приёме
Риск: при потере ответа повтор снова шёл в «Листок», затем давал 409 вместо квитанции.
Причина подтверждена: да, CreateManual сначала обращался к «Листку» и при существоющей записи бросал Conflict.
Решение: необязательный IdempotencyKey ручного ввода хранится на существующей записи Submission
(колонки ManualIdempotencyKey + ManualPhotoHash, уникальный отфильтрованный индекс; новой таблицы нет).
Повтор с тем же ключом и теми же командой/игрой/задачей/ответом/примечанием/фото возвращает исходные id работы
и проверки (200 вместо 201) без обращения к «Листку»; тот же ключ с другими данными — 409.
Без ключа прежняя семантика (409 при существующей записи). Frontend формы генерирует ключ на операцию,
сохраняет его при ошибке сети и меняет при изменении данных формы.
Минимальность: расширена существующая модель; универсальной системы идемпотентности нет.
Тест: ManualIdempotencyTests — создание (201) → другой ключ (409) → «Листок» остановлен → повтор с тем же ключом (200, те же id,
в БД одна работа и одна проверка), тот же ключ с другим ответом (409), новый ключ без «Листка» (502).
Остаточный риск: параллельный повтор с одним ключом до commit даст конфликт уникальности (409), а не квитанцию; клиент обязан переиспользовать ключ только для той же операции (стандартная семантика ключа).
8. P2. Удаление из активного списка работ, снятых с судьи
Риск: работа, переназначенная другому судье, оставалась на экране первого.
Причина подтверждена: да, mergeServerItems только добавлял/обновлял элементы.
Решение: fetchServerWork помечает обновление authoritative: серверные элементы пула, отсутствующие
в актуальном ответе и не завершённые локально (decisions), удаляются. Демо-работы и завершённая история
не затрагиваются; назначения на сервере frontend не меняет.
Тест: frontend-сценарий: пул из трёх работ, сервер возвращает одну — снятая исчезает,
завершённая в этом браузере сохраняется, decisions не очищается.
Остаточный риск: нет.
9. P2. Доступ к старым результатам и одиночной перепроверке
Риск: интерфейс показывал первые 100 результатов; старый результат нельзя было открыть/перепроверить.
Причина подтверждена: да, results.slice(0, 100) в renderOrganizer.
Решение: GET /api/results получил серверную пагинацию (page/pageSize, тот же long-offset) и поиск
submissionId; без параметров — прежний полный массив. Экран организатора: страницы по 100, кнопки
«Новые/Старые», форма поиска по номеру решения; кнопка одиночной перепроверки рендерится для каждой показанной записи.
Тест: backend ResultsPaginationTests — 101 результат: страница 2 содержит самый ранний, поиск по решению находит его,
одиночная перепроверка проходит. Frontend — навигация на страницу 2, кнопка data-recheck на старой записи, поисковый запрос.
Остаточный риск: нет; старые результаты не удаляются.
10. P2. Сокращение работы внутри транзакции массовой перепроверки
Риск: на каждую работу — SELECT FOR UPDATE, несколько чтений и SaveChanges; блокировки держались до commit пакета.
Причина подтверждена: да (цикл по работам с RequeueCompleted и сохранением внутри итерации).
Решение: одна блокирующая выборка всех Completed-решений задачи по Id (тот же порядок блокировок, что у одиночной
перепроверки), по одному чтению проверок и результатов, supersede в памяти, одно SaveChanges и один commit —
транзакционная граница та же. Семантика прежняя: только последняя Completed-проверка, attempt = max+1,
история сохраняется как superseded. Одиночная перепроверка не изменена.
Замеры (фактические, локально на PostgreSQL 17.4): временный измерительный тест (не в коммите):
пакетная перепроверка 50 работ — 501 мс (первый, «холодный» вызов), 500 работ — 391 мс (тёплый);
одиночная перепроверка, запущенная сразу за массовой на 500, завершилась за 490 мс со статусом 409 (массовая успела первой —
корректная сериализация). Количество SQL на пути фиксировано кодом: ~4 запроса + 1 сохранение вместо ~5 запросов
и сохранения на работу; ускорение в разах не заявляется (старая реализация в тех же условиях отдельно не замерялась).
Тест: BulkRecheckConcurrencyTests — параллельные массовая (50 работ) и одиночная перепроверки на PostgreSQL:
ровно одна attempt-2 проверка на решение при любом порядке. Существующие RecheckTests — зелёные.
Остаточный риск: время удержания блокировок при очень больших задачах осталось пропорционально размеру пакета
(транзакция не дробилась — без доказательства безопасности).
11. P2. Ограничение стоимости декодирования фотографий
Риск: файл копировался в память и декодировался при открытой транзакции и заблокированной строке;
параллельные загрузки создавали неконтролируемую нагрузку по памяти.
Причина подтверждена: да (UploadPhoto декодировал внутри транзакции).
Решение: фаза 1 без блокировки: peek, чтение файла, декодирование под статическим SemaphoreSlim(2)
(общий с ручным вводом). Фаза 2 под блокировкой повторно проверяет актуальное состояние и только затем
сохраняет версию. Прежние наблюдаемые исходы сохранены: размер/расширение/формат/FormId помечают фото
недействительным уже внутри транзакции после проверки статуса; отсутствие файла не помечает;
недопустимый статус после декодирования даёт 409 без сохранения файла. Лимиты размера и проверка формата
(включая защиту от «бомбы распаковки» в PhotoStorage) не изменены.
Тест: PhotoDecodeLimitTests — 4 параллельные валидные загрузки успешны с корректными версиями;
недопустимый формат и превышение 8 МБ отклоняются и помечают PhotoInvalid; загрузка в уже принятое решение
отклоняется под блокировкой без создания файла и без смены статуса. Существующие PhotoVersion/PhotoHistoryTests — зелёные.
Остаточный риск: пиковая память и p95 не измерялись в этом окружении (прямо фиксируем — замеров не было);
семафор ограничивает параллельность внутри процесса, как и предлагалось замечанием.
12. Работа с game-publish-lock.patch
Проверка: каждый непустой добавленный патчем фрагмент присутствовал дословно в HEAD
(добавленные тесты — байт-в-байт; текстовый reverse-apply не проходил только из-за позднейшего
добавления проверки FormSets внутри UpdateGameText). LockGame и транзакционные правки правил/публикации
с тех пор расширены на операции задач и генерацию комплектов (10 использований LockGame).
Решение: патч удалён отдельным коммитом; исходный код блокировки не изменён.
Остаточный риск: concurrency-fixes.patch не трогали — он вне этого пункта задания
(отметим: он также reverse-apply проходит чисто; если владелец захочет, его применимость стоит проверить отдельно).
Проверка результата (фактические запуски в этом окружении)
Окружение: Debian 13, .NET SDK 8.0.428 (локальная установка), PostgreSQL 17.4 (локальный кластер, TEST_POSTGRES=Host=127.0.0.1;Port=55432;...),
Node 20. Docker в окружении отсутствует.

Проверка	Команда	Результат
Сборка GameForms	dotnet build gameforms-service/GameFormsService/GameFormsService.csproj	успешно, 0 предупреждений/ошибок
Сборка Checking	dotnet build checking-service/CheckingService/CheckingService.csproj	успешно, 0 предупреждений/ошибок
Тесты GameForms	dotnet test gameforms-service/GameFormsService.Tests/...	39/39 passed (базово было 35)
Тесты Checking	dotnet test checking-service/CheckingService.Tests/...	59/59 passed (базово было 50)
Frontend Checking	node --test checking-service/frontend/tests/	20/20 passed (базово 15)
Frontend GameForms	node --test gameforms-service/frontend/tests/	7/7 passed
JSON/YAML конфигов	python json/yaml parse appsettings и трёх compose-файлов	все разборчивы
git diff	git diff --stat 89fb654..HEAD	46 файлов; несвязанные изменения отсутствуют (см. список коммитов выше)
Базовая линия до изменений: GameForms 35/35, Checking 50/50, frontend 15 и 7 — всё зелёное;
после изменений все прежние тесты сохранены (два теста генерации адаптированы под новое правило п.2, harness
validate-dialog.test.js переведён на роль участника с командным ключом вместо неявного организаторского).

Не удалось выполнить / не заявляется:

docker compose up и проверка через Docker — в окружении нет Docker; Compose проверен только парсингом YAML и пробросом JUDGE_AUTH_MODE.
Пиковая память и p95 декодирования фото — не измерялись (см. п.11).
Две физические реплики процессами — не запускались; межрепличность печати проверена двумя экземплярами сервиса с отдельными кэшами/контекстами поверх одной БД (п.6).
Нагрузочные замеры, кроме фактических замеров массовой перепроверки в п.10, не проводились; относительное ускорение не заявляется.
Сохранённые ранее механизмы (проверено grep/diff): long-offset пагинации во всех контроллерах;
бюджет и отмена запросов к «Листку» (CancelAfter в submissions/manual); режим Keys команд и проверка принадлежности
работы команде (RequireTeamAttribute не изменён); снимки условий/баллов и завершение по снимку; долговечность очереди
(QueueRecoveryService сохранён, рядом добавлен проход сверки фото); версии/подтверждение фото; блокировка публикации
и правил игры (LockGame); семантика повторяемости submit.

Требуют отдельной работы (сознательно не внедрялись): разделение патчей для concurrency-fixes.patch;
строгий режим судьи при JudgeAuthentication=Demo (демо-совместимость); распределённая инвалидация кэша печати
при гонках «запрос в момент изменения»; измерение памяти/p95 декодирования под нагрузкой.

Открыть

Выполнены команды
2
Готово. Результат — 
Microservices-Sem7-review-fixes.zip
 (внутри: репозиторий с историей коммитов и отчёт REVIEW-FIXES-REPORT.md).

Итоговый SHA: 7861e86280df44fabc51c849003db03b16bde348 (кодовые исправления — до 7f4bcac + документация). База проверена: 89fb654 на ветке development.

Что исправлено (12 коммитов, по одному на замечание)
#	Замечание	Решение	Тест
P1	Полномочия жюри/организатора	Собственные судейские ключи (JudgeAuthentication:Keys, как командные); judgeId — только из серверного контекста, подмена — 403; организаторские операции только организатору; Demo-режим сохранён с предупреждением	Keys-сценарий: 2 судьи, изоляция работ, запрет spoofing и organizer-операций
P1	Генерация без опубликованных задач	Проверка EXISTS Published под той же LockGame в той же транзакции	Отклонение → публикация → успех; гонка публикация/генерация на PostgreSQL
P1	Очистка сессии	Поколение сессии + полный сброс состояния и DOM при logout/login; запоздавшие ответы игнорируются	3 frontend-сценария (logout, stale-ответ, ошибка после смены)
P2	Каталог форм целиком	Фильтрация teamId/gameId/taskId в EF-запросе «Листка»; команда — только из проверенной сессии	Фильтры по команде/задаче/игре; подмена ?teamId= не работает
P2	Файлы фото vs БД после крашей	Атомарная запись через .tmp + периодическая сверка orphan-файлов с grace-периодом (в QueueRecoveryService и POST /api/photos/cleanup)	Обе точки краша; подтверждённая версия жива, повтор идемпотентен
P2	Кэш печати между репликами	HIT сверяется с «подписью» комплекта из общей БД (статус + состав форм), без Redis/схемы	Две реплики (отдельные кэши/контексты): изменение через вторую не отдаётся устаревшим
P2	Повторный ручной приём	IdempotencyKey + хэш фото на существующей записи Submission; replay возвращает исходные id без «Листка» (200), чужие данные с тем же ключом — 409	Потеря ответа + недоступный «Листок» → та же квитанция, одна работа
P2	Снятые работы у судьи	Authoritative-обновление пула: снятые исчезают, завершённая история сохраняется	Frontend-сценарий fetchServerWork
P2	Старые результаты	Серверная пагинация + поиск по решению на /api/results (без параметров — прежний массив)	101 результат: страница 2, поиск, одиночная перепроверка; UI-кнопки страниц
P2	Массовая перепроверка	Пакетный FOR UPDATE, 2 чтения, одно сохранение; транзакция и семантика прежние	Гонка bulk/single на PostgreSQL: ровно одна новая проверка
P2	Декодирование фото	Декодирование до блокировки под SemaphoreSlim(2), повторная проверка состояния под локом; прежние отказы/пометки сохранены	Параллельные загрузки, невалидный формат, oversize, смена состояния
—	game-publish-lock.patch	Удалён: все добавленные строки дословно в HEAD, LockGame расширен; код блокировки не тронут	Проверка по содержимому (0missing), 10 использований LockGame
Проверка (фактически выполнено в этом окружении: .NET 8, PostgreSQL 17.4, Node 20)
Сборки обоих сервисов — успешно, 0 ошибок;
GameForms: 39/39, Checking: 59/59, frontend Checking 20/20, GameForms 7/7 — все зелёные (базово было 35/50/15/7; прежние тесты сохранены, два теста генерации адаптированы под новое правило);
Замер массовой перепроверки локально: 50 работ — 501 мс (холодный), 500 — 391 мс (тёплый), одиночная за массовой — 409 после ожидания; ускорение в разах не заявляю (старая версия в тех же условиях не замерялась);
Не выполнено и не придумываю: Docker-прогон (Docker в окружении нет), пик памяти/p95 декодирования, две физические реплики процессами.
Подробный отчёт по каждому пункту (риск → причина → решение → минимальность → тест → остаточный риск), список изменённых файлов и команд — в REVIEW-FIXES-REPORT.md внутри ZIP.