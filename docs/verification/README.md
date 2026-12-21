# Воспроизведение проверок

Основной отчёт по варианту 2: `../VARIANT-2-REPORT.md`; отчёт по предыдущей ревизии: `../REVIEW-REPORT.md`. JSON/SQL/планы и логи рядом — фактические результаты, не пример ожидаемых результатов.

Для двух тестовых проектов нужен доступный PostgreSQL с правом CREATE DATABASE/DROP DATABASE. По умолчанию `Host=127.0.0.1;Port=5432;Username=postgres;Password=postgres`, либо задайте `TEST_POSTGRES`. Не направляйте тесты на общую рабочую БД: они создают и удаляют отдельные БД.

```sh
dotnet build checking-service/CheckingService
dotnet build gameforms-service/GameFormsService
dotnet test gameforms-service/GameFormsService.Tests
dotnet test checking-service/CheckingService.Tests
node --test checking-service/frontend/tests/*.test.js gameforms-service/frontend/tests/*.test.js
```

`benchmark.py` — отдельный измерительный скрипт, не часть приложения. Требует Python 3/psql и уже мигрированные **изолированные** БД `bench_gameforms`/`bench_checking` на локальном PostgreSQL под postgres. Удаляет данные только в этих двух фиксированных benchmark-БД. Запустите реальные API на портах 8080/8090 с OrganizerApiKey=bench-secret, у Checking задайте GameFormsUrl=http://127.0.0.1:8080. Бюджет оставьте 5, режим Demo. Стандартные EF-логи API должны записываться соответственно в `/home/user/bench-gf.log` и `/home/user/bench-check.log`. Имена БД/порты/пути в скрипте намеренно фиксированы, чтобы не принять рабочую конфигурацию по ошибке. В другой среде сначала адаптируйте только эти параметры под отдельный стенд.

```sh
python docs/verification/benchmark.py
# Выполняется после замеров, поскольку добавляет тестовые записи:
python docs/verification/e2e.py
```

`browser-smoke.js` использует Playwright/Chromium, заранее доступные в окружении проверки (`/opt/playwright`). Зависимости микросервисов не менялись. Для другого окружения адаптируйте require/executablePath под установленный Playwright. Скрипт обслуживает файлы через route.fulfill и проксирует API к настоящим процессам, проверяет порядок скриптов и ошибки Chromium. Это не проверка работы nginx-контейнера.

Проверка реплик проведена двумя нативными процессами: один DB connection string, разные рабочие ContentRoot, второй на 8092. Сначала каталоги photos раздельны, затем второй каталог указывает symlink на первый. Это модель общей директории на одном хосте, а не доказательство работоспособности распределённого тома.

Все три Compose-файла проверены standalone Docker Compose CLI 2.40.3 командой `config --quiet`. Docker Engine не запускался.
