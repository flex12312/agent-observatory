import { useEffect, useMemo, useState } from "react";
import type { RunAddress } from "./history";
import { buildOperations, operationTree, timelineBounds, type Operation } from "./operations";
import { loadTrace } from "./trace";
import { buildTraceExport } from "./traceExport";

const statuses: Record<string, string> = { running: "В процессе", succeeded: "Успешно", failed: "Ошибка", cancelled: "Отменён" };
const format = new Intl.NumberFormat("ru", { maximumFractionDigits: 1 });
const duration = (ms: number | null) => ms == null ? "—" : ms < 1000 ? format.format(ms) + " мс" : format.format(ms / 1000) + " с";
function Status({ op }: { op: Operation }) {
  return <span className="status" data-status={op.status}>{statuses[op.status] ?? op.status}</span>;
}

export function OperationView({ run, revision, onInspect, disabled }: {
  run: RunAddress; revision: number; onInspect: (operationId: string) => void; disabled: boolean;
}) {
  const [trace, setTrace] = useState<(Awaited<ReturnType<typeof loadTrace>> & { fetchedAt: string }) | null>(null);
  const [error, setError] = useState("");
  const [loading, setLoading] = useState(true);
  const [selected, setSelected] = useState<string | null>(null);
  const [tab, setTab] = useState<"tree" | "timeline">("tree");
  const projectId = run.projectId, runId = run.runId;

  useEffect(() => {
    const controller = new AbortController();
    setLoading(true);
    setError("");
    void loadTrace({ projectId, runId }, controller.signal)
      .then(data => { if (!controller.signal.aborted) setTrace({ ...data, fetchedAt: new Date().toISOString() }); })
      .catch(failure => {
        if (!controller.signal.aborted) setError(failure instanceof Error ? failure.message : "Не удалось загрузить операции.");
      })
      .finally(() => { if (!controller.signal.aborted) setLoading(false); });
    return () => controller.abort();
  }, [projectId, runId, revision]);

  const operations = useMemo(() => buildOperations(trace?.events ?? []), [trace]);
  const rows = useMemo(() => operationTree(operations), [operations]);
  const bounds = timelineBounds(operations);
  const op = operations.find(item => item.id === selected) ?? operations.find(item => item.errorCount > 0) ?? operations[0];

  function downloadTrace() {
    if (!trace) return;
    const data = JSON.stringify(buildTraceExport(run, trace), null, 2);
    const url = URL.createObjectURL(new Blob([data], { type: "application/json;charset=utf-8" }));
    const link = document.createElement("a");
    link.href = url;
    link.download = `run-${run.runId}.json`;
    document.body.append(link);
    link.click();
    link.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);
  }

  return (
    <section className="panel operation-panel" aria-label="Операции запуска">
      <div className="panel-heading">
        <h2>Операции запуска <span>· {operations.length}</span></h2>
        <div className="operation-tabs">
          <button type="button" className="compact secondary" aria-pressed={tab === "tree"} onClick={() => setTab("tree")}>Граф</button>
          <button type="button" className="compact secondary" aria-pressed={tab === "timeline"} onClick={() => setTab("timeline")}>Шкала</button>
          <button type="button" className="compact secondary" disabled={!trace || loading}
            onClick={downloadTrace}>Экспорт JSON</button>
        </div>
      </div>
      {loading && <p className="trace-note" role="status">Загружаем операции…</p>}
      {error && <p className="trace-note inline-error" role="alert">{error}{trace ? " Показаны последние полученные данные." : ""}</p>}
      {trace?.truncated && <p className="trace-note">Показаны первые 500 событий. Граф и шкала неполные.</p>}
      {!loading && !error && trace && !operations.length && <p className="trace-note">У запуска пока нет операций.</p>}
      {!!operations.length && (
        <div className="operation-workspace">
          <div className="operation-scroll">
            {tab === "tree" ? <div className="operation-tree">
              {rows.map(({ operation, depth, warning }) => (
                <div key={operation.id} className="graph-row" style={{ paddingLeft: `clamp(0px, ${Math.min(depth, 10) * 3}%, ${Math.min(depth, 10) * 18}px)` }}>
                  {depth > 0 && <span className="graph-connector" aria-hidden="true" />}
                  <button type="button" className="operation-node" aria-pressed={op?.id === operation.id}
                    onClick={() => setSelected(operation.id)}>
                    <span className="operation-node-name"><small>{operation.kind}</small><strong>{operation.name}</strong>
                      {warning && <small className="inline-error">{warning}</small>}
                      {operation.retryOf && <small>Повторная попытка</small>}
                    </span>
                    <span className="operation-node-info"><Status op={operation} /><small>{duration(operation.durationMs)}</small></span>
                  </button>
                </div>
              ))}
            </div> : <div className="operation-timeline">
              <div className="timeline-axis"><span>0 с</span><span>{duration((bounds.end - bounds.start) / 2)}</span><span>{duration(bounds.end - bounds.start)}</span></div>
              {rows.map(({ operation }) => {
                const total = bounds.end - bounds.start;
                const left = Math.min(99.5, Math.max(0, (Math.min(operation.first, operation.last) - bounds.start) * 100 / total));
                const width = Math.max(0, Math.abs(operation.last - operation.first) * 100 / total);
                return <button type="button" className="trace-line" key={operation.id} aria-pressed={op?.id === operation.id}
                  onClick={() => setSelected(operation.id)}>
                  <span className="trace-label">{operation.name}<small>{operation.kind}</small></span>
                  <span className="trace-track" aria-label={`${duration(operation.durationMs)}, ${statuses[operation.status] ?? operation.status}`}>
                    <span className="trace-bar" data-status={operation.status} data-incomplete={!operation.started || !operation.finished}
                      style={{ left: `${left}%`, width: `${width}%` }} />
                  </span>
                </button>;
              })}
              <p className="trace-note">Положение — по времени источника. Пунктир означает неполную пару событий.</p>
            </div>}
          </div>
          {op && <aside className="operation-detail">
            <small>{op.kind}</small><h3>{op.name}</h3><Status op={op} />
            <dl>
              <dt>Длительность</dt><dd>{duration(op.durationMs)}</dd>
              <dt>События / ошибки</dt><dd>{op.eventCount} / {op.errorCount}</dd>
              <dt>Начало</dt><dd>{op.started ? new Date(op.first).toLocaleString("ru-RU") : "Не получено"}</dd>
              <dt>Завершение</dt><dd>{op.finished ? new Date(op.last).toLocaleString("ru-RU") : "Не получено"}</dd>
              <dt>ID операции</dt><dd><code>{op.id}</code></dd>
              {op.parentId && <><dt>Родитель</dt><dd><code>{op.parentId}</code></dd></>}
              {op.retryOf && <><dt>Повтор операции</dt><dd><code>{op.retryOf}</code></dd></>}
            </dl>
            <div className="actions">
              <button type="button" className="secondary" disabled={disabled}
                onClick={() => onInspect(op.id)}>Показать события операции</button>
            </div>
          </aside>}
        </div>
      )}
    </section>
  );
}
