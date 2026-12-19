# Перенос защиты публикации игры — итоговый отчёт

Дата проверки: 2026-12-19.

- **Основа — реализация № 1:** `44b77dd51abbec5fffea9ba4db50b303d7d57d71`.
- **Изученная реализация № 2:** `2be5b79b1f7981985bbbb9c259d28eb044e9d052`, ветка `feature/changes`.
- **Итоговый SHA:** `57f75374ae4ced9522536009c80a0fcdd699928e`.
- **Ветка результата:** `fix/game-publication-lock`.
- Родитель итогового коммита — ровно исходный `44b77dd`; слияние веток не выполнялось, изменения в GitHub не отправлялись.
- Исходники в ZIP получены через `git archive HEAD`; `.git`, `bin`, `obj`, временные БД и инструменты тестового стенда не включены.
- Фактический SHA данного результата находится в корневом `FINAL_SHA.txt`. Исторический `FINAL_COMMIT.txt` реализации № 1 сохранён без изменений.

## 1. Что было найдено

### Структура и фиксированные версии

Обе версии содержат два .NET 8 микросервиса: `gameforms-service` и `checking-service`. Для игр используется EF Core с провайдером Npgsql/PostgreSQL. Перед изменениями удалённые SHA были сверены через `git ls-remote`, затем обе версии проверены из локальных detached checkout по указанным коммитам.

В коммите реализации № 2 `2be5b79` изменены три файла. Непосредственно к защите игры относятся:

- `gameforms-service/GameFormsService/Services/WorkflowService.cs`;
- конкурентные тесты в `gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.cs`.

Третье изменение — `checking-service/CheckingService.Tests/QueueTests.cs` и проверка ролей диспетчера — к этой задаче не относится и **не переносилось**.

### Где находится защита в реализации № 2

В `WorkflowService.cs` реализации № 2, строки 23–26 и 42–63 исходного файла:

```csharp
private Task<Game?> LockGame(int id) =>
    db.Games.FromSqlInterpolated(
        $"SELECT * FROM \"Games\" WHERE \"Id\" = {id} FOR UPDATE")
    .SingleOrDefaultAsync();
```

`UpdateGameText` и `PublishGame` открывают транзакцию `IsolationLevel.ReadCommitted`, вызывают один и тот же `LockGame`, проверяют состояние, сохраняют изменения и выполняют `CommitAsync`. Транзакция объявлена через `await using`.

Это **блокировка строки PostgreSQL**, а не процессный `lock`, Redis или глобальная блокировка сервиса. Блокируется конкретная строка `Games.Id`, поэтому операции над разными играми не сериализуются между собой. Проверка статуса и запись находятся внутри одной транзакции. После ожидания конкурентной блокировки `SELECT ... FOR UPDATE` при `ReadCommitted` работает с актуальной версией строки.

### Какие операции участвуют

| HTTP-операция | Общий метод | Изменяемые данные |
|---|---|---|
| `PUT /api/games/{id}/rules` | `UpdateGameText(..., false)` | `Games.Rules` |
| `PUT /api/games/{id}/form-rules` | `UpdateGameText(..., true)` | `Games.FormRules` |
| `POST /api/games/{id}/publish` | `PublishGame` | `Games.Status` |

Поиск по всем C# исходникам обеих версий не нашёл других изменений `Games.Status`, `Games.Rules` или `Games.FormRules`, а также `ExecuteUpdate` в обход workflow. `CreateGame` только вставляет новую строку. `GenerateSets` читает статус игры, но не изменяет правила или статус публикации; публикация игры является однонаправленным переходом `Draft → Published`. Публикация задач относится к другой сущности `Tasks` и существующему `LockTask`.

### Какая гонка предотвращается

В реализации № 1 оба метода сначала вызывали `FindAsync`, отдельно проверяли `Draft`, а затем вызывали `SaveChangesAsync` без общей транзакции и блокировки. Возможен такой порядок:

1. правка читает `Draft`;
2. публикация читает `Draft`;
3. публикация сохраняет `Published`;
4. правка сохраняет правила на основании устаревшего `Draft`.

В результате правила меняются после публикации, хотя последовательный порядок «публикация → правка» должен дать `409 Conflict`. Два конкурентных запроса публикации также могли оба прочитать `Draft` и оба вернуть успех.

