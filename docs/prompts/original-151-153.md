

<!-- PDF page 151 -->

Edited files2 
SubmissionContractTests.csPLAIN 
TestApp.csPLAIN 
Ran commands11 
Готово 
Архив проекта: Microservices-architecture-Sem-7-review-fixes.zip 
Проверенная версия: a4f1b4ebec8434838f075d9ad13282e787b88f6c 
Исходный коммит для сравнения замеров: b901457f13da2d7bf255bb6dd1d72cb944ea2d99. 
Изменения зафиксированы локальным коммитом; в удалённую ветку не отправлялись. 
Исправления 
1. Вердикт обязателен. CompleteRequest.IsCorrect теперь nullable с [Required]: пропуск поля 
не превращается в false, а запрос отклоняется. Бизнес-логика зачёта/незачёта сохранена. 
Добавлен интеграционный тест на отсутствие поля и штатную обработку false. 
2. Удаление ошибочного назначения в Created. Добавлены DELETE /api/forms/{id} и кнопка 
удаления формы в интерфейсе. Операция использует существующий LockFormSet, 
транзакцию и проверку статуса; после перехода комплекта в Prepared удаление 
отклоняется. Добавлены PostgreSQL-тесты на удаление, последующую подготовку и гонку 
удаления с подготовкой. 
3. Пагинация комплектов и ограничение загрузки форм. Добавлены параметры 
page/pageSize для списка комплектов и фильтр форм по formSetIds. Интерфейс 
запрашивает комплекты выбранной игры страницами по 20; формы — только для 
комплектов текущей страницы. Повторная загрузка уже просмотренных форм избегается, 
устаревшие ответы игнорируются. Добавлены тесты API на пагинацию и фильтрацию форм. 
4. Защита эталонов и восстановления баллов. При заданном ORGANIZER_API_KEY сервер 
проверяет X-Organizer-Key на маршрутах задач и при восстановлении исторических баллов. 
Checking передаёт ключ во внутреннем запросе к GameForms; интерфейс «Листка» 
запрашивает ключ при первом 401. В локальном demo-режиме пустой ключ сохраняет 
прежний сценарий и выбор роли в интерфейсе остаётся демонстрационным. Порты 
Compose привязаны к 127.0.0.1; внутренние адреса сервисов и настройки Nginx не 
менялись. 
Полноценной системы пользователей и ролей нет: общий ключ — минимальная защита указанных 
операций. Для реального турнира нужно задать секрет; остальные маршруты и роли проверки не 
получают полной серверной авторизации, поэтому также потребуется доверенная точка входа и 
TLS. 
Изменённые файлы 
• 
.env.example, README.md, docker-compose.yml 
• 
checking-service/CheckingService.Tests/CompleteRequestTests.cs — новый тест 
• 
checking-service/CheckingService.Tests/LegacyResultsTests.cs 
• 
checking-service/CheckingService.Tests/SubmissionContractTests.cs 
• 
checking-service/CheckingService.Tests/TestApp.cs 


<!-- PDF page 152 -->

• 
checking-service/CheckingService/Controllers/ResultsController.cs 
• 
checking-service/CheckingService/Models/Requests.cs 
• 
checking-service/CheckingService/Program.cs 
• 
checking-service/CheckingService/Services/CheckingWorkflow.cs 
• 
checking-service/README.md, checking-service/docker-compose.yml 
• 
gameforms-service/GameFormsService.Tests/FormSetConcurrencyTests.cs 
• 
gameforms-service/GameFormsService/Controllers/FormSetsController.cs 
• 
gameforms-service/GameFormsService/Controllers/FormsController.cs 
• 
gameforms-service/GameFormsService/Controllers/TasksController.cs 
• 
gameforms-service/GameFormsService/Services/WorkflowService.cs 
• 
gameforms-service/README.md, gameforms-service/docker-compose.yml 
• 
gameforms-service/frontend/app.js, gameforms-service/frontend/index.html 
Проверки 
• 
Оба backend-проекта и оба тестовых проекта собрались успешно: 0 предупреждений, 0 
ошибок. 
• 
node --check для обоих app.js — успешно. 
• 
Существующие Node-тесты Checking frontend: 3/3 пройдены. 
• 
dotnet test запускался для обоих наборов PostgreSQL-интеграционных тестов, но PostgreSQL 
на 127.0.0.1:5432 недоступен. Поэтому GameForms: 0/11 пройдены, Checking: 0/25 
пройдены — тесты остановились на подключении к БД до проверок сценариев. Новые API-
тесты собраны, но их выполнение также требует PostgreSQL. 
• 
YAML всех трёх Compose-файлов разобран; проверено, что опубликованные порты 
используют 127.0.0.1. Команды docker compose config и запуск контейнеров выполнить не 
удалось: Docker CLI в среде отсутствует. 
• 
Пагинация, возврат к закэшированной странице, переключение игры и защита от 
устаревшего ответа проверены в headless Chromium на mock API. 
Замеры загрузки «Листка» 
Сравнение выполнено на одинаковом детерминированном тестовом наборе: 500 комплектов, 5 
форм в каждом, 2 игры, 10 задач; 498 комплектов относятся к выбранной игре. Это синтетический 
набор по форме API-ответов, а не данные реальной БД. Размеры — сумма JSON-тел ответов mock 
API; время — медиана трёх запусков Chromium до отображения страницы комплектов и двух 
кадров отрисовки. 
Показатель 
Исходный вариант 
После изменений 
HTTP-запросов при первой загрузке 
4 
4 
Ответ JSON 
362 396 байт 
16 594 байта 


<!-- PDF page 153 -->

Показатель 
Исходный вариант 
После изменений 
Загружено комплектов 
500 
20 
Загружено форм 
2 500 
100 
Медианное время отрисовки 
457,61 мс 
216,40 мс 
Объём JSON уменьшился на 345 802 байта (95,42%). Для такого же набора запрос новой страницы 
требует комплектов и форм только для неё; возврат к ранее просмотренной странице не 
повторяет запрос форм. 
Ограничение замеров: они сравнивают исходный код указанного коммита с изменённым кодом 
на mock API; это не замер производительности реального backend или реальной базы. Полный 
прогон PostgreSQL-тестов и запуск Docker Compose нужно повторить в среде с PostgreSQL и Docker. 
 
