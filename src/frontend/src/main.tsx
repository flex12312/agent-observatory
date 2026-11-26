import { useState, type FormEvent } from "react";
import { createRoot } from "react-dom/client";
import "./styles.css";

type RunEvent = {
  eventId: string;
  operationId: string;
  parentId?: string | null;
  agentId?: string | null;
  timestamp: string;
  type: string;
  status: string;
  name?: string | null;
  durationMs?: number | null;
  usage?: {
    model: string;
    inputTokens?: number | null;
    outputTokens?: number | null;
  } | null;
  metadata?: Record<string, unknown> | null;
};

type RunHistory = { events: RunEvent[]; hasMore: boolean };
const eventLabels: Record<string, string> = {
  runStarted: "Запуск начат",
  runFinished: "Запуск завершён",
  agentStarted: "Агент запущен",
  agentFinished: "Агент завершил работу",
  modelCallStarted: "Вызов модели",
  modelCallFinished: "Ответ модели",
  toolCallStarted: "Вызов инструмента",
  toolCallFinished: "Результат инструмента",
  error: "Ошибка",
  retry: "Повторная попытка",
};
const statusLabels: Record<string, string> = {
  running: "В процессе",
  succeeded: "Успешно",
  failed: "Ошибка",
  cancelled: "Отменено",
};
const guid =
  "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
const emptyGuid = "00000000-0000-0000-0000-000000000000";
const number = new Intl.NumberFormat("ru");
const utcTime = (timestamp: string) =>
  timestamp.split("T")[1]?.replace(/(?:Z|\+00:00)$/, "") ?? timestamp;

