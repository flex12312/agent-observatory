# Локальный запуск backend

Для быстрого запуска отдельной демонстрационной БД, API и интерфейса на Windows используйте [скрипт из README](../README.md#быстрый-запуск-демонстрации). Ниже — ручная настройка окружения для разработки.

## Что подготовлено

Основа задачи #5: solution, подключение EF Core к PostgreSQL, health checks, OpenAPI и стандартные ответы ProblemDetails. Добавлены автоматические проверки API и сценария отказа PostgreSQL, а также workflow сборки и тестов. Добавлены проекты и запуски через EF Core и локальный приём событий существующих запусков. Добавлены регистрация и вход; права на проекты и ключи приёма пока не подключены.

## Требования

- .NET SDK 10.0, стабильная версия. global.json допускает установленный feature band внутри .NET 10.
- Docker с Linux-контейнерами и Docker Compose. Docker Desktop должен быть запущен.
- Свободные порты 5080 для API и 55432 для PostgreSQL.

Команды ниже выполняются из корня репозитория в PowerShell.

## 1. Поднять PostgreSQL

```powershell
Copy-Item .env.example .env
docker compose up -d --wait
```

Копировать .env нужно только при первом запуске. Пароль в примере предназначен только для локальной разработки. .env исключён из Git. База доступна только на loopback-интерфейсе; данные хранятся в Docker volume.

## 2. Задать строку подключения

Для пароля из .env.example:

```powershell
dotnet user-secrets set "ConnectionStrings:Database" "Host=localhost;Port=55432;Database=agent_observatory;Username=agent_observatory;Password=local-development-only;Timeout=3;Command Timeout=5" --project src/backend/AgentObservatory.Api
```

Если пароль в .env изменён, используйте тот же пароль в строке подключения. User Secrets хранятся вне репозитория и загружаются только в Development; это локальное хранилище, не production secret manager.

Для другого окружения задайте ConnectionStrings__Database через окружение процесса. Без строки подключения API завершится с понятной ошибкой конфигурации; с недоступной БД API запустится, но не будет готово принимать рабочие запросы.

## 3. Применить миграции

Остановите API перед обновлением схемы. Для существующей базы сделайте резервную копию. Применяйте только ещё не выполненные миграции в порядке номеров, каждую один раз. Для новой базы нужны все пять; если раньше применили 001, начинайте с 002.

```powershell
$dir = 'src/backend/AgentObservatory.Infrastructure/Persistence/Migrations'
$files = @('001_telemetry_events.sql', '002_projects_runs.sql', '003_telemetry_run_fk.sql', '004_telemetry_filter_indexes.sql', '005_identity_users.sql')
foreach ($file in $files) {
  Get-Content -Raw -Encoding utf8 "$dir/$file" |
    docker compose exec -T postgres psql -v ON_ERROR_STOP=1 -U agent_observatory -d agent_observatory
  if ($LASTEXITCODE -ne 0) { throw "Ошибка миграции $file" }
}
```

Для существующей базы измените массив $files так, чтобы в нём остались только новые миграции. 002 восстанавливает проекты и запуски из сохранённых событий, 003 добавляет внешний ключ и учитывает события, поступившие после 002. 004 добавляет индексы фильтров истории, 005 — таблицы пользователей Identity. Сами события не удаляются. Для восстановленных запусков время берётся из истории событий; если завершение отсутствует, статус остаётся running.

Автоматического учёта и применения миграций пока нет. Не запускайте старый rollback 001 на базе с новой схемой: он удаляет историю.

## 4. Собрать и запустить

```powershell
dotnet restore AgentObservatory.sln
dotnet build AgentObservatory.sln --no-restore
dotnet run --project src/backend/AgentObservatory.Api --launch-profile http
```

## 5. Проверить в другом терминале

```powershell
curl.exe -i http://localhost:5080/health/live
curl.exe -i http://localhost:5080/health/ready
curl.exe -i http://localhost:5080/openapi/v1.json
```

| Адрес | Что проверяет | Ожидаемый ответ |
|---|---|---|
| /health/live | Процесс API отвечает; БД не проверяется | 200 Healthy |
| /health/ready | Есть подключение к PostgreSQL | 200 Healthy или 503 Unhealthy |
| /openapi/v1.json | OpenAPI-документ в Development | 200; документация локальных endpoints |

Health checks намеренно возвращают краткий статус без строки подключения и деталей исключений. Readiness проверяет соединение, а не наличие таблицы событий. Миграции автоматически не применяются, EnsureCreated не вызывается.

Проверка отказа и восстановления:

```powershell
docker compose stop postgres
curl.exe -i http://localhost:5080/health/live
curl.exe -i http://localhost:5080/health/ready
docker compose start postgres
# После готовности PostgreSQL readiness снова вернёт 200.
curl.exe -i http://localhost:5080/health/ready
```

Остановить API: Ctrl+C. Остановить контейнеры с сохранением данных: docker compose down. Не добавляйте -v, если хотите сохранить базу.

## Автоматические проверки

```powershell
# Все проверки; необходим работающий Docker с Linux-контейнерами.
dotnet test AgentObservatory.sln

# Проверка API без Docker, с заведомо недоступной БД.
dotnet test AgentObservatory.sln --filter "Category!=Database"
```

Тест с категорией Database создаёт собственный временный PostgreSQL-контейнер на свободном порту. Он проверяет readiness при работающей БД, её приостановке и возобновлении; liveness остаётся доступным во время отказа. Pause/unpause сохраняет адрес подключения: после stop/start Docker может переназначить случайный порт, что не является отказом БД по прежнему адресу. Контейнер удаляется после проверки, локальная БД из Compose не используется.

GitHub Actions выполняет сборку и полный набор проверок при изменениях backend и SDK в PR и в main. Unit-тесты SDK не требуют Docker; интеграционный тест SDK с Collector и PostgreSQL относится к категории Database. Если Docker недоступен, полный набор тестов завершается ошибкой; проверки БД автоматически не пропускаются.

## Где писать следующий код

- Domain — предметные сущности и правила, без HTTP и EF Core.
- Application — сценарии работы приложения; зависит от Domain.
- Infrastructure — ObservatoryDbContext, EF Core и регистрация доступа к БД; зависит от Application.
- Api — контроллеры, HTTP и сборка зависимостей; подключает Application и Infrastructure.

В Domain находятся модели Project и Run; EF Core отвечает за их отображение в БД. API проектов и запусков использует EF Core, Collector пока выполняет транзакционную запись SQL через Npgsql. Права доступа будут добавлены отдельно. Общие миграции команда согласует до merge.

## API проектов и запусков

| Метод | Адрес | Тело |
|---|---|---|
| POST | /api/projects | name, необязательный id |
| GET | /api/projects | — |
| GET | /api/projects/{projectId} | — |
| POST | /api/projects/{projectId}/runs | необязательный id (или {}) |
| GET | /api/projects/{projectId}/runs | — |
| GET | /api/projects/{projectId}/runs/{runId} | — |
| POST | /api/projects/{projectId}/runs/{runId}/complete | status: succeeded, failed или cancelled |

Списки поддерживают skip и limit (от 1 до 100) и возвращают hasMore. По умолчанию id создаётся сервером. Уникальность запуска определяется парой projectId и runId.

При создании запуск получает running; завершение устанавливает итоговый статус и время сервера. Повтор с тем же итоговым статусом возвращает сохранённое состояние, другой статус после завершения — 409. События runStarted/runFinished описывают работу наблюдаемого приложения и сами не изменяют состояние записи Run. Поздние события сохраняются, но не открывают завершённый запуск заново.

## Демо .NET SDK

После запуска API выполните `dotnet run --project samples/dotnet/AgentObservatory.Sample`. Параметр `-- --simulate-outage` имитирует временный ответ 503 при первой отправке; `-- --watch` даёт время открыть текущий запуск в интерфейсе. Подробности: [пример SDK](../samples/dotnet/README.md).

## Демо записи и повторной отправки

После запуска API и применения миграций выполните из корня репозитория в PowerShell:

```powershell
.\samples\telemetry\send-demo.ps1
```

Скрипт создаёт проект и запуск, дважды отправляет пример, читает историю и завершает запуск. В обеих строках ожидается accepted = 14 и stored = 14. Для кнопки «ID примера» в интерфейсе используйте параметр -FixedIds.

Приём возвращает 404 для неизвестного запуска в проекте. Если отправить тот же ID события с изменённым содержимым, API вернёт 409 и откатит пакет. Чтение возвращает до 100 событий по времени источника и UUID; следующие страницы доступны по nextCursor. Параметры фильтров, поиск и статистика описаны в [истории и статистике](EVENT_QUERIES.md).

API пока доступен только в Development: регистрация и вход есть, но разграничения прав на ресурсы нет. Не отправляйте реальные персональные данные и не открывайте сервер в сеть.

## Вход пользователей

Регистрация и вход доступны по [описанию API](AUTHENTICATION.md). На этом этапе права на проекты и ключи приёма ещё не подключены; API остаётся локальным.
