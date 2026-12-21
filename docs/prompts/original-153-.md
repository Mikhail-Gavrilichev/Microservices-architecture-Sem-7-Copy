Напиши промт для этого замечания: Требуется доработка. Проверка PR № 2 от 18 декабря 2026, head 2d1ed65a319140fe343fb0e18b971b80f05a36e7, base 51f63a346f5fc9b29197e883a1eee2490f77943d. Повторная проверка после отзыва на b901457f.

Что исправлено по коду. Вердикт теперь обязателен, а регрессионный тест различает пропущенное поле и явный незачёт. Ошибочную форму можно удалить из нового комплекта под той же блокировкой, которая защищает подготовку комплекта. Привилегированные операции и чтение эталонов требуют ключа, порты опубликованы на loopback. В API «Листка» появились страницы игр и комплектов, фильтрация по игре и пакетное чтение форм. Вердикт · Удаление · Доступ · Комплекты

Обязательные доработки
1. Сделайте ключевые материалы проверяемыми. Лимит кода 20 000 байт превышают CheckingWorkflow.cs (25 440), checking-service/frontend/app.js (43 862), FormSetConcurrencyTests.cs (30 572) и gameforms-service/frontend/app.js (26 905). Разделите их по ответственности или сценариям. Лимит документации 1 000 000 байт превышают Промты.pdf (4 223 807) и Tournament Management Flow.png (1 831 268). Для промптов подойдёт Markdown или несколько частей в пределах лимита. Наличие инструкций для ИИ подтверждено предыдущим отзывом, актуальный PDF изменился и его содержание в этой проверке недоступно. Для приёмки нужен доступный текст реально использованных инструкций, включая задания на исправления.
2. [P2] Проверьте границы пагинации. Смещение страницы вычисляется в int без проверки переполнения. Запрос с большим допустимым номером страницы может получить неверное смещение и нарушить контракт пагинации. Проверьте/ограничьте диапазон до вычисления и явно определите ответ для страницы за пределами результатов. Добавьте API-тесты для последней, пустой и экстремальной страниц. Та же формула есть в списках комплектов и решений. Игры · Комплекты · Решения
3. [P2] Ограничьте ожидание сервиса форм. HTTP-клиент преобразует ошибки чтения в 502, но регистрация клиента не задаёт бюджет времени для операции, а контракт клиента не принимает отмену запроса. При зависании соседа запросы на приём работ накапливаются. Задайте короткий конфигурируемый бюджет и передавайте отмену клиента. Проверьте ответ при зависшем поставщике, отсутствие частично созданного решения и возможность повторить отправку после восстановления. Это ограничение существующей интеграции. Регистрация · Клиент
Для стенда с реальными участниками — P1. README явно оговаривает локальный режим. Перед открытием доступа участникам привяжите чтение и изменение решения и фото к аутентифицированной команде. Организаторский ключ закрывает операции жюри и результаты, но участнические маршруты принимают идентификатор решения без проверки владельца. Зафиксируйте тестом, что команда видит и меняет свои работы, а доступ к чужим отклоняется. Участнический API

Архитектура и SOLID. «Листок» владеет играми, задачами, комплектами и выдачей бланков. «Вердикт» владеет решениями, фото, очередью жюри и результатами. Базы раздельные, зависимость по HTTP направлена от проверки к формам. Снимок условия, эталона и стоимости делает последующую проверку независимой от доступности каталога. По S выделение диспетчера и хранилища устраняет часть прежнего смешения причин изменений. По O риск остаётся при появлении второго механизма хранения, поскольку контракт опирается на имена файлов и синхронные операции. По L подтверждённых нарушений в доступных реализациях не выявлено, семантика отсутствующего файла требует проверки при подстановке нового адаптера. По I узкие контракты клиента и диспетчера соответствуют их потребителям. По D регистрация адаптеров в точке сборки улучшает границу с HTTP и файловой системой. Оценка внутренней политики CheckingWorkflow ограничена размером файла. Сборка · Хранилище

Тесты и масштабирование. По исходникам контрактный тест проверяет приём выданной формы, отказ при повторном FormId и сохранение снимка с 7 баллами. Тесты проверки охватывают обязательный вердикт, закрытие привилегированных маршрутов, версию снимка и восстановление очереди. JS-тесты проверяют запросы страниц и отложенную загрузку. Для следующего прогона покажите конкуренцию удаления и подготовки на PostgreSQL, а также отказ сервиса форм при приёме. В синтетическом бенчмарке автора трафик при старте уменьшился на 98,41% (50 игр, 2 500 задач), но замер сделан для другой ревизии и без PostgreSQL. На текущем API одна страница игр вызывает четыре глобальных подсчёта и запрос страницы с двумя подсчётами на игру внутри SQL. При росте данных проверьте SQL-план, p95 и объём ответа на двух размерах каталога. Для реплик «Вердикта» проверьте доступность одной версии фото с разных узлов, поскольку текущий Compose использует локальный том. Приём формы · Регрессия вердикта · Бенчмарк · Том

Сопоставление с Sapientum. В документации Sapientum на 56aa81e1 приём фото, проверка QR и решение жюри разделены, баллы появляются после решения жюри, повтор приёма возвращает ту же квитанцию. В сдаче есть ручное подтверждение фото, очередь жюри и отдельный итог проверки. Защита от дубля по FormId есть, а у клиента после потери ответа нет контракта повторного получения той же квитанции. Если этот отказ входит в ожидаемый сценарий, полезно возвращать уже созданную запись владельцу при повторе того же запроса. Для ИИ-инструкций полезно явно задать ожидаемые ответы на повтор после сетевого сбоя, неверную версию фото и обращение другой команды.

Выполнено. Проверены метаданные GitHub, разрешённые по размеру файлы и изменения относительно прошлого отзыва, три конфигурации Compose через config --quiet и синтаксис двух файлов JS-тестов через node --check. Сборку, тесты, сквозной сценарий и нагрузку не запускал. Для текущего SHA GitHub не показывает результатов CI.  Проверьте смещение до вызова Skip. Номер страницы и размер имеют тип int, поэтому их произведение может переполниться. Добавьте проверку крайнего номера страницы и согласуйте ответ со списками комплектов и решений.


Подготовил промт с учётом полного текста замечаний и уточнения по Skip. Основной акцент — сохранить уже исправленные части, разделить обязательные доработки и дополнительные проверки, не допуская масштабного рефакторинга.

# Задача: устранение замечаний повторной проверки PR № 2 от 18 декабря 2026 года

Необходимо доработать существующий проект микросервисов «Листок» и «Вердикт» по результатам повторной проверки.

**Проверяемая ревизия:**
- PR: № 2.
- Дата проверки: 18 декабря 2026 года.
- HEAD: `2d1ed65a319140fe343fb0e18b971b80f05a36e7`.
- BASE: `51f63a346f5fc9b29197e883a1eee2490f77943d`.
- Предыдущая проверка после отзыва: `b901457f`.

## 1. Главный принцип

**Исправляй только то, что прямо указано в замечаниях. Не переписывай существующий проект, не усложняй архитектуру и не добавляй функциональность, которая не требуется для устранения проблем.**

Перед началом работы:

1. Изучи актуальное состояние репозитория.
2. Проверь, какие замечания уже исправлены в указанном HEAD.
3. Не повторяй выполненные исправления.
4. Используй существующие классы, методы, интерфейсы, модели, транзакции и механизмы блокировок.
5. Если проблему можно устранить изменением существующего метода, не создавай новый сервис.
6. Не переписывай работающие части системы.
7. Не меняй архитектуру взаимодействия микросервисов.
8. Не объединяй базы данных.
9. Не меняй API-контракты без необходимости.
10. Не удаляй существующие тесты и функциональность.
11. Не добавляй новые библиотеки и зависимости без прямой необходимости.
12. Не проводи массовый рефакторинг ради SOLID.
13. Не исправляй посторонние проблемы.
14. Не утверждай, что тесты пройдены, если они фактически не запускались.

Приоритет — минимальные изменения существующего кода, полностью устраняющие конкретные замечания.

## 2. Обязательные доработки

### 2.1. Сделать ключевые материалы проверяемыми

Проверка выявила превышение установленных ограничений по размеру файлов.

**Лимит кода: 20 000 байт.**

Превышают лимит:

| Файл | Текущий размер |
|---|---:|
| `CheckingWorkflow.cs` | 25 440 байт |
| `checking-service/frontend/app.js` | 43 862 байта |
| `FormSetConcurrencyTests.cs` | 30 572 байта |
| `gameforms-service/frontend/app.js` | 26 905 байт |

**Лимит документации: 1 000 000 байт.**

Превышают лимит:

| Файл | Текущий размер |
|---|---:|
| `Промты.pdf` | 4 223 807 байт |
| `Tournament Management Flow.png` | 1 831 268 байт |

Необходимо:

**Код:**

1. Разделить большие файлы по ответственности или сценариям.
2. Каждый получившийся файл должен укладываться в лимит 20 000 байт.
3. Сохранить существующую функциональность и поведение.
4. Не менять публичные контракты без необходимости.
5. Не создавать искусственные файлы с бессмысленным разделением кода.
6. Сохранить все существующие тесты и их проверки.
7. Сохранить порядок операций и бизнес-логику `CheckingWorkflow`.
8. Проверить подключения разделённых JS-файлов и корректность их загрузки браузером.

**Документация:**

1. Заменить `Промты.pdf` на Markdown или несколько Markdown-файлов.
2. Каждый файл должен укладываться в лимит 1 000 000 байт.
3. Сохранить полный текст реально использованных инструкций для ИИ, включая задания на исправления.
4. Не заменять инструкции кратким пересказом.
5. Не придумывать содержание актуального PDF, если его исходный текст недоступен.
6. Найти исходные инструкции в репозитории, истории Git или других имеющихся материалах.
7. Если восстановить полный текст невозможно, явно указать, какие материалы отсутствуют, и не выдавать реконструкцию за оригинал.
8. Для `Tournament Management Flow.png` уменьшить изображение без потери читаемости либо разделить схему на несколько изображений, каждое из которых укладывается в лимит.
9. Если схема может быть корректно представлена текстом, допускается добавить Markdown-описание сценария.
10. Не удалять исходные материалы до проверки того, что их содержание сохранено.

**Важно:** наличие инструкций для ИИ подтверждалось предыдущим отзывом. Для текущей приёмки требуется доступный текст именно использованных инструкций, в том числе заданий на исправления.

### 2.2. [P2] Исправить переполнение при вычислении смещения пагинации

Проверить следующие места:

- `gameforms-service/GameFormsService/Controllers/GamesController.cs`
- `gameforms-service/GameFormsService/Controllers/FormSetsController.cs`
- `checking-service/CheckingService/Controllers/SubmissionsController.cs`

Проблема:

Смещение страницы вычисляется в `int` до передачи значения в `Skip`.

Пример проблемной формулы:

```csharp
(currentPage - 1) * currentPageSize
```

Произведение двух значений `int` может переполниться. Большой номер страницы способен привести к неверному смещению и нарушению контракта пагинации.

Необходимо:

1. Проверять допустимость номера страницы до вычисления смещения.
2. Проверять допустимость размера страницы до вычисления смещения.
3. Проверять диапазон произведения до вызова `Skip`.
4. Использовать безопасное вычисление, например с промежуточным типом `long`.
5. Не допускать отрицательных и переполненных значений смещения.
6. Установить разумный верхний предел размера страницы, если его ещё нет.
7. Согласовать поведение пагинации для игр, комплектов и решений.
8. Явно определить ответ API для страницы за пределами результатов.
9. Сохранить существующие фильтры, сортировку и формат ответа.

