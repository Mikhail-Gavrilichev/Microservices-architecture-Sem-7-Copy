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