Механизм реализации № 2 предотвращает именно эту гонку на уровне общей БД. Он перенесён не механически: добавлены сквозная отмена и защита от устаревшего состояния уже отслеживаемой EF-сущности.

## 2. Что изменено

Итоговый diff: **4 файла, 403 добавления, 9 удалений**. Из них production-изменения ограничены двумя файлами; остальное — новые тесты.

| Файл | Изменение |
|---|---|
| `gameforms-service/GameFormsService/Services/WorkflowService.cs` | Добавлен общий `LockGame`; `UpdateGameText` и `PublishGame` используют транзакцию `ReadCommitted`, блокировку строки, `SaveChangesAsync` и `CommitAsync` в одном критическом участке. Добавлена передача `CancellationToken`. |
| `gameforms-service/GameFormsService/Controllers/GamesController.cs` | Все три эндпоинта передают `HttpContext.RequestAborted` в общий workflow. Маршруты, DTO и штатные HTTP-статусы не изменены. |
| `gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.GameLocks.cs` | Конкурентные сценарии A, B, C, E и проверка актуализации ранее отслеживаемой сущности. |
| `gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.GameLockFailures.cs` | Сценарии D: исключение, отмена ожидания и отмена во время UPDATE, откат и последующий повтор. |

### Адаптация механизма

1. `LockGame` общий для обеих правок и публикации; альтернативного пути записи без блокировки не добавлено.
2. `await using` гарантирует `DisposeAsync`/откат при бизнес-исключении и отмене.
3. Токен передаётся в `BeginTransactionAsync`, запрос блокировки, `ReloadAsync`, `SaveChangesAsync` и `CommitAsync`.
4. Если `DbContext` уже отслеживал игру, после блокировки выполняется `ReloadAsync` в той же транзакции. Это не позволяет проверить устаревший отслеживаемый `Draft`. Для обычной новой области видимости HTTP-запроса дополнительный `Reload` не вызывается.
5. Блокировка остаётся строковой блокировкой PostgreSQL: никаких глобальных семафоров, Redis, новых сервисов, миграций или изменений схемы нет.

### Добавленные проверки сценариев

Добавлено **9 тестовых методов / 10 тестовых случаев**:

- **A — публикация и правка:** отдельно для `rules` и `form-rules`. Тестовый триггер только во временной БД паузирует UPDATE публикации после захвата строки. Правка гарантированно ожидает её; после освобождения публикация завершается первой, правка получает `409`, правила остаются пустыми. Порядок не зависит от случайного планирования потоков.
- **B — две правки:** два HTTP-запроса подтвержденно ожидают одну строку через `pg_stat_activity`; оба сохраняют прежнюю семантику для `Draft`, итог равен одному из двух полных последовательных значений.
- **C — разные игры:** пока строка первой игры удержана, публикация второй завершается с `200` до снятия первой блокировки.
- **D — исключение:** ошибка публикации не оставляет активную транзакцию; повтор в той же области видимости и с тем же `DbContext` успешен после исправления данных.
- **D — отмена ожидания:** отменяется правка, ожидающая строку; проверяется исчезновение серверного ожидания блокировки, отсутствие частичной правки и успешная последующая публикация.
- **D — отмена во время сохранения:** публикация паузирована тестовым триггером внутри UPDATE после захвата строки; отмена откатывает `Published`, снимает блокировку, повтор успешен.
- **E — повторы:** повторная правка в `Draft` остаётся разрешённой; последовательный повтор публикации даёт `409`; при двух конкурентных публикациях ровно один `200` и один `409`, дублей игры нет.
- **Дополнительно:** ранее отслеживаемый `Draft` не позволяет обойти проверку после того, как конкурентная транзакция опубликовала игру во время ожидания блокировки.

Тестовая функция и тестовый триггер существуют только в отдельной временной БД, которую тест создаёт и удаляет. В производственную схему они не добавляются.

### Что из реализации № 2 не переносилось

Не перенесены изменение диспетчера/ролей жюри, регрессия пагинации из старой версии, отличия frontend, Compose, checking-service и все прочие отличия веток. Не добавлялись QR-коды, кэш, Redis, распределённые блокировки, новые авторизация или инфраструктура, изменения печати, фотографий, лимитов документов и схемы БД.