**Особенно важно:** проверка должна происходить до вызова `Skip`, а не после него и не после преобразования переполненного результата обратно в `int`.

Для страницы за пределами результатов выбери единое предсказуемое поведение, совместимое с существующим API. Если текущий контракт предполагает пустой список и корректные метаданные пагинации, сохрани именно это поведение.

Добавить API-тесты для всех трёх списков:

- первая страница;
- последняя непустая страница;
- страница сразу за пределами результатов;
- пустой список;
- экстремально большой допустимый номер страницы;
- номер страницы, произведение которого с размером страницы может переполнить `int`;
- экстремально большой размер страницы;
- нулевые и отрицательные значения, если они могут попасть в API.

Проверить, что:

- сервер не возвращает случайную страницу;
- сервер не выполняет запрос с отрицательным смещением;
- переполнение не приводит к исключению или некорректному результату;
- поведение игр, комплектов и решений согласовано.

Не создавай отдельную сложную подсистему пагинации. Если достаточно небольшого общего метода или локальных проверок в существующих контроллерах, используй наиболее простой вариант.

### 2.3. [P2] Ограничить ожидание сервиса форм

Проверить:

- `checking-service/CheckingService/Program.cs`;
- `checking-service/CheckingService/Services/GameFormsClient.cs`;
- места вызова клиента при приёме работы.

Проблема:

HTTP-клиент преобразует ошибки чтения в HTTP 502, однако регистрация клиента не задаёт бюджет времени для операции, а контракт клиента не принимает отмену запроса.

При зависании GameFormsService запросы на приём работ могут накапливаться.

Необходимо:

1. Задать короткий конфигурируемый бюджет времени для существующей HTTP-интеграции.
2. Использовать существующую конфигурацию проекта, если она подходит.
3. Добавить поддержку `CancellationToken` в контракт клиента.
4. Передавать токен отмены по всей цепочке вызовов.
5. Использовать токен отмены входящего HTTP-запроса, где это применимо.
6. Корректно обрабатывать тайм-аут и отмену клиентом.
7. Сохранить существующую обработку ошибок недоступности поставщика, включая HTTP 502, если это соответствует текущему контракту.
8. Не превращать отмену исходного запроса клиентом в обычную ошибку поставщика.
9. Не допустить создания частично заполненного решения при ошибке обращения к GameFormsService.
10. Не создавать дополнительные записи, если получение или проверка данных формы завершились ошибкой.

Добавить интеграционные тесты.

**Сценарий A. Поставщик зависает:**

- Смоделировать зависший или не отвечающий вовремя GameFormsService.
- Убедиться, что запрос завершается в пределах установленного бюджета.
- Проверить ожидаемый HTTP-ответ.
- Убедиться, что решение не создано частично.

**Сценарий B. Клиент отменяет запрос:**

- Начать приём работы.
- Отменить исходный HTTP-запрос.
- Убедиться, что отмена передаётся по цепочке вызовов.
- Проверить отсутствие частично созданного решения.

**Сценарий C. Повтор после восстановления:**

- Восстановить доступность GameFormsService.
- Повторить отправку работы.
- Убедиться, что запрос обрабатывается штатно и не зависит от предыдущего неудачного обращения.

Не добавляй универсальную систему повторов, очередей или circuit breaker. Это ограничение существующей HTTP-интеграции, а не повод создавать новую инфраструктуру.

### 2.4. [P1 перед открытием стенда реальным участникам] Привязать решения и фотографии к аутентифицированной команде

Файл:

`checking-service/CheckingService/Controllers/SubmissionsController.cs`

Проблема:

README явно оговаривает локальный режим. Организаторский ключ закрывает операции жюри и результаты, однако участнические маршруты принимают идентификатор решения без проверки владельца.

Перед открытием стенда реальным участникам необходимо обеспечить разграничение доступа.

Требования:

1. У каждой работы должна быть определена команда-владелец.
2. Чтение работы доступно только аутентифицированной команде-владельцу.
3. Изменение работы доступно только команде-владельцу.
4. Получение, добавление и изменение фотографий должно проверять принадлежность работы команде.
5. Запрос от другой команды должен отклоняться.
6. Нельзя полагаться исключительно на переданный клиентом идентификатор команды или решения.
7. Нельзя полагаться на скрытие кнопок и элементов интерфейса.
8. Проверка принадлежности должна выполняться на backend.
9. Существующие операции организатора и жюри должны продолжить работать.
10. Локальный демонстрационный режим, описанный в README, не должен быть случайно сломан.

Перед реализацией:

- Изучи существующие механизмы аутентификации, роли и конфигурацию.
- Определи, существует ли надёжный способ установить идентификатор команды из проверенного контекста запроса.
- Используй существующий механизм, если он подходит.
- Не создавай полноценную систему регистрации, аккаунтов, восстановления паролей и управления пользователями, если это не требуется.
- Не считай произвольный заголовок с идентификатором команды полноценной аутентификацией без проверки его происхождения.

Если для реального турнира необходим внешний механизм аутентификации или отдельная конфигурация, реализуй минимально необходимую серверную проверку и явно опиши оставшиеся требования к развёртыванию.

Добавить тесты:

1. Аутентифицированная команда может прочитать свою работу.
2. Аутентифицированная команда может изменить свою работу.
3. Команда может работать со своими фотографиями.
4. Другая команда не может прочитать чужую работу.
5. Другая команда не может изменить чужую работу.
6. Другая команда не может получить или изменить чужие фотографии.
7. Запрос без аутентификации не получает доступ к защищённым участническим операциям.
8. Организаторские операции продолжают работать с соответствующими правами.

Не выдавай демонстрационный выбор роли в интерфейсе за полноценную серверную аутентификацию.

## 3. Архитектура и SOLID — сохранить существующие границы

Сохраняй существующее разделение ответственности:

- «Листок» владеет играми, задачами, комплектами и выдачей бланков.
- «Вердикт» владеет решениями, фотографиями, очередью жюри и результатами.
- Базы данных остаются раздельными.
- Зависимость по HTTP направлена от «Вердикта» к «Листку».
- Снимок условия, эталона и стоимости обеспечивает независимость последующей проверки от доступности каталога.

Учитывай выводы проверки:

- **S:** выделение диспетчера и хранилища устранило часть смешения причин изменений.
- **O:** риск остаётся при появлении второго механизма хранения, поскольку контракт опирается на имена файлов и синхронные операции.
- **L:** подтверждённых нарушений в доступных реализациях не выявлено. Семантика отсутствующего файла требует проверки при подстановке нового адаптера.
- **I:** узкие контракты клиента и диспетчера соответствуют потребителям.
- **D:** регистрация адаптеров в точке сборки улучшает границу с HTTP и файловой системой.
- Оценка внутренней политики `CheckingWorkflow` ограничена размером файла.

Не исправляй теоретические архитектурные риски без практической необходимости. Разделение больших файлов не должно становиться поводом для изменения архитектуры.

## 4. Тесты, масштабирование и дополнительные проверки

Эти пункты требуют проверки и отчёта. Вноси изменения только при обнаружении конкретной проблемы.

### 4.1. Конкуренция удаления формы и подготовки комплекта

Провести конкурентный тест на PostgreSQL:

1. Создать комплект.
2. Одновременно запустить удаление формы и подготовку комплекта.
3. Проверить согласованность результата.
4. Убедиться, что форма не удаляется после успешной подготовки.
5. Проверить отсутствие повреждённых состояний и частичных изменений.

Используй существующую блокировку `LockFormSet`. Не заменяй её без доказанной необходимости.

### 4.2. Отказ GameFormsService при приёме работы

Провести интеграционный тест, в котором GameFormsService недоступен или возвращает ошибку во время приёма работы.

Проверить:

- корректный HTTP-ответ;
- отсутствие частично созданного решения;
- отсутствие неконсистентных записей;
- возможность повторить запрос после восстановления поставщика.

### 4.3. SQL-производительность пагинации

Для API игр, комплектов и решений:

- Изучи фактические SQL-запросы.
- Проверь SQL-планы, где это возможно.
- Обрати внимание на глобальные подсчёты и подсчёты внутри запросов страницы.
- Не меняй SQL только ради предполагаемой оптимизации.
- Определи, какие запросы действительно создают существенную нагрузку.

Проведи замеры на двух размерах каталога.

Для каждого размера укажи:

- объём исходных данных;
- время ответа API;
- p95;
- количество SQL-запросов;
- размер HTTP-ответа;
- особенности SQL-плана.

Синтетический бенчмарк предыдущего автора показал уменьшение стартового трафика на 98,41% для 50 игр и 2 500 задач, но он выполнен на другой ревизии и без PostgreSQL. Не выдавай эти результаты за замеры текущей версии.

### 4.4. Доступность фотографий между репликами «Вердикта»

Текущий Compose использует локальный том.

Проверь, что происходит, если работа принимается одной репликой, а фотографии читаются через другую.

Не внедряй объектное хранилище автоматически.

Если текущая схема хранения не обеспечивает доступность фотографий между репликами, зафиксируй ограничение и минимальное необходимое условие для масштабирования. Изменять способ хранения нужно только при наличии прямой необходимости.

## 5. Повторные запросы после сетевого сбоя и идемпотентность

В замечаниях отмечено отличие от Sapientum: повторный приём после потери ответа не имеет контракта возврата уже созданной квитанции.

Сначала изучи текущую обработку повторного `FormId`.

Если повторная отправка того же запроса после потери ответа входит в ожидаемый сценарий проекта, реализуй минимальное поведение:

- повтор того же запроса от той же команды не создаёт вторую работу;
- клиент получает данные уже созданной записи или квитанции;
- повтор не приводит к конфликту только из-за потери первого ответа;
- повтор от другой команды не раскрывает данные чужой работы;
- запрос с несовместимыми данными не перезаписывает существующую работу.

Если существующий контракт не позволяет однозначно определить повтор, не придумывай правила. Опиши ограничение и предложи минимальное изменение контракта отдельно.

В инструкциях для ИИ также должны быть явно описаны ожидаемые ответы для:

- повторной отправки после сетевого сбоя;
- неверной версии фотографии;
- обращения другой команды к чужой работе.

## 6. Что запрещено делать

Не нужно:

- переписывать оба микросервиса;
- менять архитектуру взаимодействия;
- объединять базы данных;
- внедрять новые технологии хранения без необходимости;
- создавать полноценную систему аккаунтов без необходимости;
- менять алгоритмы назначения судей;
- менять бизнес-логику проверки работ;
- переделывать уже работающие механизмы фото и очереди;
- проводить массовый рефакторинг;
- менять дизайн интерфейса;
- оптимизировать не связанные с замечаниями участки;
- удалять тесты или документацию вместо их корректного разделения;
- подменять отсутствующие инструкции для ИИ вымышленным содержанием;
- заявлять о выполнении тестов и замеров, которые фактически не проводились.

Если проблему можно устранить небольшим изменением существующего метода, выбирай именно этот способ.

## 7. Проверка результата

После внесения изменений выполни доступные проверки:

