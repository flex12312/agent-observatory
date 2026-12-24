import { useEffect, useRef, useState, type FormEvent } from "react";
import { createRoot } from "react-dom/client";
import { emptyFilters, getJson, historyUrl, operationFilters, runUrl, type EventFilters, type RunAddress } from "./history";
import { RunStatisticsPanel, type RunStatistics } from "./RunStatisticsPanel";
import { ProjectBrowser } from "./ProjectBrowser";
import { OperationView } from "./OperationView";
import type { RunEvent } from "./operations";
import { guidPattern, normalizeRun, readRunAddress, runSearch } from "./runAddress";
import { shouldRefreshTrace, type RefreshMode } from "./refresh";
import "./styles.css";

type RunHistory = { events: RunEvent[]; hasMore: boolean; nextCursor: string | null };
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
const number = new Intl.NumberFormat("ru");
const utcTime = (timestamp: string) =>
  timestamp.split("T")[1]?.replace(/(?:Z|\+00:00)$/, "") ?? timestamp;

function App() {
  const [projectId, setProjectId] = useState("");
  const [runId, setRunId] = useState("");
  const [history, setHistory] = useState<RunHistory | null>(null);
  const [opened, setOpened] = useState<RunAddress | null>(null);
  const [statistics, setStatistics] = useState<RunStatistics | null>(null);
  const [filters, setFilters] = useState<EventFilters>(emptyFilters);
  const [applied, setApplied] = useState<EventFilters>(emptyFilters);
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState("");
  const [autoRefresh, setAutoRefresh] = useState(true);
  const [traceRevision, setTraceRevision] = useState(0);
  const [lastRefresh, setLastRefresh] = useState<number | null>(null);
  const busy = useRef(false);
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

  async function loadPage(run: RunAddress, activeFilters: EventFilters,
    pages: (string | null)[], refreshStats: boolean, refreshMode?: RefreshMode) {
    if (busy.current) return;
    busy.current = true;
    setError("");
    setLoading(true);
    const controller = new AbortController();
    try {
      const cursor = pages[pages.length - 1];
      const [data, stats] = await Promise.all([
        getJson<RunHistory>(historyUrl(run, activeFilters, cursor), controller.signal),
        refreshStats ? getJson<RunStatistics>(runUrl(run) + "/statistics", controller.signal) : Promise.resolve(null),
      ]);
      const search = runSearch(window.location.search, run);
      if (window.location.search !== search) {
        window.history.replaceState(null, "", window.location.pathname + search + window.location.hash);
      }
      setOpened(run);
      setHistory(data);
      if (shouldRefreshTrace(statistics, stats, refreshMode ?? "auto")) setTraceRevision(x => x + 1);
      if (stats) { setStatistics(stats); setLastRefresh(Date.now()); }
      setApplied(activeFilters);
      setCursors(pages);
      setSelectedId(current => data.events.some(item => item.eventId === current) ? current :
        data.events.find(item => item.type === "error")?.eventId ?? data.events[0]?.eventId ?? null);
    } catch (failure) {
      setError(failure instanceof TypeError
        ? "Не удалось подключиться к API."
        : failure instanceof Error ? failure.message : "Не удалось загрузить историю.");
    } finally {
      controller.abort();
      busy.current = false;
      setLoading(false);
    }
  }

  const watching = autoRefresh && statistics?.status === "running" && cursors.length === 1;
  // Wait until the current request has completed before scheduling the next one.
  useEffect(() => {
    if (!opened || !watching || loading) return;
    const timer = window.setTimeout(() => {
      void loadPage(opened, applied, [null], true, "auto");
    }, 3000);
    return () => window.clearTimeout(timer);
  }, [opened, applied, watching, loading, lastRefresh]);

  function refreshRun() {
    if (opened) void loadPage(opened, applied, [null], true, "manual");
  }

  async function openRun(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (loading) return;
    await openAddress({ projectId: projectId.trim(), runId: runId.trim() });
  }

  async function openAddress(address: RunAddress) {
    if (busy.current) return;
    const run = normalizeRun(address);
    if (!run) {
      setError("Укажите корректные ненулевые идентификаторы проекта и запуска.");
      return;
    }
    setProjectId(run.projectId);
    setRunId(run.runId);
    setHistory(null);
    setOpened(null);
    setStatistics(null);
    setLastRefresh(null);
    setSelectedId(null);
    setFilters(emptyFilters);
    await loadPage(run, emptyFilters, [null], true);
  }

  useEffect(() => {
    const address = readRunAddress(window.location.search);
    if (address.run) void openAddress(address.run);
    else if (address.invalid) setError("Некорректная ссылка на запуск. Выберите проект и запуск из списка.");
  }, []);

  function applyFilters(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (opened) void loadPage(opened, filters, [null], true);
  }

  function inspectOperation(operationId: string) {
    if (!opened || busy.current) return;
    const activeFilters = operationFilters(operationId);
    setFilters(activeFilters);
    void loadPage(opened, activeFilters, [null], true);
  }

  function resetFilters() {
    setFilters(emptyFilters);
    if (opened) void loadPage(opened, emptyFilters, [null], true);
  }

  function nextPage() {
    if (opened && history?.nextCursor) void loadPage(opened, applied, [...cursors, history.nextCursor], false);
  }

  function previousPage() {
    if (opened && cursors.length > 1) void loadPage(opened, applied, cursors.slice(0, -1), false);
  }

  function setFilter(key: keyof EventFilters, value: string) {
    setFilters(current => ({ ...current, [key]: value }));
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
        <h1>Мониторинг запусков</h1>
        <p>
          Просмотрите действия агента, ошибки и результаты повторных попыток.
        </p>
      </section>
      <ProjectBrowser opened={opened} openedStatus={statistics?.status} disabled={loading} onOpen={run => void openAddress(run)} />
      <details className="manual-open">
        <summary>Открыть по идентификатору</summary>
      <form onSubmit={openRun}>
        <label>
          Проект{" "}
          <input
            required
            pattern={guidPattern}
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
            pattern={guidPattern}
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
      </details>
      {loading && <p role="status">Загружаем события…</p>}
      {error && (
        <p role="alert" className="notice error">
          {error}{opened && " Показаны последние успешно полученные данные."}
        </p>
      )}
      {opened && (
        <>
          <div className="run-toolbar">
            <p className="opened-run">Запуск: <code>{opened.runId}</code></p>
            <div className="run-controls">
              <label className="watch-toggle"><input type="checkbox" checked={autoRefresh}
                onChange={e => setAutoRefresh(e.target.checked)} /> Автообновление</label>
              <button type="button" className="compact secondary" disabled={loading} onClick={refreshRun}>Обновить</button>
            </div>
            <small>{watching ? "Обновление каждые 3 секунды" : autoRefresh && cursors.length > 1 ? "Автообновление приостановлено на следующих страницах" : "Ручное обновление"}
              {lastRefresh != null && " · " + new Date(lastRefresh).toLocaleTimeString("ru-RU")}</small>
          </div>
          {statistics && <RunStatisticsPanel stats={statistics} />}
          <OperationView key={opened.projectId + ":" + opened.runId} run={opened} revision={traceRevision} onInspect={inspectOperation} disabled={loading} />
          <form className="filters" onSubmit={applyFilters} aria-label="Фильтры событий">
            <label className="search-field">
              Поиск
              <input value={filters.q} maxLength={200} disabled={loading}
                placeholder="Название, код ошибки или ID" onChange={e => setFilter("q", e.target.value)} />
            </label>
            <label>Тип
              <select value={filters.type} disabled={loading} onChange={e => setFilter("type", e.target.value)}>
                <option value="">Все типы</option>
                {Object.entries(eventLabels).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
              </select>
            </label>
            <label>Статус
              <select value={filters.status} disabled={loading} onChange={e => setFilter("status", e.target.value)}>
                <option value="">Все статусы</option>
                {Object.entries(statusLabels).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
              </select>
            </label>
            <label>С (UTC)
              <input type="datetime-local" value={filters.from} disabled={loading}
                onChange={e => setFilter("from", e.target.value)} />
            </label>
            <label>До (UTC, не включительно)
              <input type="datetime-local" value={filters.to} disabled={loading}
                onChange={e => setFilter("to", e.target.value)} />
            </label>
            <div className="actions filter-actions">
              <button className="primary" disabled={loading}>Применить</button>
              <button className="secondary" type="button" disabled={loading} onClick={resetFilters}>Сбросить</button>
            </div>
          </form>
        </>
      )}
      {history && events.length === 0 && (
        <p role="status" className="notice">Нет событий по выбранным условиям.</p>
      )}
      {history && (
        <nav className="pagination actions" aria-label="Страницы событий">
          <button type="button" className="secondary" disabled={loading || cursors.length === 1}
            onClick={previousPage}>Назад</button>
          <span>Страница {cursors.length} · {events.length} событий</span>
          <button type="button" className="secondary" disabled={loading || !history.hasMore || !history.nextCursor}
            onClick={nextPage}>Далее</button>
        </nav>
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