## 3. Проверки

### Окружение

Фактически установлено и запущено:

- .NET SDK `8.0.428`;
- Node.js `v20.20.2`;
- нативный PostgreSQL `17.12 (Debian 17.12-0+deb13u1)`;
- `TEST_POSTGRES=Host=127.0.0.1;Port=55432;Username=postgres;Password=postgres`.

Это настоящий PostgreSQL, не InMemory и не SQLite. Каждый интеграционный тест создавал и удалял собственную БД.

Перед командами выполнялось:

```bash
export DOTNET_ROOT=/home/user/.dotnet
export PATH=/home/user/.dotnet:$PATH
export DOTNET_CLI_TELEMETRY_OPTOUT=1
export DOTNET_NOLOGO=1
export TEST_POSTGRES='Host=127.0.0.1;Port=55432;Username=postgres;Password=postgres'
```

Команды сборки и тестов ниже запускались из `/home/user/work/implementation-1`; для скрипта сохранности использованы абсолютные пути.

| Проверка и фактическая команда | Результат | Лог в ZIP |
|---|---|---|
| `dotnet build gameforms-service/GameFormsService/GameFormsService.csproj --no-restore --nologo` | Успех; **0 ошибок, 0 предупреждений** | `verification/build-gameforms.log` |
| `dotnet build checking-service/CheckingService/CheckingService.csproj --no-restore --nologo` | Успех; **0 ошибок, 0 предупреждений** | `verification/build-checking.log` |
| `dotnet test gameforms-service/GameFormsService.Tests/GameFormsService.Tests.csproj --no-build --no-restore --nologo --verbosity minimal` | **30 passed, 0 failed, 0 skipped**: 20 прежних + 10 новых cases | `verification/gameforms-tests.log` |
| `dotnet test checking-service/CheckingService.Tests/CheckingService.Tests.csproj --no-build --no-restore --nologo --verbosity minimal` | **42 passed, 0 failed, 0 skipped** | `verification/checking-tests.log` |
| `node --test checking-service/frontend/tests/ gameforms-service/frontend/tests/` | **7 passed, 0 failed** | `verification/frontend-tests.log` |
| `node --check` для `checking-service/frontend/{app,checking,events,participants}.js` и `gameforms-service/frontend/{app,events,views}.js` | **7/7 файлов пройдено** | `verification/javascript-validation.log` |
| `python3 /home/user/work/verification/verify_preservation.py /home/user/work/implementation-1 /home/user/work/verification/final/preservation.json` | `success: true`; все проверки сохранности пройдены | `verification/preservation.json`, `.log` |
| `git diff --check HEAD^ HEAD` | Успех, выход 0, замечаний нет | `verification/post-commit-checks.log` |
| `git status --porcelain` | Пустой вывод; рабочее дерево чистое | `verification/post-commit-checks.log` |

Использованный цикл синтаксической проверки JS:

```bash
for file in \
  checking-service/frontend/app.js \
  checking-service/frontend/checking.js \
  checking-service/frontend/events.js \
  checking-service/frontend/participants.js \
  gameforms-service/frontend/app.js \
  gameforms-service/frontend/events.js \
  gameforms-service/frontend/views.js
do
  node --check "$file" || exit 1
done
```

### Доказательство воспроизведения дефекта до исправления

До изменения production-кода был запущен выбранный набор новых тестов:

```bash
dotnet test gameforms-service/GameFormsService.Tests/GameFormsService.Tests.csproj \
  --no-restore --nologo --verbosity minimal \
  --filter 'FullyQualifiedName~GameRulesEditAndPublish_AreSerializedByGameLock|FullyQualifiedName~ParallelPublishGame_OnlyOneSucceeds|FullyQualifiedName~CancelledRulesEdit_ReleasesWait_AndLeavesNoPartialChange|FullyQualifiedName~LockedRulesEdit_RefreshesPreviouslyTrackedGame'
```

Ожидаемый результат до исправления: **4 failed, 1 passed, total 5**, код выхода теста `1`. Упали оба случая «публикация → правка» (`Actual: OK` вместо `Conflict`), конкурентная двойная публикация (`2` успеха вместо одного) и проверка актуального отслеживаемого состояния. Это не результат финальной проверки; лог сохранён как `verification/pre-fix-selected-game-lock-tests.log`.