1. Собери оба backend-проекта.
2. Запусти существующие тесты `GameFormsService.Tests`.
3. Запусти существующие тесты `CheckingService.Tests`.
4. Запусти новые API-тесты пагинации для игр, комплектов и решений.
5. Проверь экстремальные значения номера и размера страницы.
6. Проверь тайм-аут и отмену HTTP-запроса к GameFormsService.
7. Проверь отсутствие частично созданного решения при ошибках поставщика.
8. Проверь повторную отправку после восстановления поставщика.
9. Запусти тесты разграничения доступа между командами.
10. Проведи конкурентный тест удаления формы и подготовки комплекта на PostgreSQL.
11. Проверь синтаксис обоих JavaScript-приложений.
12. Проверь корректность подключения разделённых JS-файлов.
13. Проверь конфигурации Docker Compose.
14. Проверь размеры всех изменённых файлов и соблюдение лимитов.
15. Проверь полноту и доступность текстовых инструкций для ИИ.
16. Проведи замеры SQL, p95 и размера ответов на двух объёмах каталога.
17. Проверь доступность фотографий между репликами, если окружение позволяет.
18. Проверь основной сквозной сценарий от выдачи формы до получения результата.

Если тесты невозможно запустить из-за NuGet, недоступности PostgreSQL, отсутствия конфигурации или другой внешней причины — укажи это прямо. Не подменяй реальные проверки статическим анализом.

## 8. Итоговый отчёт

После завершения работы предоставь:

- список исправленных замечаний;
- список изменённых файлов;
- краткое описание изменений;
- результаты сборки;
- результаты существующих и новых тестов;
- результаты проверки пагинации на граничных значениях;
- результаты проверки тайм-аутов и отмены;
- результаты проверки разграничения доступа между командами;
- результаты конкурентных проверок на PostgreSQL;
- подтверждение соблюдения лимитов размеров файлов;
- перечень доступных инструкций для ИИ;
- результаты замеров SQL, p95 и размера ответов;
- результаты проверки фотографий между репликами;
- оставшиеся ограничения и проверки, которые не удалось выполнить.

Отдельно укажи SHA итогового коммита.

Не включай в отчёт изменения, которые фактически не выполнялись.

---

## ГЛАВНОЕ ТРЕБОВАНИЕ

**Не создавай новый проект и не переписывай существующий. Не трогай то, что уже работает. Устрани конкретные замечания повторной проверки минимальными изменениями, сохранив архитектуру и существующие контракты там, где их изменение не требуется.**

Основной сценарий должен продолжить работать:

Публикация задачи → назначение задач → подготовка комплекта → печать → выдача формы → приём работы → подтверждение фото → назначение судьи → вынесение вердикта → получение результата.

Репозиторий клонирован; ветка development точно совпадает с указанным HEAD 2d1ed65a…. Изучу код, тесты и исходные материалы, затем внесу точечные изменения. В отчёте отдельно отмечу выполненные проверки и те, которые не удастся запустить в окружении.


Ran commands
4

Start Подготовка .NET SDK

Ran commands
3
Wrote
repo/checking-service/CheckingService/Security/RequireTeamAttribute.cs
67 lines
open
RequireTeamAttribute.cs
PLAIN
using System.Security.Cryptography;
using System.Text;
using CheckingService.Data;
using CheckingService.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace CheckingService.Security;

// Minimal server-issued team credentials, not a user/account system.
// Demo preserves the existing local-only API. Tournament mode must use Keys.
public sealed class RequireTeamAttribute : Attribute, IAsyncActionFilter
{
    public const string TeamContextKey = "AuthenticatedTeam";

    private static bool Matches(string supplied, string expected) =>
        !string.IsNullOrWhiteSpace(expected) && CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(supplied)),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var config = http.RequestServices.GetRequiredService<IConfiguration>();
        var mode = config["TeamAuthentication:Mode"] ?? "Demo";
        if (mode == "Demo") { await next(); return; }
        if (mode != "Keys")
        {
            context.Result = new StatusCodeResult(503);
            return;
        }
        if (Matches(http.Request.Headers["X-Organizer-Key"].ToString(), config["OrganizerApiKey"] ?? ""))
        { await next(); return; }
        var auth = http.Request.Headers.Authorization.ToString();
        var token = auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? auth[7..] : "";
        var teams = config.GetSection("TeamAuthentication:Keys").GetChildren()
            .Where(entry => Matches(token, entry.Value ?? "")).Select(entry => entry.Key).ToArray();
        if (teams.Length != 1)
        {
            context.Result = new UnauthorizedObjectResult(new { error = "Требуется ключ команды." });
            return;
        }
        var team = teams[0];
        http.Items[TeamContextKey] = team;
        if (context.ActionArguments.Values.OfType<SubmitRequest>().FirstOrDefault() is { } input
            && input.TeamId.Trim() != team)
        {
            context.Result = new ForbidResult();
            // No authentication handler is used by this minimal credential filter.
            context.Result = new StatusCodeResult(403);
            return;
        }
        if (context.ActionArguments.TryGetValue("id", out var value) && value is int id)
        {
            var db = http.RequestServices.GetRequiredService<AppDbContext>();
            if (!await db.Submissions.AnyAsync(s => s.Id == id && s.TeamId == team, http.RequestAborted))
            {
                // Same response for absent and foreign IDs: no existence disclosure.
                context.Result = new NotFoundObjectResult(new { error = "Решение не найдено." });
                return;
            }
        }
        await next();
    }
}
Open

Ran commands
1

Start Сборка и тесты

Ran commands
4
В указанном HEAD переполнение пагинации и отсутствие тайм-аута действительно остались. Конкурентный тест удаления формы и подготовки комплекта уже есть — сохраню его и попробую запустить на PostgreSQL.

PDF содержит текстовый слой на всех 153 страницах: он извлечён без пересказа в Markdown. Схема разделена на четыре изображения без изменения пикселей, с перекрытием границ. Большие файлы кода разделены по сценариям; порядок загрузки JS сохранён.


Ran commands
3

Start PostgreSQL для проверок
Wrote
repo/checking-service/CheckingService.Tests/PaginationTests.cs
37 lines
open
PaginationTests.cs
PLAIN
using System.Net;
using System.Text.Json;
using Xunit;

namespace CheckingService.Tests;

public class PaginationTests
{
    [Theory]
    [InlineData(1, 2, 1, 2, 2)]
    [InlineData(2, 2, 2, 2, 1)]
    [InlineData(3, 2, 3, 2, 0)]
    [InlineData(int.MaxValue, 1, int.MaxValue, 1, 0)]
    [InlineData(int.MaxValue, 100, int.MaxValue, 100, 0)]
    [InlineData(1, int.MaxValue, 1, 100, 3)]
    [InlineData(0, 0, 1, 1, 1)]
    [InlineData(-1, -1, 1, 1, 1)]
    public async Task SubmissionPages(int page, int size, int expectedPage, int expectedSize, int count)
    {
        await using var app = await TestApp.CreateDatabase();
        using var http = app.Start();
        var empty = await http.GetFromJsonAsync<JsonElement>("/api/submissions?page=1&pageSize=2");
        Assert.Equal(0, empty.GetProperty("totalCount").GetInt32());
        Assert.Empty(empty.GetProperty("items").EnumerateArray());
        for (var i = 1; i <= 3; i++) await app.AddSubmission(formId: i);
        var response = await http.GetAsync($"/api/submissions?page={page}&pageSize={size}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(3, result.GetProperty("totalCount").GetInt32());
        Assert.Equal(expectedPage, result.GetProperty("page").GetInt32());
        Assert.Equal(expectedSize, result.GetProperty("pageSize").GetInt32());
        Assert.Equal(count, result.GetProperty("items").GetArrayLength());
        if (count > 0) Assert.Equal(3 - (expectedPage - 1) * expectedSize,
            result.GetProperty("items")[0].GetProperty("id").GetInt32());
    }
}
Open

Ran commands
1

Edited files
2
ProviderBudgetTests.cs
PLAIN
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using CheckingService.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CheckingService.Tests;

public class ProviderBudgetTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task FailedReceive_IsAtomic_AndRetryAfterRecoveryWorks(bool cancelCaller, bool failTask)
    {
        var recovered = false;
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var provider = builder.Build();
        provider.MapGet("/api/forms/issued", async (HttpContext context) =>
        {
            if (!recovered && !failTask)
            {
                entered.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, context.RequestAborted); }
                catch (OperationCanceledException) { cancelled.TrySetResult(); throw; }
            }
            return Results.Json(new[] { new IssuedForm(101, 1, "game", "team-1", 5, "condition") });
        });
        provider.MapGet("/api/tasks/5", () => !recovered && failTask
            ? Results.StatusCode(503)
            : Results.Json(new TaskReference("42", "condition", 7)));
        await provider.StartAsync();
        var address = provider.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses.Single();
        await using var app = await TestApp.CreateDatabase();
        Environment.SetEnvironmentVariable("GameFormsTimeoutSeconds", "0.4");
        try
        {
            using var http = app.Start(gameFormsUrl: address);
            var payload = new { teamId = "team-1", gameId = 1, formId = 101, taskId = 5, answer = "42" };
            using var cts = new CancellationTokenSource();
            var watch = Stopwatch.StartNew();
            var receiving = http.PostAsJsonAsync("/api/submissions", payload, cts.Token);
            if (cancelCaller)
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
                cts.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await receiving);
            }
            else Assert.Equal(HttpStatusCode.BadGateway, (await receiving).StatusCode);
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Elapsed: {watch.Elapsed}");
            if (!failTask) await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await using (var db = app.Db())
            {
                Assert.Equal(0, await db.Submissions.CountAsync());
                Assert.Equal(0, await db.CheckRequests.CountAsync());
            }
            recovered = true;
            Assert.Equal(HttpStatusCode.Created, (await http.PostAsJsonAsync("/api/submissions", payload)).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await http.PostAsJsonAsync("/api/submissions", payload)).StatusCode);
            await using var finalDb = app.Db();
            Assert.Equal(1, await finalDb.Submissions.CountAsync());
        }
        finally { Environment.SetEnvironmentVariable("GameFormsTimeoutSeconds", null); }
    }
}
Open
TeamAuthorizationTests.cs
PLAIN
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CheckingService.Models;
using Microsoft.EntityFrameworkCore;
using SkiaSharp;
using Xunit;

namespace CheckingService.Tests;

