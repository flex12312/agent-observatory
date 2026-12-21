# Пример .NET SDK

После запуска локального API и применения миграций по [инструкции](../../docs/LOCAL_DEVELOPMENT.md) выполните из корня репозитория:

```powershell
dotnet run --project samples/dotnet/AgentObservatory.Sample
dotnet run --project samples/dotnet/AgentObservatory.Sample -- --simulate-outage
```

Первая команда создаёт новый проект и запуск, выполняет простую операцию с неудачной попыткой и повтором, отправляет 10 событий и завершает запуск. Вторая имитирует HTTP 503 на первой отправке пакета; выполнение приложения продолжается, SDK повторяет запрос. При доступном Collector ожидается `Queued = 10, Delivered = 10, Dropped = 0, Rejected = 0`.

Идентификаторы проекта и запуска напечатаны в консоли. Их можно использовать для просмотра истории в интерфейсе или запроса:

```powershell
Invoke-RestMethod http://localhost:5080/api/telemetry/projects/<projectId>/runs/<runId>/events
```

Для реального отказа можно остановить API после создания проекта и запуска: вычисление продолжится, но доставка и отдельный запрос завершения Run могут не состояться. Создание проекта и запуска — подготовительный шаг, для которого нужен работающий API.

SDK не требует Docker для собственных unit-тестов:

```powershell
dotnet test tests/AgentObservatory.Sdk.Tests
```

Документация настроек и ограничений: [SDK](../../src/sdk/README.md).
