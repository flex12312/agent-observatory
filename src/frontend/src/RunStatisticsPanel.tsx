type ModelStatistics = {
  model: string;
  calls: number;
  durationMs: number | null;
  durationReports: number;
  inputTokens: number | null;
  outputTokens: number | null;
  inputTokenReports: number;
  outputTokenReports: number;
};

export type RunStatistics = {
  status: string;
  runDurationMs: number | null;
  reportedRunDurationMs: number | null;
  eventCount: number;
  errorCount: number;
  retryCount: number;
  failedFinishedCount: number;
  modelCallCount: number;
  toolCallCount: number;
  modelDurationMs: number | null;
  modelDurationReports: number;
  toolDurationMs: number | null;
  toolDurationReports: number;
  inputTokens: number | null;
  outputTokens: number | null;
  inputTokenReports: number;
  outputTokenReports: number;
  models: ModelStatistics[];
  hasMoreModels: boolean;
};

const formatter = new Intl.NumberFormat("ru", { maximumFractionDigits: 2 });
const value = (n: number | null) => n === null ? "—" : formatter.format(n);
const milliseconds = (n: number | null) => n === null ? "—" : value(n) + " мс";

export function RunStatisticsPanel({ stats }: { stats: RunStatistics }) {
  const labels: Record<string, string> = {
    running: "В процессе", succeeded: "Успешно", failed: "Ошибка", cancelled: "Отменено",
  };
  return (
    <section className="panel statistics" aria-labelledby="statistics-title">
      <div className="panel-heading">
        <h2 id="statistics-title">Статистика всего запуска</h2>
        <span className="status" data-status={stats.status}>{labels[stats.status] ?? stats.status}</span>
      </div>
      <dl className="metrics">
        <div><dt>События</dt><dd>{value(stats.eventCount)}</dd></div>
        <div><dt>Ошибки</dt><dd>{value(stats.errorCount)}</dd></div>
        <div><dt>Повторы</dt><dd>{value(stats.retryCount)}</dd></div>
        <div><dt>Неудачные завершения</dt><dd>{value(stats.failedFinishedCount)}</dd></div>
        <div><dt>Длительность источника</dt><dd>{milliseconds(stats.reportedRunDurationMs)}</dd></div>
        <div><dt>Длительность на сервере</dt><dd>{milliseconds(stats.runDurationMs)}</dd></div>
        <div><dt>Вызовы моделей</dt><dd>{value(stats.modelCallCount)}</dd>
          <small>{milliseconds(stats.modelDurationMs)} · {stats.modelDurationReports} с длительностью</small></div>
        <div><dt>Вызовы инструментов</dt><dd>{value(stats.toolCallCount)}</dd>
          <small>{milliseconds(stats.toolDurationMs)} · {stats.toolDurationReports} с длительностью</small></div>
        <div><dt>Входные токены</dt><dd>{value(stats.inputTokens)}</dd>
          <small>{stats.inputTokenReports} с данными</small></div>
        <div><dt>Выходные токены</dt><dd>{value(stats.outputTokens)}</dd>
          <small>{stats.outputTokenReports} с данными</small></div>
      </dl>
      {stats.models.length > 0 && (
        <div className="model-table">
          <table>
            <caption>Использование моделей</caption>
            <thead><tr><th scope="col">Модель</th><th scope="col">Вызовы</th><th scope="col">Вход / выход</th><th scope="col">Сумма длительностей</th></tr></thead>
            <tbody>{stats.models.map(model => (
              <tr key={model.model}>
                <th scope="row">{model.model}</th><td>{value(model.calls)}</td>
                <td>{value(model.inputTokens)} / {value(model.outputTokens)}</td>
                <td>{milliseconds(model.durationMs)}</td>
              </tr>
            ))}</tbody>
          </table>
          {stats.hasMoreModels && <p>Показаны первые 50 моделей; итоговые суммы учитывают остальные.</p>}
        </div>
      )}
    </section>
  );
}