function App() {
  const [projectId, setProjectId] = useState("");
  const [runId, setRunId] = useState("");
  const [history, setHistory] = useState<RunHistory | null>(null);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const events = history?.events ?? [];
  const selected = events.find((event) => event.eventId === selectedId);
  const names = new Map(
    events
      .filter((event) => event.name)
      .map((event) => [event.operationId, event.name]),
  );
  const retryOperations = new Set(
    events
      .filter((event) => event.type === "retry")
      .map((event) => event.metadata?.nextOperationId)
      .filter((id): id is string => typeof id === "string"),
  );

  async function openRun(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (loading) return;
    setHistory(null);
    setSelectedId(null);
    setError("");
    if ([projectId, runId].some((id) => id.trim() === emptyGuid)) {
      setError("Идентификаторы проекта и запуска не могут быть нулевыми.");
      return;
    }
    setLoading(true);
    try {
      const project = encodeURIComponent(projectId.trim());
      const run = encodeURIComponent(runId.trim());
      const response = await fetch(
        `/api/telemetry/projects/${project}/runs/${run}/events`,
      );
      if (!response.ok) {
        throw new Error(
          `API вернул статус ${response.status}. Проверьте запуск API и базы данных.`,
        );
      }
      const data: RunHistory = await response.json();
      setHistory(data);
      setSelectedId(
        data.events.find((item) => item.type === "error")?.eventId ??
          data.events[0]?.eventId ??
          null,
      );
    } catch (failure) {
      setError(
        failure instanceof TypeError
          ? "Не удалось подключиться к API."
          : failure instanceof Error
            ? failure.message
            : "Не удалось загрузить историю.",
      );
    } finally {
      setLoading(false);
    }
  }

  function fillExample() {
    setProjectId("00000000-0000-0000-0000-000000000010");
    setRunId("00000000-0000-0000-0000-000000000100");
  }

  return (
    <main>
      <header>
        <span className="mark" aria-hidden="true">
          AO
        </span>
        <span>Agent Observatory</span>
      </header>
      <section className="intro">
        <h1>История запуска</h1>
        <p>
          Просмотрите действия агента, ошибки и результаты повторных попыток.
        </p>
      </section>
      <form onSubmit={openRun}>
        <label>
          Проект{" "}
          <input
            required
            pattern={guid}
            value={projectId}
            onChange={(e) => setProjectId(e.target.value)}
            placeholder="UUID проекта"
            disabled={loading}
          />
        </label>
        <label>
          Запуск{" "}
          <input
            required
            pattern={guid}
            value={runId}
            onChange={(e) => setRunId(e.target.value)}
            placeholder="UUID запуска"
            disabled={loading}
          />
        </label>
        <div className="actions">
          <button className="primary" disabled={loading}>
            Открыть запуск
          </button>
          <button
            type="button"
            className="secondary"
            onClick={fillExample}
            disabled={loading}
          >
            ID примера
          </button>
        </div>
      </form>
      {loading && <p role="status">Загружаем события…</p>}
      {error && (
        <p role="alert" className="notice error">
          {error}
        </p>
      )}
      {history && events.length === 0 && (
        <p role="status" className="notice">
          События не найдены. Проверьте идентификаторы и отправьте пакет событий
          в API.
        </p>
      )}
      {history?.hasMore && (
        <p role="status" className="notice">
          Показаны первые 100 событий. В запуске есть и другие события.
        </p>
      )}
      {events.length > 0 && (
        <div className="workspace">
          <section aria-labelledby="events-title" className="panel">
            <div className="panel-heading">
              <h2 id="events-title">События</h2>
              <span>{events.length} · UTC</span>
            </div>
            <ol className="timeline">
              {events.map((item) => {
                const name = item.name ?? names.get(item.operationId);
                const label = statusLabels[item.status] ?? item.status;
                const retry = retryOperations.has(item.operationId);
                return (
                  <li key={item.eventId}>
                    <button
                      type="button"
                      className="event"
                      aria-pressed={selectedId === item.eventId}
                      onClick={() => setSelectedId(item.eventId)}
                    >
                      <time dateTime={item.timestamp} title={item.timestamp}>
                        {utcTime(item.timestamp)}
                      </time>
                      <span className="event-title">
                        <strong>
                          {eventLabels[item.type] ?? item.type}
                          {name ? ` · ${name}` : ""}
                        </strong>
                        {retry && <small>Повторная попытка</small>}
                      </span>
                      <span className="event-state">
                        <span className="status" data-status={item.status}>
                          {label}
                        </span>
                        {item.durationMs != null && (
                          <small>{number.format(item.durationMs)} мс</small>
                        )}
                      </span>
                    </button>
                  </li>
                );
              })}
            </ol>
          </section>
          {selected && (
            <section aria-labelledby="details-title" className="panel details">
              <div className="panel-heading">
                <h2 id="details-title">Детали события</h2>
              </div>
              <div className="details-body">
                <h3>
                  {eventLabels[selected.type] ?? selected.type}
                  {selected.name ? ` · ${selected.name}` : ""}
                </h3>
                <dl>
                  <dt>Статус</dt>
                  <dd>{statusLabels[selected.status] ?? selected.status}</dd>
                  <dt>Время (UTC)</dt>
                  <dd>
                    <time dateTime={selected.timestamp}>
                      {selected.timestamp}
                    </time>
                  </dd>
                  {selected.durationMs != null && (
                    <>
                      <dt>Длительность</dt>
                      <dd>{number.format(selected.durationMs)} мс</dd>
                    </>
                  )}
                  <dt>ID события</dt>
                  <dd>
                    <code>{selected.eventId}</code>
                  </dd>
                  <dt>ID операции</dt>
                  <dd>
                    <code>{selected.operationId}</code>
                  </dd>
                  {selected.parentId && (
                    <>
                      <dt>Родительская операция</dt>
                      <dd>
                        <code>{selected.parentId}</code>
                      </dd>
                    </>
                  )}
                  {selected.agentId && (
                    <>
                      <dt>ID агента</dt>
                      <dd>
                        <code>{selected.agentId}</code>
                      </dd>
                    </>
                  )}
                  {selected.usage && (
                    <>
                      <dt>Модель</dt>
                      <dd>{selected.usage.model}</dd>
                      <dt>Токены на входе / выходе</dt>
                      <dd>
                        {selected.usage.inputTokens ?? "—"} /{" "}
                        {selected.usage.outputTokens ?? "—"}
                      </dd>
                    </>
                  )}
                </dl>
                {selected.metadata && (
                  <>
                    <h3>Дополнительные данные</h3>
                    <pre>{JSON.stringify(selected.metadata, null, 2)}</pre>
                  </>
                )}
              </div>
            </section>
          )}
        </div>
      )}
    </main>
  );
}

createRoot(document.getElementById("root")!).render(<App />);
