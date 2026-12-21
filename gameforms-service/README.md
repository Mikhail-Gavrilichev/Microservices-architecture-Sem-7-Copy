# Листок — подготовка игровых задач и форм

Простой демонстрационный микросервис: **один ASP.NET Core 8 Web API-проект**, EF Core + PostgreSQL, статический frontend на HTML/CSS/JavaScript. Сервиса команд нет: при генерации комплектов передаётся полный список `TeamId`.

## Структура

```text
.
├── GameFormsService/
│   ├── GameFormsService.csproj
│   ├── Program.cs                     # DI, Swagger, ошибки, миграции, health
│   ├── appsettings.json
│   ├── Dockerfile
│   ├── Models/
│   │   ├── Entities.cs                # Game, GameTask, FormSet, Form + enum
│   │   └── Requests.cs                 # минимальные DTO с валидацией
│   ├── Data/
│   │   ├── AppDbContext.cs             # связи и уникальные индексы
│   │   └── Migrations/                 # начальная миграция и snapshot
│   ├── Services/WorkflowService.cs     # проверки и переходы статусов
│   └── Controllers/                    # Games, Tasks, FormSets, Forms
└── frontend/
    ├── index.html
    ├── styles.css
    ├── app.js
    ├── nginx.conf                     # /api и /swagger → backend
    └── Dockerfile
```

## Запуск

Нужны Docker и Docker Compose. Запуск всего проекта (оба микросервиса) — **из корня репозитория**:

```bash
docker compose up --build
```

В едином `docker-compose.yml` этот сервис представлен контейнерами `gameforms-db`, `gameforms-backend`, `gameforms-frontend`; `frontend/nginx.conf` проксирует `/api` на `gameforms-backend:8080`. В варианте 2 добавлены API печати с LRU-кэшем, health-эндпоинты и запрет правок игры/задач после генерации комплектов.

* **Frontend:** http://localhost:8081
* **Swagger:** http://localhost:8081/swagger (также http://localhost:8080/swagger)
* **Проверка backend:** http://localhost:8080/health/live, **/health/ready** (проверка БД), старый **/api/health** сохранён

В Compose опубликованные порты привязаны к `127.0.0.1`; внутренний трафик между контейнерами и адреса Nginx не менялись. Все маршруты `/api/tasks` всегда требуют `X-Organizer-Key`; изменяющие состояние маршруты `/api/games`, `/api/formsets` и `/api/forms` также требуют этот заголовок. При неправильном/отсутствующем ключе ответ `401`, при ненастроенном `ORGANIZER_API_KEY` — `503` (fail closed). Чтение игр, комплектов и форм остаётся доступным без ключа. Перед запуском задайте длинный случайный ключ в `.env`; интерфейс запросит его при первом `401` и хранит в `sessionStorage` текущей вкладки. Ключ должен совпадать с настройкой «Вердикта», который использует его при получении условия, эталона и стоимости задачи.

При первом запуске backend автоматически применяет включённую EF Core-миграцию. Compose ожидает успешного healthcheck PostgreSQL до старта backend; в этом демо запускается **один** экземпляр backend. PostgreSQL хранит данные в именованном volume `gameforms_postgres_data` между перезапусками. Чтобы удалить данные: `docker compose down -v`. Чтобы остановить без удаления данных: `docker compose down`.

Пароль локальной БД по умолчанию `gameforms_dev_password`; при необходимости задайте переменную окружения `POSTGRES_PASSWORD` **до первого запуска**. При уже созданном volume пароль изменением переменной не обновится. Порт PostgreSQL наружу не опубликован; backend подключается по `Host=gameforms-db`, а не через localhost. Для боевой среды настройте секреты и сетевые ограничения отдельно.

## Проверка основного процесса

1. В разделе **Игры** создайте игру, задайте правила игры и правила формы, опубликуйте её.
2. В разделе **Задачи** создайте задачу для игры, заполните условие и правильный ответ, опубликуйте. Черновик можно менять; для изменения опубликованной задачи сначала снимите публикацию. Если задача уже назначена форме, снятие публикации запрещено.
3. В разделе **Комплекты форм** укажите опубликованную игру и список TeamId (например, `team-01`, `team-02`). Для каждого ID создаётся **ровно один** набор. Список фиксируется одной генерацией; число наборов равно числу переданных команд.
4. В каждом наборе выберите опубликованную задачу и добавьте форму. Пока набор находится в `Created`, ошибочно добавленную форму можно удалить и назначить задачу заново; после подготовки набор блокирует удаление. Одна форма содержит одну задачу; в наборе одна задача назначается не более одного раза.
5. Подготовьте формы по отдельности или весь комплект кнопкой **Подготовить комплект**. Напечатайте формы по отдельности или весь комплект кнопкой **Напечатать комплект**. Кнопка **Лист для печати** запрашивает готовый документ `GET /api/formsets/{id}/print` (без правильных ответов, с `X-Print-Cache: HIT|MISS`) и открывает печатный вид; у каждой задачи указан настоящий `FormId`. После генерации комплектов правки правил игры, задач и эталонов запрещены (409), чтобы напечатанные бланки не расходились с каталогом.
6. Нажмите **Выдать команде** для каждого напечатанного комплекта. Повторная выдача запрещена.