Исходная база до добавления тестов также запускалась: GameForms **20/20**, Checking **42/42**. Логи: `verification/baseline-*.log`.

## 4. Сохранность реализации № 1

Автоматический скрипт и ручной diff подтвердили:

- Из **136** исходных файлов Git **134 остались байт-в-байт неизменными**. Два других — только указанные файлы production-кода; ещё два файла являются новыми тестами.
- Все **17 сравнённых неподлежащих изменению методов** в `WorkflowService` и `GamesController` байт-в-байт совпали с базой, включая `List` с пагинацией, `GenerateSets`, задачу, формы и печать/выдачу.
- **Пагинация:** во всех трёх контроллерах сохранены `((long)currentPage - 1) * currentPageSize`, проверка `offset >= totalCount || offset > int.MaxValue` и безопасный `Skip((int)offset)`.
- **Сервис форм:** сохранены `GameFormsTimeoutSeconds`, linked `CancellationTokenSource`, передача токена в `GameFormsClient` и `SaveChangesAsync(cancellationToken)`; соответствующие файлы не менялись, `ProviderBudgetTests` вошли в успешные 42 теста.
- **Keys и принадлежность команде:** сохранены `TeamAuthentication:Mode`, `TeamAuthentication:Keys`, `AuthenticatedTeam`, условие `s.Id == id && s.TeamId == team`; `TeamAuthorizationTests` вошли в успешные 42 теста.
- **Фотографии:** сохранены проверка `SKCodec`, `MaxPixels`, безопасный `Path.GetFileName` и прежнее хранение; backend PhotoVersion и 4 frontend-теста прошли.
- **Разделение файлов:** `CheckingWorkflow.Jury.cs`, разделённые JS, `PaginationTests.cs`, `ProviderBudgetTests.cs`, `TeamAuthorizationTests.cs`, `FormSetConcurrencyTests.Lifecycle.cs` и `.Pagination.cs` сохранены байт-в-байт. Новые тесты добавлены отдельными partial-файлами, существующие файлы не объединялись.
- Изменений в `Migrations`, `*.csproj`, `docker-compose*.yml`, архитектуре и границах сервисов нет.

Машинный результат: `verification/preservation.json` (`success: true`).

## 5. Что не проверялось и оставшиеся риски

- **Docker/Compose не запускались:** Docker в стенде отсутствует. Compose-файлы не изменялись. Контейнерный PostgreSQL 16 из Compose не проверялся; конкурентные тесты выполнены на нативном PostgreSQL 17.12.
- Конкурентные HTTP-запросы выполнялись через `WebApplicationFactory`/TestServer с реальным Npgsql и PostgreSQL. Отдельный разрыв TCP-соединения через внешний Kestrel для этих эндпоинтов не тестировался; отмена `HttpClient` доходила до `RequestAborted`, Npgsql и БД, что проверено исчезновением серверного ожидания блокировки и откатом.
- Не запускались производственные реплики на разных хостах, балансировщик и production-деплой. Корректность между процессами зависит от общей БД PostgreSQL, как и в исходной архитектуре; многохостовой стенд не проверялся.
- Нагрузочное сравнение и benchmark не проводились. `ReloadAsync` вызывается только для уже отслеживаемой сущности; отдельное измерение стоимости этого пути не выполнялось.
- Тестовый trigger доказывает контролируемый порядок в изолированной БД, но не является production-механизмом и не проверяет физическую печать или внешние клиенты.

## 6. Итог и состав результата

Критерий задачи выполнен: в реализации № 1 появилась общая блокировка строки PostgreSQL для изменения обоих видов правил и публикации игры; критический участок включает проверку и сохранение; отмена и исключения откатывают транзакцию; реальные конкурентные тесты прошли; прежние исправления сохранены.

В ZIP включены:

- полные исходники итогового коммита `57f75374ae4ced9522536009c80a0fcdd699928e`;
- `game-publish-lock.patch` для просмотра/применения одного коммита;
- `FINAL_SHA.txt`;
- этот отчёт;
- логи сборок, тестов, pre-fix воспроизведения и проверки сохранности;
- `verification/verify_preservation.py` для повторной проверки при наличии Git-истории.
