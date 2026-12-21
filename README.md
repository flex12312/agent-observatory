# Agent Observatory

Проект для просмотра работы агентов: какие вызовы выполнялись, сколько времени заняли и где возникли ошибки.

## Что есть сейчас

- Основа ASP.NET Core API на .NET 10.
- Подключение PostgreSQL через EF Core и запуск БД в Docker Compose.
- Проверки состояния приложения, OpenAPI и ответы об ошибках в формате ProblemDetails.
- Тесты API и доступности БД, сборка и тесты в GitHub Actions.
- Предложение формата событий: DTO и JSON-пример для обсуждения командой.
- Локальный API проектов и запусков через EF Core; создание, просмотр и завершение запуска.
- Локальные endpoints для проверки, сохранения и чтения событий существующих запусков; SQL-миграции применяются вручную.
- .NET SDK: ограниченная очередь, пакетная отправка, ограниченные повторы и завершение с таймаутом.
- Начальный интерфейс просмотра истории запуска на React и TypeScript.

Авторизация, защищённый приём событий, граф и обновления в реальном времени ещё не сделаны. API проектов, запусков и телеметрии доступен только в Development.

## Запуск

Нужны .NET SDK 10 и работающий Docker. При первом запуске настройте пароль и строку подключения по [инструкции](docs/LOCAL_DEVELOPMENT.md).

После настройки и применения [миграций](docs/LOCAL_DEVELOPMENT.md#3-применить-миграции), из корня репозитория:

```powershell
docker compose up -d --wait
dotnet run --project src/backend/AgentObservatory.Api --launch-profile http
```

Проверки: `http://localhost:5080/health/live` и `/health/ready`. Описание API в Development: `/openapi/v1.json`.

Для просмотра истории отправьте пример событий по [инструкции для интерфейса](src/frontend/README.md) или запустите [пример .NET SDK](samples/dotnet/README.md).

SDK: [настройки и ограничения доставки](src/sdk/README.md).

Все тесты backend: `dotnet test AgentObservatory.sln`. Для тестов PostgreSQL нужен Docker. Сборка интерфейса: `npm ci` и `npm run build` из `src/frontend`.

## Задачи и документация

- [План проекта](https://github.com/flex12312/agent-observatory/issues/4)
- [Формат событий](docs/EVENT_CONTRACT.md)
- [Архитектура](docs/ARCHITECTURE.md)
- [Работа с ветками и PR](CONTRIBUTING.md)