Создание формы, публикация, редактирование условия и правильного ответа, снятие с публикации синхронизированы транзакционной блокировкой строки задачи: если задача успела стать опубликованной, правка возвращает 409 и не меняет её данные. Если создание формы выигрывает гонку, снять публикацию уже нельзя; если выигрывает снятие, форма для черновика не создаётся. После генерации хотя бы одного комплекта игры изменения её правил, задач и эталонов также возвращают 409.

## REST API

Все запросы с телом используют `Content-Type: application/json`. Статусы в JSON — строки (`Draft`, `Published`, `Created`, `Prepared`, `Printed`, `Issued`). При ошибках бизнес-логики возвращается `{ "error": "..." }` и код `400`, `404` или `409`; ошибки валидации ASP.NET Core возвращает в стандартном формате `ValidationProblemDetails` с кодом `400`.

Начальный `refresh()` загружает только страницу из 20 игр (`/api/games?page=1&pageSize=20`) с общими aggregate counts и не скачивает полный `/api/tasks`; полный справочник игр подгружается только при открытии селектора. В разделе «Игры» есть постраничная навигация; старый непостраничный `GET /api/games` сохранён для совместимых клиентов. Полные задачи загружаются при открытии раздела задач или комплектов; по умолчанию фильтр задач и экран комплектов запрашивают выбранную игру через `?gameId=...`. Выбор «Все игры» в разделе задач намеренно запрашивает весь список. Комплекты остаются постраничными (`pageSize=20`). Для повторяемого synthetic browser benchmark см. `frontend/benchmarks/README.md` и сохранённый JSON-отчёт.

| Метод | Путь | Назначение |
|---|---|---|
| POST / GET | `/api/games` | Создание / список игр; `GET ?page=1&pageSize=20` возвращает страницу и aggregate counts, без параметров сохранён полный legacy-ответ |
| GET | `/api/games/{id}` | Игра |
| PUT | `/api/games/{id}/rules` | `{ "value": "..." }` |
| PUT | `/api/games/{id}/form-rules` | `{ "value": "..." }` |
| POST | `/api/games/{id}/publish` | Публикация игры |
| POST / GET | `/api/tasks` | Создание / список задач (`?gameId=1`); всегда требует `X-Organizer-Key` |
| GET / PUT | `/api/tasks/{id}` | Задача / изменение названия, условия, баллов; всегда требует ключ |
| PUT | `/api/tasks/{id}/answer` | `{ "value": "..." }`; всегда требует ключ |
| POST | `/api/tasks/{id}/publish` | Публикация задачи; всегда требует ключ |
| POST | `/api/tasks/{id}/unpublish` | Снятие публикации, пока нет назначений; всегда требует ключ |
| POST | `/api/formsets/generate` | `{ "gameId": 1, "teamIds": ["team-01", "team-02"] }` |
| GET | `/api/formsets`, `/api/formsets/{id}` | Список / набор с формами; для страницы: `?gameId=1&page=1&pageSize=20` (без параметров пагинации сохраняется прежний формат ответа) |
| POST | `/api/formsets/{id}/prepare`, `/print`, `/issue` | Переходы статуса набора |
| GET | `/api/formsets/{id}/print` | Готовый документ печати без эталонов; LRU-кэш, заголовок `X-Print-Cache`; нужен `X-Organizer-Key` |
| POST | `/api/forms` | `{ "formSetId": 1, "taskId": 1 }` |
| GET | `/api/forms`, `/api/forms/{id}` | Список / форма (`?formSetId=1`); видимые комплекты можно запросить вместе: `?formSetIds=1&formSetIds=2` |
| DELETE | `/api/forms/{id}` | Удалить форму только пока комплект `Created` |
| POST | `/api/forms/{id}/prepare`, `/print` | Переходы статуса формы |

### Пример через curl

```bash
curl -X POST http://localhost:8080/api/games -H 'Content-Type: application/json' -d '{"name":"Весенний квиз","description":"Игра для двух команд"}'
curl -X PUT http://localhost:8080/api/games/1/rules -H 'Content-Type: application/json' -d '{"value":"На ответ 2 минуты"}'
curl -X PUT http://localhost:8080/api/games/1/form-rules -H 'Content-Type: application/json' -d '{"value":"Пишите разборчиво"}'
curl -X POST http://localhost:8080/api/games/1/publish
curl -X POST http://localhost:8080/api/tasks -H 'Content-Type: application/json' -H "X-Organizer-Key: $ORGANIZER_API_KEY" -d '{"gameId":1,"title":"Столица Франции","condition":"Назовите столицу Франции","correctAnswer":"Париж","points":1}'
curl -X POST http://localhost:8080/api/tasks/1/publish -H "X-Organizer-Key: $ORGANIZER_API_KEY"
curl -X POST http://localhost:8080/api/formsets/generate -H 'Content-Type: application/json' -d '{"gameId":1,"teamIds":["team-01","team-02"]}'
curl -X POST http://localhost:8080/api/forms -H 'Content-Type: application/json' -d '{"formSetId":1,"taskId":1}'
curl -X POST http://localhost:8080/api/formsets/1/prepare
curl -X POST http://localhost:8080/api/formsets/1/print
curl -X POST http://localhost:8080/api/formsets/1/issue
```

## Разработка без Docker

Установите .NET SDK 8 и PostgreSQL; задайте `ConnectionStrings__Default` в окружении, затем выполните `dotnet run --project GameFormsService`. Для создания последующих миграций установите `dotnet-ef` версии 8 и выполните `dotnet ef migrations add Имя --project GameFormsService --output-dir Data/Migrations`.
