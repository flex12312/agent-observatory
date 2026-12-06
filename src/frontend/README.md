# История запуска

Для локального просмотра нужны Node.js 24, запущенный backend в Development и PostgreSQL с таблицей событий. Подготовьте базу и запустите API по [инструкции](../../docs/LOCAL_DEVELOPMENT.md). Из корня репозитория отправьте пример с исходными ID:

```powershell
Invoke-RestMethod -Method Post -Uri http://localhost:5080/api/telemetry/events `
  -ContentType 'application/json' -InFile samples/telemetry/run.json
```

Для кнопки «ID примера» важно не менять идентификаторы в JSON.

Из папки `src/frontend`:

```powershell
npm ci
npm run dev
```

Откройте `http://127.0.0.1:5173`. Нажмите «ID примера», затем «Открыть запуск». В истории будет ошибка `timeout` у инструмента `lookup` и успешный результат повторной попытки. По клику на строку открываются детали.

Vite перенаправляет запросы `/api` на локальный backend на порту 5080. Экран показывает до 100 событий по ограничению API. Для проверки типизации и сборки выполните `npm run build`.