public class TeamAuthorizationTests
{
    [Fact]
    public async Task TeamCredentials_IsolateSubmissionsAndPhotos_OrganizerStillWorks()
    {
        await using var app = await TestApp.CreateDatabase();
        var own = await app.AddSubmission(SubmissionStatus.PhotoInvalid);
        var other = await app.AddSubmission(formId: 102);
        await using (var db = app.Db())
        {
            (await db.Submissions.SingleAsync(s => s.Id == other.Id)).TeamId = "team-2";
            await db.SaveChangesAsync();
        }
        Environment.SetEnvironmentVariable("TeamAuthentication__Mode", "Keys");
        Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", "secret-one");
        Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", "secret-two");
        try
        {
            using var organizer = app.Start();
            using var team = app.CreateAnonymousClient();
            team.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-one");
            using var foreign = app.CreateAnonymousClient();
            foreign.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "secret-two");
            using var anonymous = app.CreateAnonymousClient();
            foreach (var http in new[] { anonymous, foreign })
            {
                var expected = http == anonymous ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound;
                Assert.Equal(expected, (await http.GetAsync($"/api/submissions/{own.Id}")).StatusCode);
                Assert.Equal(expected, (await http.GetAsync($"/api/submissions/{own.Id}/photo?version=x")).StatusCode);
                Assert.Equal(expected, (await http.PostAsJsonAsync($"/api/submissions/{own.Id}/resubmit", new { answer = "stolen" })).StatusCode);
                Assert.Equal(expected, (await http.PostAsJsonAsync($"/api/submissions/{own.Id}/validate-photo",
                    new { photoVersion = "x", isPhotoReadable = true, isAnswerVisible = true })).StatusCode);
                using var blocked = Photo();
                Assert.Equal(expected, (await http.PostAsync($"/api/submissions/{own.Id}/photo", blocked)).StatusCode);
            }
            Assert.Equal(HttpStatusCode.Forbidden, (await team.PostAsJsonAsync("/api/submissions",
                new { teamId = "team-2", gameId = 1, formId = 102, taskId = 5, answer = "42" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await team.GetAsync($"/api/submissions/{own.Id}")).StatusCode);
            var list = await team.GetFromJsonAsync<JsonElement>("/api/submissions?page=1&pageSize=10");
            Assert.Equal(1, list.GetProperty("totalCount").GetInt32());
            Assert.Equal(HttpStatusCode.OK, (await team.PostAsJsonAsync($"/api/submissions/{own.Id}/resubmit", new { answer = "42" })).StatusCode);
            using var content = Photo();
            var upload = await team.PostAsync($"/api/submissions/{own.Id}/photo", content);
            Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
            var body = await upload.Content.ReadFromJsonAsync<JsonElement>();
            var version = body.GetProperty("photoPath").GetString();
            Assert.Equal(HttpStatusCode.OK, (await team.GetAsync($"/api/submissions/{own.Id}/photo?version={version}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await team.PostAsJsonAsync($"/api/submissions/{own.Id}/validate-photo",
                new { photoVersion = version, isPhotoReadable = true, isAnswerVisible = true })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await organizer.GetAsync("/api/checks/queue")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await organizer.GetAsync($"/api/submissions/{other.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/submissions")).StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("TeamAuthentication__Mode", null);
            Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-1", null);
            Environment.SetEnvironmentVariable("TeamAuthentication__Keys__team-2", null);
        }
    }

    private static MultipartFormDataContent Photo()
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(SKColors.Blue);
        using var image = SKImage.FromBitmap(bitmap);
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(image.Encode(SKEncodedImageFormat.Png, 100).ToArray());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        content.Add(file, "file", "photo.png");
        content.Add(new StringContent("101"), "photoFormId");
        return content;
    }
}
Open

Ran commands
5

Start Диагностика новых интеграционных тестов

Ran commands
4

Start Повторная сборка и тесты после настройки доступа

Start Листок — проверочный API

Start Вердикт — проверочный API

Ran commands
1
Wrote
repo/docs/verification/benchmark.py
90 lines
open
benchmark.py
PYTHON
"""Run against the isolated migrated bench_gameforms/bench_checking databases only.
API processes must log EF commands to /home/user/bench-gf.log and bench-check.log.
No third-party Python dependencies. Destructive ONLY for these named benchmark databases.
"""
import http.client
import json
import math
from pathlib import Path
import re
import statistics
import subprocess
import time

OUT = Path(__file__).parent

def sql(database, statement):
    return subprocess.check_output(['psql', '-X', '-h', '127.0.0.1', '-U', 'postgres',
        '-d', database, '-v', 'ON_ERROR_STOP=1', '-At', '-c', statement], text=True)

def seed(n):
    sql('bench_gameforms', f'''
    TRUNCATE "Forms", "FormSets", "Tasks", "Games" RESTART IDENTITY CASCADE;
    INSERT INTO "Games" ("Id","Name","Description","Rules","FormRules","Status","CreatedAt")
    SELECT i,'Game '||i,'','','','Published','2026-12-18T00:00:00Z' FROM generate_series(1,{n}) i;
    INSERT INTO "Tasks" ("GameId","Title","Condition","CorrectAnswer","Points","Status","CreatedAt")
    SELECT g,'Task '||t,repeat('condition ',20),'42',7,'Published','2026-12-18T00:00:00Z'
    FROM generate_series(1,{n}) g CROSS JOIN generate_series(1,50) t;
    INSERT INTO "FormSets" ("GameId","TeamId","Status","CreatedAt")
    SELECT g,'team-'||t,'Created','2026-12-18T00:00:00Z'
    FROM generate_series(1,{n}) g CROSS JOIN generate_series(1,50) t;
    ANALYZE;
    ''')
    sql('bench_checking', f'''
    TRUNCATE "CheckResults", "CheckRequests", "Submissions" RESTART IDENTITY CASCADE;
    INSERT INTO "Submissions" ("TeamId","GameId","GameName","FormId","TaskId","Answer",
      "TaskCondition","CorrectAnswer","Status","CreatedAt","TaskPoints","TaskPointsCaptured")
    SELECT 'team-'||i,1,'Game',i,i,'42',repeat('condition ',20),'42','Created',
      '2026-12-18T00:00:00Z',7,true FROM generate_series(1,{n*50}) i;
    ANALYZE;
    ''')

def read(conn, path):
    before = time.perf_counter()
    conn.request('GET', path, headers={'X-Organizer-Key': 'bench-secret'})
    response = conn.getresponse()
    content = response.read()
    elapsed = (time.perf_counter() - before) * 1000
    assert response.status == 200, (response.status, content)
    return elapsed, len(content)

def queries(fragment):
    pattern = r'Executed DbCommand[^\n]*\n(.*?)(?=\n(?:info|warn|fail|dbug):|\Z)'
    return ['\n'.join(line[6:] if line.startswith('      ') else line
        for line in match.splitlines()).strip() for match in re.findall(pattern, fragment, re.S)]

results = []
for n in (50, 500):
    seed(n)
    for label, port, path, logfile, database in [
        ('games',8080,'/api/games?page=1&pageSize=20','/home/user/bench-gf.log','bench_gameforms'),
        ('formsets',8080,'/api/formsets?gameId=1&page=1&pageSize=20','/home/user/bench-gf.log','bench_gameforms'),
        ('submissions',8090,'/api/submissions?page=1&pageSize=20','/home/user/bench-check.log','bench_checking')]:
        conn = http.client.HTTPConnection('127.0.0.1', port, timeout=30)
        for _ in range(3): read(conn,path)
        log = Path(logfile)
        offset = log.stat().st_size
        times, sizes = zip(*(read(conn,path) for _ in range(30)))
        fragment = log.read_bytes()[offset:].decode()
        commands = queries(fragment)
        # Background recovery commands are explicitly excluded from API query counts.
        commands = [q for q in commands if '"CheckRequests"' not in q]
        unique = list(dict.fromkeys(commands))
        (OUT/f'sql-{n}-{label}.sql').write_text('\n\n'.join(unique)+'\n')
        plans=[]
        for query in unique:
            executable = re.sub(r'LIMIT @\w+', 'LIMIT 20', query)
            executable = re.sub(r'OFFSET @\w+', 'OFFSET 0', executable)
            executable = re.sub(r'@\w+', '1', executable)
            plans.append(sql(database, 'EXPLAIN (ANALYZE, BUFFERS, FORMAT TEXT) '+executable))
        (OUT/f'plan-{n}-{label}.txt').write_text('\n\n'.join(plans))
        row = dict(games=n,tasks=n*50,formsets=n*50,submissions=n*50,
            endpoint=path,samples=30,warmup=3,mean_ms=statistics.mean(times),
            p95_ms=sorted(times)[math.ceil(.95*len(times))-1],
            sql_commands=len(commands),sql_per_request=len(commands)/30,
            response_bytes=sorted(set(sizes)),durations_ms=times)
        results.append(row)
        print(json.dumps(row),flush=True)
        conn.close()
(OUT/'benchmark-results.json').write_text(json.dumps(results,indent=2)+'\n')
Open

Start Замеры SQL и API на двух объёмах

Ran commands
2

Start Повтор замеров с полным сбором SQL-лога

Ran commands
3
get_process_output

Start Итоговые замеры SQL

Ran commands
1
Wrote
repo/docs/verification/browser-smoke.js
46 lines
open
browser-smoke.js
JS
// Uses environment-provided Playwright, no project dependency added.
const { chromium } = require('/opt/playwright/node_modules/playwright');
const fs = require('fs');
const path = require('path');
(async () => {
  const browser = await chromium.launch({ executablePath: '/opt/playwright/browsers/chromium-1247/chrome-linux64/chrome', headless: true, args: ['--no-sandbox'] });
  const results = [];
  for (const [service, port] of [['gameforms-service', 8080], ['checking-service', 8090]]) {
    const page = await browser.newPage();
    const errors = [], scripts = [];
    page.on('pageerror', e => errors.push(e.message));
    page.on('dialog', d => d.accept('bench-secret'));
    await page.route('http://app.test/**', async route => {
      const url = new URL(route.request().url());
      if (url.pathname.startsWith('/api/')) {
        const response = await route.fetch({url: `http://127.0.0.1:${port}${url.pathname}${url.search}`});
        return route.fulfill({response});
      }
      const name = url.pathname === '/' ? 'index.html' : url.pathname.slice(1);
      if (name.endsWith('.js')) scripts.push(name);
      const file = path.resolve(__dirname, '..', '..', service, 'frontend', name);
      if (!fs.existsSync(file)) return route.fulfill({status:404, body:'not found'});
      return route.fulfill({path:file, contentType: name.endsWith('.js') ? 'text/javascript' : name.endsWith('.css') ? 'text/css' : 'text/html'});
    });
    await page.goto('http://app.test/');
    await page.waitForLoadState('networkidle');
    if (service === 'checking-service') {
      await page.locator('#loginForm input[name=name]').fill('Smoke participant');
      await page.locator('#loginForm input[value=participant]').check();
      await page.locator('#loginForm').evaluate(form => form.requestSubmit());
      await page.waitForLoadState('networkidle');
      await page.waitForFunction(() => document.querySelector('#participantView').hidden === false);
    } else {
      await page.waitForFunction(() => document.querySelectorAll('.game-card, .card').length > 0);
    }
    if (errors.length) throw Error(JSON.stringify(errors));
    const expected = service === 'checking-service' ? ['app.js','checking.js','participants.js','events.js'] : ['app.js','views.js','events.js'];
    if (JSON.stringify(scripts) !== JSON.stringify(expected)) throw Error('Wrong script order: '+scripts);
    results.push({service, scripts, pageErrors:errors, status:'passed'});
    await page.close();
  }
  await browser.close();
  fs.writeFileSync(path.join(__dirname,'browser-results.json'), JSON.stringify(results,null,2)+'\n');
  console.log(results);
})().catch(e => { console.error(e); process.exitCode=1; });
Open

Ran tools
2

Ran commands
3
Wrote
repo/docs/verification/e2e.py
56 lines
open
e2e.py
PYTHON
"""Smoke scenario against isolated benchmark API ports (run after benchmark.py)."""
import base64
import http.client
import json
from pathlib import Path
import subprocess

OUT = Path(__file__).parent
steps = []

def call(port, method, path, body=None, content_type='application/json'):
    http = http.client.HTTPConnection('127.0.0.1', port, timeout=30)
    if body is not None and not isinstance(body, bytes): body = json.dumps(body).encode()
    http.request(method, path, body=body, headers={'X-Organizer-Key':'bench-secret','Content-Type':content_type})
    response = http.getresponse()
    data = response.read()
    steps.append(dict(port=port,method=method,path=path,status=response.status))
    assert 200 <= response.status < 300, (response.status,data)
    http.close()
    if response.getheader('Content-Type','').startswith('application/json'): return json.loads(data)
    return data

# Avoid explicit-ID benchmark fixtures colliding with identity sequences.
subprocess.run(['psql','-X','-h','127.0.0.1','-U','postgres','-d','bench_gameforms','-v','ON_ERROR_STOP=1','-c',
    'SELECT setval(pg_get_serial_sequence(\'"Games"\',\'Id\'),(SELECT max("Id") FROM "Games"));'],check=True,capture_output=True)
game = call(8080,'POST','/api/games',dict(name='E2E',description=''))['id']
call(8080,'POST',f'/api/games/{game}/publish',{})
task = call(8080,'POST','/api/tasks',dict(gameId=game,title='Task',condition='6*7?',correctAnswer='42',points=7))['id']
call(8080,'POST',f'/api/tasks/{task}/publish',{})
set_id = call(8080,'POST','/api/formsets/generate',dict(gameId=game,teamIds=['e2e-team']))[0]['id']
form = call(8080,'POST','/api/forms',dict(formSetId=set_id,taskId=task))['id']
for action in ['prepare','print','issue']: call(8080,'POST',f'/api/formsets/{set_id}/{action}',{})
# A form id may overlap the synthetic checking fixture: remove only that benchmark row.
subprocess.run(['psql','-X','-h','127.0.0.1','-U','postgres','-d','bench_checking','-v','ON_ERROR_STOP=1','-c',
    f'DELETE FROM "Submissions" WHERE "FormId"={form};'],check=True,capture_output=True)
payload = dict(teamId='e2e-team',gameId=game,formId=form,taskId=task,answer='42')
submission = call(8090,'POST','/api/submissions',payload)['id']
assert call(8090,'POST','/api/submissions',payload)['id'] == submission
judge = call(8090,'POST','/api/judges',dict(name='E2E judge',role='Judge',isAvailable=True))['id']
png = base64.b64decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=')
boundary='E2EBoundary'
body=(f'--{boundary}\r\nContent-Disposition: form-data; name="photoFormId"\r\n\r\n{form}\r\n'
      f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="photo.png"\r\nContent-Type: image/png\r\n\r\n').encode()+png+f'\r\n--{boundary}--\r\n'.encode()
upload=call(8090,'POST',f'/api/submissions/{submission}/photo',body,'multipart/form-data; boundary='+boundary)
version=upload['photoPath']
assert call(8090,'GET',f'/api/submissions/{submission}/photo?version={version}') == png
call(8090,'POST',f'/api/submissions/{submission}/validate-photo',dict(photoVersion=version,isPhotoReadable=True,isAnswerVisible=True))
checks=call(8090,'GET',f'/api/judges/{judge}/checks')
check=next(c['id'] for c in checks if c['submissionId']==submission)
call(8090,'POST',f'/api/checks/{check}/accept',dict(judgeId=judge))
result=call(8090,'POST',f'/api/checks/{check}/complete',dict(judgeId=judge,isCorrect=True,comment='E2E'))
assert result['pointsAwarded']==7
assert call(8090,'GET',f'/api/results/{result["id"]}')['pointsAwarded']==7
(OUT/'e2e-results.json').write_text(json.dumps(dict(steps=steps,submission=submission,photoVersion=version,result=result),indent=2)+'\n')
print('PASS',submission,version,result)
Open

Ran commands
3
Проверки на PostgreSQL прошли: GameFormsService.Tests — 20/20, CheckingService.Tests — 40/40, включая новые проверки пагинации, тайм-аута, отмены и доступа команд. Сквозной API-сценарий от публикации задачи до результата с 7 баллами также выполнен. Разделённые JS-файлы проверены в Chromium: ошибок исполнения нет.

Замеры на двух объёмах каталога собраны вместе с SQL и планами EXPLAIN ANALYZE. Проверка фотографий через вторую реплику ещё идёт.


Start Вторая реплика Вердикта — проверка фотографий
:8092

Ran commands
3

Start Финальные тесты Вердикта, включая отмену второго HTTP-чтения
Wrote
repo/docs/prompts/review-instructions.md
434 lines
open
Инструкция повторной проверки от 18 декабря 2026
MD
Инструкция повторной проверки от 18 декабря 2026
Ниже — текст задания пользователя на текущие исправления. Это новая инструкция, а не реконструкция переписки из PDF. В конце отдельно зафиксированы выбранные ответы API.

Задача: устранение замечаний повторной проверки PR № 2 от 18 декабря 2026 года

Необходимо доработать существующий проект микросервисов «Листок» и «Вердикт» по результатам повторной проверки.

Проверяемая ревизия:

PR: № 2.
Дата проверки: 18 декабря 2026 года.
HEAD: 2d1ed65a319140fe343fb0e18b971b80f05a36e7.
BASE: 51f63a346f5fc9b29197e883a1eee2490f77943d.
Предыдущая проверка после отзыва: b901457f.
Главный принцип
Исправляй только то, что прямо указано в замечаниях. Не переписывай существующий проект, не усложняй архитектуру и не добавляй функциональность, которая не требуется для устранения проблем.

Перед началом работы:

Изучи актуальное состояние репозитория.
Проверь, какие замечания уже исправлены в указанном HEAD.
Не повторяй выполненные исправления.
Используй существующие классы, методы, интерфейсы, модели, транзакции и механизмы блокировок.
Если проблему можно устранить изменением существующего метода, не создавай новый сервис.
Не переписывай работающие части системы.
Не меняй архитектуру взаимодействия микросервисов.
Не объединяй базы данных.
Не меняй API-контракты без необходимости.
Не удаляй существующие тесты и функциональность.
Не добавляй новые библиотеки и зависимости без прямой необходимости.
Не проводи массовый рефакторинг ради SOLID.
Не исправляй посторонние проблемы.
Не утверждай, что тесты пройдены, если они фактически не запускались.
Приоритет — минимальные изменения существующего кода, полностью устраняющие конкретные замечания.

Обязательные доработки
2.1. Сделать ключевые материалы проверяемыми

Проверка выявила превышение установленных ограничений по размеру файлов.

Лимит кода: 20 000 байт.

Превышают лимит:

ФайлТекущий размерCheckingWorkflow.cs25 440 байтchecking-service/frontend/app.js43 862 байтаFormSetConcurrencyTests.cs30 572 байтаgameforms-service/frontend/app.js26 905 байт

Лимит документации: 1 000 000 байт.

Превышают лимит:

ФайлТекущий размерПромты.pdf4 223 807 байтTournament Management Flow.png1 831 268 байт

Необходимо:

Код:

Разделить большие файлы по ответственности или сценариям.
Каждый получившийся файл должен укладываться в лимит 20 000 байт.
Сохранить существующую функциональность и поведение.
Не менять публичные контракты без необходимости.
Не создавать искусственные файлы с бессмысленным разделением кода.
Сохранить все существующие тесты и их проверки.
Сохранить порядок операций и бизнес-логику CheckingWorkflow.
Проверить подключения разделённых JS-файлов и корректность их загрузки браузером.
Документация:

Заменить Промты.pdf на Markdown или несколько Markdown-файлов.
Каждый файл должен укладываться в лимит 1 000 000 байт.
Сохранить полный текст реально использованных инструкций для ИИ, включая задания на исправления.
Не заменять инструкции кратким пересказом.
Не придумывать содержание актуального PDF, если его исходный текст недоступен.
Найти исходные инструкции в репозитории, истории Git или других имеющихся материалах.
Если восстановить полный текст невозможно, явно указать, какие материалы отсутствуют, и не выдавать реконструкцию за оригинал.
Для Tournament Management Flow.png уменьшить изображение без потери читаемости либо разделить схему на несколько изображений, каждое из которых укладывается в лимит.
Если схема может быть корректно представлена текстом, допускается добавить Markdown-описание сценария.
Не удалять исходные материалы до проверки того, что их содержание сохранено.
Важно: наличие инструкций для ИИ подтверждалось предыдущим отзывом. Для текущей приёмки требуется доступный текст именно использованных инструкций, в том числе заданий на исправления.

2.2. [P2] Исправить переполнение при вычислении смещения пагинации

Проверить следующие места:

gameforms-service/GameFormsService/Controllers/GamesController.cs
gameforms-service/GameFormsService/Controllers/FormSetsController.cs
checking-service/CheckingService/Controllers/SubmissionsController.cs
Проблема:

Смещение страницы вычисляется в int до передачи значения в Skip.

Пример проблемной формулы:

text

(currentPage - 1) * currentPageSize
Произведение двух значений int может переполниться. Большой номер страницы способен привести к неверному смещению и нарушению контракта пагинации.

Необходимо:

Проверять допустимость номера страницы до вычисления смещения.
Проверять допустимость размера страницы до вычисления смещения.
Проверять диапазон произведения до вызова Skip.
Использовать безопасное вычисление, например с промежуточным типом long.
Не допускать отрицательных и переполненных значений смещения.
Установить разумный верхний предел размера страницы, если его ещё нет.
Согласовать поведение пагинации для игр, комплектов и решений.
Явно определить ответ API для страницы за пределами результатов.
Сохранить существующие фильтры, сортировку и формат ответа.
Особенно важно: проверка должна происходить до вызова Skip, а не после него и не после преобразования переполненного результата обратно в int.

Для страницы за пределами результатов выбери единое предсказуемое поведение, совместимое с существующим API. Если текущий контракт предполагает пустой список и корректные метаданные пагинации, сохрани именно это поведение.

Добавить API-тесты для всех трёх списков:

первая страница;
последняя непустая страница;
страница сразу за пределами результатов;
пустой список;
экстремально большой допустимый номер страницы;
номер страницы, произведение которого с размером страницы может переполнить int;
экстремально большой размер страницы;
нулевые и отрицательные значения, если они могут попасть в API.
Проверить, что:

сервер не возвращает случайную страницу;
сервер не выполняет запрос с отрицательным смещением;
переполнение не приводит к исключению или некорректному результату;
поведение игр, комплектов и решений согласовано.
Не создавай отдельную сложную подсистему пагинации. Если достаточно небольшого общего метода или локальных проверок в существующих контроллерах, используй наиболее простой вариант.

2.3. [P2] Ограничить ожидание сервиса форм

Проверить:

checking-service/CheckingService/Program.cs;
checking-service/CheckingService/Services/GameFormsClient.cs;
места вызова клиента при приёме работы.
Проблема:

HTTP-клиент преобразует ошибки чтения в HTTP 502, однако регистрация клиента не задаёт бюджет времени для операции, а контракт клиента не принимает отмену запроса.

При зависании GameFormsService запросы на приём работ могут накапливаться.

Необходимо:

Задать короткий конфигурируемый бюджет времени для существующей HTTP-интеграции.
Использовать существующую конфигурацию проекта, если она подходит.
Добавить поддержку CancellationToken в контракт клиента.
Передавать токен отмены по всей цепочке вызовов.
Использовать токен отмены входящего HTTP-запроса, где это применимо.
Корректно обрабатывать тайм-аут и отмену клиентом.
Сохранить существующую обработку ошибок недоступности поставщика, включая HTTP 502, если это соответствует текущему контракту.
Не превращать отмену исходного запроса клиентом в обычную ошибку поставщика.
Не допустить создания частично заполненного решения при ошибке обращения к GameFormsService.
Не создавать дополнительные записи, если получение или проверка данных формы завершились ошибкой.
Добавить интеграционные тесты.

Сценарий A. Поставщик зависает:

Смоделировать зависший или не отвечающий вовремя GameFormsService.
Убедиться, что запрос завершается в пределах установленного бюджета.
Проверить ожидаемый HTTP-ответ.
Убедиться, что решение не создано частично.
Сценарий B. Клиент отменяет запрос:

Начать приём работы.
Отменить исходный HTTP-запрос.
Убедиться, что отмена передаётся по цепочке вызовов.
Проверить отсутствие частично созданного решения.
Сценарий C. Повтор после восстановления:

Восстановить доступность GameFormsService.
Повторить отправку работы.
Убедиться, что запрос обрабатывается штатно и не зависит от предыдущего неудачного обращения.
Не добавляй универсальную систему повторов, очередей или circuit breaker. Это ограничение существующей HTTP-интеграции, а не повод создавать новую инфраструктуру.

2.4. [P1 перед открытием стенда реальным участникам] Привязать решения и фотографии к аутентифицированной команде

Файл:

checking-service/CheckingService/Controllers/SubmissionsController.cs

Проблема:

README явно оговаривает локальный режим. Организаторский ключ закрывает операции жюри и результаты, однако участнические маршруты принимают идентификатор решения без проверки владельца.

Перед открытием стенда реальным участникам необходимо обеспечить разграничение доступа.

Требования:

У каждой работы должна быть определена команда-владелец.
Чтение работы доступно только аутентифицированной команде-владельцу.
Изменение работы доступно только команде-владельцу.
Получение, добавление и изменение фотографий должно проверять принадлежность работы команде.
Запрос от другой команды должен отклоняться.
Нельзя полагаться исключительно на переданный клиентом идентификатор команды или решения.
Нельзя полагаться на скрытие кнопок и элементов интерфейса.
Проверка принадлежности должна выполняться на backend.
Существующие операции организатора и жюри должны продолжить работать.
Локальный демонстрационный режим, описанный в README, не должен быть случайно сломан.
Перед реализацией:

Изучи существующие механизмы аутентификации, роли и конфигурацию.
Определи, существует ли надёжный способ установить идентификатор команды из проверенного контекста запроса.
Используй существующий механизм, если он подходит.
Не создавай полноценную систему регистрации, аккаунтов, восстановления паролей и управления пользователями, если это не требуется.
Не считай произвольный заголовок с идентификатором команды полноценной аутентификацией без проверки его происхождения.
Если для реального турнира необходим внешний механизм аутентификации или отдельная конфигурация, реализуй минимально необходимую серверную проверку и явно опиши оставшиеся требования к развёртыванию.

Добавить тесты:

Аутентифицированная команда может прочитать свою работу.
Аутентифицированная команда может изменить свою работу.
Команда может работать со своими фотографиями.
Другая команда не может прочитать чужую работу.
Другая команда не может изменить чужую работу.
Другая команда не может получить или изменить чужие фотографии.
Запрос без аутентификации не получает доступ к защищённым участническим операциям.
Организаторские операции продолжают работать с соответствующими правами.
Не выдавай демонстрационный выбор роли в интерфейсе за полноценную серверную аутентификацию.

Архитектура и SOLID — сохранить существующие границы
Сохраняй существующее разделение ответственности:

«Листок» владеет играми, задачами, комплектами и выдачей бланков.
«Вердикт» владеет решениями, фотографиями, очередью жюри и результатами.
Базы данных остаются раздельными.
Зависимость по HTTP направлена от «Вердикта» к «Листку».
Снимок условия, эталона и стоимости обеспечивает независимость последующей проверки от доступности каталога.
Учитывай выводы проверки:

S: выделение диспетчера и хранилища устранило часть смешения причин изменений.
O: риск остаётся при появлении второго механизма хранения, поскольку контракт опирается на имена файлов и синхронные операции.
L: подтверждённых нарушений в доступных реализациях не выявлено. Семантика отсутствующего файла требует проверки при подстановке нового адаптера.
I: узкие контракты клиента и диспетчера соответствуют потребителям.
D: регистрация адаптеров в точке сборки улучшает границу с HTTP и файловой системой.
Оценка внутренней политики CheckingWorkflow ограничена размером файла.
Не исправляй теоретические архитектурные риски без практической необходимости. Разделение больших файлов не должно становиться поводом для изменения архитектуры.

Тесты, масштабирование и дополнительные проверки
Эти пункты требуют проверки и отчёта. Вноси изменения только при обнаружении конкретной проблемы.

4.1. Конкуренция удаления формы и подготовки комплекта

Провести конкурентный тест на PostgreSQL:

Создать комплект.
Одновременно запустить удаление формы и подготовку комплекта.
Проверить согласованность результата.
Убедиться, что форма не удаляется после успешной подготовки.
Проверить отсутствие повреждённых состояний и частичных изменений.
Используй существующую блокировку LockFormSet. Не заменяй её без доказанной необходимости.

4.2. Отказ GameFormsService при приёме работы

Провести интеграционный тест, в котором GameFormsService недоступен или возвращает ошибку во время приёма работы.

Проверить:

корректный HTTP-ответ;
отсутствие частично созданного решения;
отсутствие неконсистентных записей;
возможность повторить запрос после восстановления поставщика.
4.3. SQL-производительность пагинации

Для API игр, комплектов и решений:

Изучи фактические SQL-запросы.
Проверь SQL-планы, где это возможно.
Обрати внимание на глобальные подсчёты и подсчёты внутри запросов страницы.
Не меняй SQL только ради предполагаемой оптимизации.
Определи, какие запросы действительно создают существенную нагрузку.
Проведи замеры на двух размерах каталога.

Для каждого размера укажи:

объём исходных данных;
время ответа API;
p95;
количество SQL-запросов;
размер HTTP-ответа;
особенности SQL-плана.
Синтетический бенчмарк предыдущего автора показал уменьшение стартового трафика на 98,41% для 50 игр и 2 500 задач, но он выполнен на другой ревизии и без PostgreSQL. Не выдавай эти результаты за замеры текущей версии.

4.4. Доступность фотографий между репликами «Вердикта»

Текущий Compose использует локальный том.

Проверь, что происходит, если работа принимается одной репликой, а фотографии читаются через другую.

Не внедряй объектное хранилище автоматически.

Если текущая схема хранения не обеспечивает доступность фотографий между репликами, зафиксируй ограничение и минимальное необходимое условие для масштабирования. Изменять способ хранения нужно только при наличии прямой необходимости.

Повторные запросы после сетевого сбоя и идемпотентность
В замечаниях отмечено отличие от Sapientum: повторный приём после потери ответа не имеет контракта возврата уже созданной квитанции.

Сначала изучи текущую обработку повторного FormId.

Если повторная отправка того же запроса после потери ответа входит в ожидаемый сценарий проекта, реализуй минимальное поведение:

повтор того же запроса от той же команды не создаёт вторую работу;
клиент получает данные уже созданной записи или квитанции;
повтор не приводит к конфликту только из-за потери первого ответа;
повтор от другой команды не раскрывает данные чужой работы;
запрос с несовместимыми данными не перезаписывает существующую работу.
Если существующий контракт не позволяет однозначно определить повтор, не придумывай правила. Опиши ограничение и предложи минимальное изменение контракта отдельно.

В инструкциях для ИИ также должны быть явно описаны ожидаемые ответы для:

повторной отправки после сетевого сбоя;
неверной версии фотографии;
обращения другой команды к чужой работе.
Что запрещено делать
Не нужно:

переписывать оба микросервиса;
менять архитектуру взаимодействия;
объединять базы данных;
внедрять новые технологии хранения без необходимости;
создавать полноценную систему аккаунтов без необходимости;
менять алгоритмы назначения судей;
менять бизнес-логику проверки работ;
переделывать уже работающие механизмы фото и очереди;
проводить массовый рефакторинг;
менять дизайн интерфейса;
оптимизировать не связанные с замечаниями участки;
удалять тесты или документацию вместо их корректного разделения;
подменять отсутствующие инструкции для ИИ вымышленным содержанием;
заявлять о выполнении тестов и замеров, которые фактически не проводились.
Если проблему можно устранить небольшим изменением существующего метода, выбирай именно этот способ.

Проверка результата
После внесения изменений выполни доступные проверки:

Собери оба backend-проекта.
Запусти существующие тесты GameFormsService.Tests.
Запусти существующие тесты CheckingService.Tests.
Запусти новые API-тесты пагинации для игр, комплектов и решений.
Проверь экстремальные значения номера и размера страницы.
Проверь тайм-аут и отмену HTTP-запроса к GameFormsService.
Проверь отсутствие частично созданного решения при ошибках поставщика.
Проверь повторную отправку после восстановления поставщика.
Запусти тесты разграничения доступа между командами.
Проведи конкурентный тест удаления формы и подготовки комплекта на PostgreSQL.
Проверь синтаксис обоих JavaScript-приложений.
Проверь корректность подключения разделённых JS-файлов.
Проверь конфигурации Docker Compose.
Проверь размеры всех изменённых файлов и соблюдение лимитов.
Проверь полноту и доступность текстовых инструкций для ИИ.
Проведи замеры SQL, p95 и размера ответов на двух объёмах каталога.
Проверь доступность фотографий между репликами, если окружение позволяет.
Проверь основной сквозной сценарий от выдачи формы до получения результата.
Если тесты невозможно запустить из-за NuGet, недоступности PostgreSQL, отсутствия конфигурации или другой внешней причины — укажи это прямо. Не подменяй реальные проверки статическим анализом.

Итоговый отчёт
После завершения работы предоставь:

список исправленных замечаний;
список изменённых файлов;
краткое описание изменений;
результаты сборки;
результаты существующих и новых тестов;
результаты проверки пагинации на граничных значениях;
результаты проверки тайм-аутов и отмены;
результаты проверки разграничения доступа между командами;
результаты конкурентных проверок на PostgreSQL;
подтверждение соблюдения лимитов размеров файлов;
перечень доступных инструкций для ИИ;
результаты замеров SQL, p95 и размера ответов;
результаты проверки фотографий между репликами;
оставшиеся ограничения и проверки, которые не удалось выполнить.
Отдельно укажи SHA итогового коммита.

Не включай в отчёт изменения, которые фактически не выполнялись.

ГЛАВНОЕ ТРЕБОВАНИЕ

Не создавай новый проект и не переписывай существующий. Не трогай то, что уже работает. Устрани конкретные замечания повторной проверки минимальными изменениями, сохранив архитектуру и существующие контракты там, где их изменение не требуется.

Основной сценарий должен продолжить работать:

Публикация задачи → назначение задач → подготовка комплекта → печать → выдача формы → приём работы → подтверждение фото → назначение судьи → вынесение вердикта → получение результата. Результат в zip. Репозиторий - https://github.com/Mikhail-Gavrilichev/Microservices-architecture-Sem-7/pull/2 ветка development.

Дополнение: выбранные ответы, которыми руководствоваться при проверке
Это отдельная новая фиксация решений, не текст старого PDF:

Последовательная повторная отправка после потери ответа: та же аутентифицированная команда, тот же FormId, GameId, TaskId и ответ после Trim — HTTP 201 с прежними Id и Location. Новая запись не создаётся; поставщик повторно не вызывается. Несовместимые данные — 409, без изменения записи. Две одновременно выполняющиеся первичные отправки по-прежнему ограничены уникальным индексом; проигравшая гонка может получить 409 и повторить запрос после фиксации победителя.
Неверная или отсутствующая версия фото при предпросмотре/подтверждении существующего фото — 409, не подтверждать другую версию автоматически. Существующие предусловия статуса сохраняются.
В режиме Keys отсутствие/неверный секрет команды — 401; чужой или отсутствующий идентификатор работы, включая операции с фотографиями, — 404 с одинаковым сообщением; попытка подставить в приём работы чужой TeamId — 403. В списках доступны только собственные записи. Ключ организатора сохраняет полномочия организатора.
Страница после конца данных — 200, пустые Items и корректные Page/PageSize/TotalCount; неположительные значения нормализуются к 1, размер ограничивается 100, как в прежнем API.
Ошибка или истечение бюджета поставщика — 502; отмена клиентом распространяется к поставщику, не становится 502 и не требует отправки тела ответа отключившемуся клиенту.
Open

Ran commands
2
Wrote
repo/docs/DEPLOYMENT-REVIEW.md
56 lines
open
Настройки после повторной проверки PR № 2
MD
Настройки после повторной проверки PR № 2
Локальная демонстрация и реальный турнир
Сохранён локальный TeamAuthentication:Mode=Demo: участнический API открыт, выбор имени и роли в браузере не аутентифицирует команду. Backend пишет предупреждение. Compose по-прежнему публикует порты только на loopback хоста. Не выставляйте Demo в Интернет или в сеть участников.

Для реальных команд включите TeamAuthentication:Mode=Keys. Существовавший X-Organizer-Key проверяет только организатора, установить по нему команду нельзя. Поэтому добавлена минимальная проверка выданного организатором секрета команды без регистрации пользователей. Внешний identity provider не обязателен; серверная конфигурация сопоставляет секрет конкретному TeamId. Доверия к произвольному заголовку TeamId нет.

Для основного Compose создайте вне Git файл tournament.override.yml:

YAML

services:
  checking-backend:
    environment:
      TeamAuthentication__Mode: Keys
      TeamAuthentication__Keys__team-1: ${TEAM_1_SECRET:?Set TEAM_1_SECRET}
      TeamAuthentication__Keys__team-2: ${TEAM_2_SECRET:?Set TEAM_2_SECRET}
Имена team-1, team-2 должны точно совпадать с TeamId выданных форм. Сгенерируйте разные случайные секреты (например, openssl rand -hex 32), передайте их командам защищённым каналом и не храните в репозитории. Минимальная принимаемая длина — 32 символа; отсутствие ключей, пустые/короткие или повторяющиеся секреты в Keys останавливают запуск. Настройте также ORGANIZER_API_KEY — одинаковый для обоих сервисов, но отличный от секретов команд. Перезапускайте backend после изменения ключей.

Shell

docker compose -f docker-compose.yml -f tournament.override.yml config --quiet
docker compose -f docker-compose.yml -f tournament.override.yml up --build -d
У отдельного checking-service/docker-compose.yml сервис называется backend, а не checking-backend. Для него аналогичный override должен использовать это имя. Один только TEAM_AUTH_MODE=Keys без ключей намеренно не запускает API.

Участнический запрос: Authorization: Bearer <секрет-команды>. Браузер запрашивает этот секрет при первом 401 в экране участника; хранение — sessionStorage, выход удаляет секрет. Имя на экране — только подпись, не идентификатор доверия. Не передавайте ключ организатора участникам. Организаторский ключ по-прежнему открывает операции жюри, результаты и служебный доступ к работам.

Обязательные условия развёртывания: TLS на входе, закрытый прямой доступ к backend и БД, защищённая конфигурация/секреты, корректные команды и формы в каталоге. Не журналируйте Authorization. Пример не является системой аккаунтов, восстановления паролей или разграничением отдельных членов жюри; существующая модель организаторского ключа оставлена без изменения.

Ответы API
В Keys список работ и каталог форм фильтруются по аутентифицированной команде. Фильтруется и TotalCount.
Без/с неправильным секретом: 401. Чужая/несуществующая работа, в том числе фото, подтверждение и resubmit: 404 без раскрытия существования. Подмена TeamId в POST: 403.
Повтор POST после потери ответа с теми же TeamId, GameId, FormId, TaskId и ответом после Trim: 201, тот же Id, Location и данные сохранённой работы. Новый HTTP-вызов каталога не нужен. Иные данные: 409, существующая запись не изменяется.
Это повтор после фиксации. Существующий уникальный индекс не допускает две работы на FormId, но одновременно начатые первичные запросы могут закончиться 201/409. Повтор проигравшего после commit вернёт квитанцию. После осознанного изменения ответа через resubmit старый ответ считается несовместимым.
Устаревшая/пустая PhotoVersion: 409, новая версия не подтверждается автоматически. Прочие существующие проверки статуса и содержимого фото сохранены.
page <= 0 нормализуется к 1; pageSize ограничивается 1..100. Отсутствующие параметры сохраняют прежний массив без пагинации; размеры страниц по умолчанию не менялись (20 для игр/комплектов, 50 для решений).
Любая страница за концом: 200, пустые Items, прежние Page/PageSize/TotalCount. Смещение считается в long и проверяется до int/Skip.
Бюджет HTTP-интеграции
GameFormsTimeoutSeconds (Compose: GAMEFORMS_TIMEOUT_SECONDS) — по умолчанию 5 секунд, допустимо > 0 и <= 60. HttpClient ограничивает отдельное обращение; POST приёма дополнительно использует один связанный бюджет на весь Submit, включая оба чтения каталога. RequestAborted распространяется до HTTP-чтения и сохранения записи.

Ошибка соединения/JSON/пустой ответ/тайм-аут поставщика: 502. При отмене исходного запроса тело не отправляется, внутренний статус обработки — 499, а клиент обычно видит отмену собственного запроса, не HTTP-ответ. Все данные каталога проверяются до Add/SaveChanges. Запись решения по-прежнему одна атомарная операция; при потере ответа после commit используйте повтор POST.

Повторов, circuit breaker и дополнительных очередей не добавлено.

Фотографии и реплики
Адаптер оставлен файловым. Проверено двумя процессами над одной Checking DB и разными ContentRoot/photos: первая реплика отдаёт фото (200), вторая видит работу, но не файл (404). Общая БД сама по себе файлы не реплицирует.

Текущий local named volume подходит одному экземпляру/одному Docker-хосту. Для нескольких реплик нужен один и тот же доступный всем каталог photos с общей семантикой чтения/создания/удаления и одинаковыми правами. На разных хостах local named volumes не являются общими. Пока это не обеспечено, оставьте одну реплику; sticky sessions не решают потерю/перенос реплики. Новое хранилище не внедрялось. Одновременный старт нескольких реплик с применением миграций в Program не проверялся; миграции перед масштабированием следует выполнять одним экземпляром.

Open

Ran commands
1
get_process_output

Ran commands
1

Start Окончательная проверка сборки и обоих наборов тестов

Ran commands
2

Ran tools
3

Ran commands
1
Wrote
repo/docs/REVIEW-REPORT.md
114 lines
open
Повторная проверка PR № 2 — отчёт об исправлениях
MD
Повторная проверка PR № 2 — отчёт об исправлениях
Дата: 18 декабря 2026. Репозиторий: Mikhail-Gavrilichev/Microservices-architecture-Sem-7, ветка development.

Исходный HEAD проверен перед изменениями: 2d1ed65a319140fe343fb0e18b971b80f05a36e7; указанный BASE — 51f63a346f5fc9b29197e883a1eee2490f77943d. Другие коммиты веток не подмешивались. SHA итогового локального коммита записан в FINAL_COMMIT.txt в корне ZIP и в сообщении с результатом. В GitHub изменения не отправлялись.

Что уже было исправлено в исходном HEAD
Существовали IGameFormsClient, IPhotoStorage, ICheckDispatcher, регистрация адаптеров, очередь восстановления, снимок условия/эталона/стоимости, контроль версии фотографии и организаторский ключ. Существовала блокировка LockFormSet и конкурентный тест DeleteFormAndPrepareSet_AreSerializedBySetLock. Эти механизмы не реализовывались заново. Разделение баз, направление HTTP-зависимости и алгоритм назначения жюри сохранены. Миграции, зависимости проектов, схемы данных, оформление интерфейса и механизм хранения не менялись.

Исправленные замечания
Размеры исходников. CheckingWorkflow разделён на partial-файлы: общие/участнические операции и операции проверки/жюри. Это один класс с прежними зависимостями, транзакциями и блокировками, а не новый сервис. Приём изменён только для отмены и возврата квитанции. Тестовый класс FormSetConcurrencyTests разделён по сценариям; все 109 существующих вызовов Assert сохранены. GameForms JS при конкатенации в порядке подключения побайтно равен исходному. Checking JS разделён на общее состояние/HTTP/сессию, проверку, участнические/организаторские представления и обработчики событий. Дополнительно изменена только передача секрета команды. В HTML сохранены обычные скрипты с defer и их порядок; Dockerfile копируют все JS.
Пагинация. Во всех трёх списках сначала сохраняется существующая нормализация page/pageSize, затем произведение вычисляется в long. Перед приведением к int и Skip проверяются диапазон и выход за результаты. В таких случаях выполняется пустой запрос без Skip. Фильтры, сортировка, метаданные, дополнительные счётчики игр и старые ответы без пагинации сохранены.
HTTP-бюджет и отмена. Конфигурируемый GameFormsTimeoutSeconds=5; HttpClient ограничен, а POST имеет общий связанный бюджет на Submit. CancellationToken передаётся через workflow в оба HTTP-чтения и SaveChanges. Ошибки поставщика/тайм-аут дают 502; отмена исходного запроса не преобразуется в 502. Добавление решения остаётся после успешного получения и проверки всех данных, единым SaveChanges.
Принадлежность работ. Сохранён явный Demo для локального сценария. В Keys проверяется секрет, сопоставленный команде серверной конфигурацией, а не переданный TeamId. Фильтр закрывает чтение, изменение, получение/загрузку/подтверждение фото; фильтруются список, TotalCount и каталог форм. Существующий ключ организатора сохраняет служебные права. Введена проверка конфигурации Keys и предупреждение о Demo. В UI добавлен запрос секрета команды без переделки дизайна; выбор роли по-прежнему не является аутентификацией.
Повтор после потери ответа. После commit точный повтор от той же команды возвращает 201 с прежними Id/Location и данными записи, без нового обращения к каталогу и без второй записи. Сравниваются существующие поля TeamId/GameId/FormId/TaskId и Answer после Trim. Иные данные дают 409, не перезаписывая работу. Существующий контрактный тест обновлён под это поведение с сохранением проверки единственной записи и снимка; добавлена проверка несовместимого повтора.
Материалы. Текстовый слой всех 153 страниц PDF (287 237 символов, без пустых страниц и U+FFFD) сохранён без пересказа в семи Markdown-файлах. Программно проверено наличие полного текста каждой страницы. Полное текущее задание сохранено отдельно, ответы API явно описаны. Схема разделена на четыре перекрывающихся изображения без изменения пикселей. Удаление больших оригиналов выполнено только после проверки сохранения содержания; исходники остаются в указанном Git-коммите.
Полные настройки и ответы API: DEPLOYMENT-REVIEW.md.

Сборка и тесты
Окружение: Linux Debian 13, установленный для проверки .NET SDK 8.0.428, нативный PostgreSQL 17.12; сервер и отдельные БД действительно запускались. Это не InMemory/SQLite. В Compose остаётся PostgreSQL 16, контейнерный запуск не выполнялся.

Проверка	Результат
dotnet build checking-service/CheckingService --no-restore	Успех, 0 ошибок, 0 предупреждений
dotnet build gameforms-service/GameFormsService --no-restore	Успех, 0 ошибок, 0 предупреждений
GameFormsService.Tests	20 пройдено: 12 существующих + 8 новых параметризованных случаев
CheckingService.Tests	42 пройдено: 28 существующих + 8 случаев пагинации + 5 случаев поставщика + 1 комплексный тест прав
node --check всех семи файлов двух приложений	Успех
Chromium: загрузка HTML и всех разделённых JS	Оба приложения работают, порядок проверен, pageerror отсутствуют
docker-compose 2.40.3 config --quiet	Все три существующих Compose-файла валидны
git diff --check	Успех
Логи сборок и двух полных наборов тестов находятся в docs/verification/*tests.log, build-*.log. Первая попытка до запуска PostgreSQL завершилась ошибками соединения; после подготовки реального сервера проверки повторены успешно. NuGet восстановлен; статический анализ не выдан за запуск тестов.

Границы пагинации
Для каждого из трёх списков выполнены API-запросы: пустая БД; три записи и страница 1/2 с размером 2; страница 3; int.MaxValue с размерами 1 и 100; размер int.MaxValue; нулевые и отрицательные параметры. Проверены HTTP 200, количество/порядок элементов, Page/PageSize/TotalCount. Максимальная страница и переполнявшее int произведение возвращают пустые Items, а не случайную страницу или исключение. Неположительные значения нормализуются к 1; размер ограничен 100. Фильтрация комплектов по игре сохраняется. В Keys метаданные решений считаются только по своей команде.

Тайм-аут, отмена, отказ и восстановление
ProviderBudgetTests запускает настоящий HTTP-поставщик Kestrel и API поверх PostgreSQL. Бюджет установлен 0,4 секунды. Проверены зависание первого HTTP-чтения, зависание второго чтения, отмена исходного запроса во время каждого из этих чтений и HTTP 503 при получении задачи. Запрос при тайм-ауте/503 даёт 502, длительность ограничена тестом сверху 5 секундами с учётом накладных расходов; это допуск интеграционного теста, а не изменение бюджета 0,4 с. При отмене тест видит OperationCanceledException, поставщик видит RequestAborted. В каждом случае до восстановления отсутствуют и Submissions, и CheckRequests. После восстановления та же отправка и её повтор дают 201 и ровно одну работу. Существующие проверки недоступного каталога также сохранены.

Доступ команд и фотографии
TeamAuthorizationTests проверяет две аутентифицированные команды и анонимный клиент: чтение/изменение собственной работы, загрузку/чтение/подтверждение своего фото, запрет всех этих операций другой команде и анонимному клиенту, отклонение подмены TeamId, ограничение списка/TotalCount, сохранение прав организатора. Полные существующие тесты организаторских прав и PhotoVersion также пройдены.

Конкуренция PostgreSQL
Существующие DeleteFormAndPrepareSet_AreSerializedBySetLock и DeleteForm_IsAllowedInCreatedSet_AndRejectedAfterPreparation выполнены в составе GameFormsService.Tests. В первом два HTTP-запроса реально ожидают одну блокировку комплекта в PostgreSQL, после снятия блокировки проверяются статусы и согласованное содержимое. После успешной подготовки удаление запрещено. Также прошли существующие гонки создания/подготовки/печати/выдачи. LockFormSet и транзакционная логика не изменялись.

Сквозной сценарий
Помимо контрактного интеграционного теста выполнен отдельный API smoke через два реальных процесса и две раздельные PostgreSQL БД:

создание/публикация игры → создание/публикация задачи → комплект/назначение задачи в форму → prepare → print → issue → приём → повтор с тем же Id → JPEG/PNG-загрузка (PNG) → предпросмотр той же версии → validate-photo → автоматическое назначение жюри → accept → complete → чтение результата с 7 баллами.

Скрипт docs/verification/e2e.py, HTTP-статусы и результат — e2e-results.json. Неудачные отладочные попытки с некорректной тестовой картинкой устранены заменой именно тестовой картинки, не ослаблением проверки изображений. Полный сквозной сценарий через клики браузера/принтер не выполнялся: браузером отдельно проверены загрузка приложений и участнический экран.

SQL и измерения
Использована текущая исправленная версия, не прежний синтетический бенчмарк. Debug-сборка с ASPNETCORE_ENVIRONMENT=Production, EF SQL-логирование включено. PostgreSQL 17.12, локальный TCP, один последовательный HTTP-клиент, HTTP без TLS/сжатия, page=1/pageSize=20, три прогревочных и 30 измеряемых запросов на endpoint. В каталоге 50 задач и 50 комплектов на игру; решений столько же, сколько задач. Данные синтетические, кэш прогрет, общая sandbox-среда, отдельного нагрузочного стенда нет. Замеры не являются SLA и не доказывают масштабируемость под нагрузкой. Для решений использован Demo/организаторский доступ; SQL-план фильтрации команд в Keys отдельно не измерялся.

Игры / задачи / комплекты / решения	API	Среднее, мс	p95, мс	SQL на запрос	Тело ответа, байт
50 / 2 500 / 2 500 / 2 500	games	5,68	8,45	5	3 417
то же	formsets?gameId=1	2,67	5,07	2	2 170
то же	submissions	2,52	4,67	2	7 952
500 / 25 000 / 25 000 / 25 000	games	10,30	15,43	5	3 461
то же	formsets?gameId=1	1,93	2,36	2	2 230
то же	submissions	9,80	21,40	2	8 033
p95 — nearest rank (29-е из 30 отсортированных значений). Размер — только тело JSON. Число SQL получено из фактических EF-логов: 150 команд для 30 запросов games, 60 для комплектов и 60 для решений. Фоновое восстановление очереди исключалось по таблице CheckRequests. Ожидание дописывания асинхронного console-лога вынесено за замер HTTP.

Сырые длительности, объёмы, SQL и фактические EXPLAIN (ANALYZE, BUFFERS) сохранены в docs/verification/benchmark-results.json, sql-*.sql, plan-*.txt. Для EXPLAIN в захваченные параметризованные SQL подставлены реальные параметры измеренной первой страницы: LIMIT 20, OFFSET 0, GameId=1.

Выводы по планам:

Games делает четыре глобальных подсчёта и выборку страницы. Коррелированные подсчёты задач используют IX_Tasks_GameId и выполняются для 20 видимых игр, а не для всего каталога. При 25 000 задач глобальные counts задач читают весь Tasks: два прохода с Execution Time примерно 4,34 и 5,78 мс в сохранённом плане. Это измеренная растущая составляющая нагрузки; время SQL-плана снято отдельно от серии HTTP, поэтому не складывается напрямую с её средним временем.
Отфильтрованные FormSets используют IX_FormSets_GameId_TeamId, Bitmap Heap Scan и небольшой top-N sort для 50 комплектов выбранной игры. Число результатов фильтра одинаково на двух объёмах; рост всего каталога сам по себе здесь не потребовал изменения SQL.
Submissions: страница — обратный проход по PK_Submissions, LIMIT 20; глобальный count при 25 000 строк — Index Only Scan по PK (25 000 записей, Heap Fetches 0), около 3,82 мс в сохранённом плане, против примерно 0,07 мс у страницы. Подсчёт является измеренной растущей стоимостью.
SQL не переписывался ради предполагаемой оптимизации: на данных объёмах не выявлено практической необходимости менять контракты счётчиков или вводить новые индексы/кэш. Глубокие непустые страницы и конкурентная нагрузка отдельно не бенчмаркировались.

Реплики и хранение
Два процесса с одной Checking DB и разными ContentRoot/photos: первая реплика отдала загруженное в сквозном сценарии фото (200, 82 байта), вторая — 404. Затем общий каталог смоделирован symlink на том же хосте: вторая отдала то же фото (200, 82 байта). Результат: replica-results.json.

Это подтверждает необходимость общего каталога, но не является тестом Docker Swarm/Kubernetes/NFS. Local named volume на разных Docker-хостах не общий. До настройки общей файловой системы оставить одну реплику. Объектное хранилище не добавлялось.

Инструкции и размеры
Доступны docs/prompts/original-001-025.md, 026-050, 051-075, 076-100, 101-125, 126-150, 151-153 с префиксом original и расширением md, описание источника в README и полное текущее задание в review-instructions.md. В последнем явно зафиксированы ответы на сетевой повтор, неверную версию фото и доступ чужой команды. Это не выдуманные недостающие промпты.

Проверено дословное сохранение текстового слоя каждой страницы исходного PDF и точное совпадение пикселей всех четырёх фрагментов схемы. Хеши оригиналов, границы фрагментов и результаты — material-preservation.json. Текст за внешними ссылками, вложенные исходные документы и текст внутри растровых иллюстраций отдельно не восстанавливались/OCR не выполнялся. Полноту переписки вне самого PDF подтвердить нельзя; она не подменялась реконструкцией.

Все исходники проверены на 20 000 байт; документация и изображения — на 1 000 000 байт. Проверены не только четыре исходно отмеченных файла, но и все поставляемые файлы проекта. Полный список и размеры — file-sizes.json. Созданные схемы: 177 499, 487 273, 391 410 и 454 010 байт. Максимальный JS — checking.js, 18 317 байт. Бинарные артефакты сборки, obj, тестовые БД, runtime-фото и .git в ZIP не включены.

Оставшиеся ограничения
Keys/TLS/секреты команд требуется настроить перед реальными участниками; Demo намеренно не защищён и сохранён только для прежнего локального сценария.
Одна одновременная первичная отправка может получить 409 от уникального индекса; после фиксации точный повтор возвращает квитанцию. Новая универсальная идемпотентная инфраструктура не добавлялась.
Не реализованы индивидуальная идентификация жюри, управление аккаунтами/секретами и внешняя аутентификация: это не входило в минимальные исправления.
Не запускались Docker Engine/сборка образов/полный Compose-стенд: выполнена настоящая валидация всех Compose через standalone Compose CLI. Backend, PostgreSQL, второй процесс и браузер запускались нативно.
Производственная нагрузка, PostgreSQL 16 в контейнере, многохостовые файловые системы, одновременные миграции реплик и физическая печать не проверялись.
Инструкции вне доступного PDF/текущего задания, а также содержимое внешних приложений и ссылок не объявлены восстановленными.
Изменённые файлы
Точный перечень добавленных, изменённых и удалённых путей: changed-files.txt. Переносы показаны как добавление нового файла и сокращение исходного; тесты и функциональность не удалялись.

Open

Ran commands
3
get_process_output

Ran commands
6
Финальный прогон завершён: backend-тесты — 20/20 и 42/42, существующие frontend-тесты — 7/7.

Ограничение фотографий подтверждено: при общей БД и раздельных каталогах вторая реплика получает 404; при общем каталоге — 200. Хранилище не менял. Инструкции по включению защиты команд и условия масштабирования добавлены в документацию. Собираю ZIP с исходниками, отчётом и результатами проверок.


Ran commands
2
Готово: 
скачать ZIP с исправленным проектом
.

Исправлены переполнение пагинации, бюджет ожидания и отмена HTTP-запросов, проверка принадлежности работ и фотографий команде. Добавлен возврат существующей квитанции при повторной отправке после потери ответа. Большие файлы разделены, текст PDF сохранён в Markdown, схема — в четырёх изображениях без изменения пикселей.

Фактически выполнены:

сборка обоих backend-проектов — без ошибок и предупреждений;
PostgreSQL-тесты: 20/20 и 42/42;
существующие frontend-тесты: 7/7;
проверка загрузки разделённых JS в Chromium;
сквозной API-сценарий до получения результата;
SQL-замеры на двух объёмах данных;
проверка всех трёх Compose-конфигураций и лимитов файлов.
Перед реальным турниром: включить режим Keys, настроить секреты команд и TLS. Для нескольких реплик необходим общий каталог фотографий. Docker-контейнеры не запускались — сервисы и PostgreSQL проверялись нативно.

Полный отчёт, список изменённых файлов, логи и замеры находятся внутри ZIP: docs/REVIEW-REPORT.md.

SHA итогового локального коммита:
fd8df0dca1a46841376f3188766ebce86ba59206

В GitHub изменения не отправлялись.