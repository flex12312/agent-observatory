import { useEffect, useRef, useState } from "react";
import { getJson, type RunAddress } from "./history";
import { displayRunStatus, pageSize, projectUrl, projectsUrl, runsUrl, type Project, type ProjectPage, type RunPage } from "./projects";

const statuses: Record<string, string> = {
  running: "В процессе", succeeded: "Успешно", failed: "Ошибка", cancelled: "Отменён",
};
const date = (value: string) => new Date(value).toLocaleString("ru-RU", { dateStyle: "short", timeStyle: "medium" });
const message = (error: unknown) => error instanceof Error ? error.message : "Не удалось загрузить данные.";

export function ProjectBrowser({ opened, openedStatus, disabled, onOpen }: {
  opened: RunAddress | null; openedStatus?: string; disabled: boolean; onOpen: (run: RunAddress) => void;
}) {
  const [projects, setProjects] = useState<ProjectPage | null>(null);
  const [project, setProject] = useState<Project | null>(null);
  const [runs, setRuns] = useState<RunPage | null>(null);
  const [projectSkip, setProjectSkip] = useState(0);
  const [runSkip, setRunSkip] = useState(0);
  const [revision, setRevision] = useState(0);
  const [projectError, setProjectError] = useState("");
  const [runError, setRunError] = useState("");
  const [loadingProjects, setLoadingProjects] = useState(true);
  const [loadingRuns, setLoadingRuns] = useState(false);
  const manualSelection = useRef(0);
  const openedProjectId = opened?.projectId;

  useEffect(() => {
    const controller = new AbortController();
    setLoadingProjects(true);
    setProjectError("");
    void getJson<ProjectPage>(projectsUrl(projectSkip), controller.signal)
      .then(data => {
        if (!controller.signal.aborted) setProjects(data);
      })
      .catch(error => {
        if (!controller.signal.aborted) { setProjectError(message(error)); setProjects(null); }
      })
      .finally(() => { if (!controller.signal.aborted) setLoadingProjects(false); });
    return () => controller.abort();
  }, [projectSkip, revision]);

  useEffect(() => {
    if (!project) return;
    const controller = new AbortController();
    setLoadingRuns(true);
    setRunError("");
    void getJson<RunPage>(runsUrl(project.id, runSkip), controller.signal)
      .then(data => { if (!controller.signal.aborted) setRuns(data); })
      .catch(error => {
        if (!controller.signal.aborted) { setRunError(message(error)); setRuns(null); }
      })
      .finally(() => { if (!controller.signal.aborted) setLoadingRuns(false); });
    return () => controller.abort();
  }, [project, runSkip, revision]);

  useEffect(() => {
    if (!openedProjectId || openedProjectId === project?.id) return;
    const controller = new AbortController();
    const selection = manualSelection.current;
    void getJson<Project>(projectUrl(openedProjectId), controller.signal)
      .then(data => {
        if (controller.signal.aborted || selection !== manualSelection.current) return;
        setProject(data);
        setRunSkip(0);
        setRuns(null);
        setRunError("");
      })
      .catch(error => {
        if (!controller.signal.aborted && selection === manualSelection.current) setRunError(message(error));
      });
    return () => controller.abort();
  }, [openedProjectId]);

  function selectProject(value: Project) {
    manualSelection.current++;
    if (value.id === project?.id) return;
    setProject(value);
    setRunSkip(0);
    setRuns(null);
    setRunError("");
  }

  return (
    <section className="panel browser-panel" aria-label="Проекты и запуски">
      <div className="panel-heading">
        <h2>Проекты и запуски</h2>
        <button type="button" className="secondary compact" onClick={() => { setProjectSkip(0); setRunSkip(0); setRevision(x => x + 1); }}
          disabled={loadingProjects || loadingRuns || disabled}>Обновить список</button>
      </div>
      <div className="browser-grid">
        <div className="browser-column">
          <h3>Проекты</h3>
          {loadingProjects && <p role="status">Загружаем проекты…</p>}
          {projectError && <p role="alert" className="inline-error">{projectError}</p>}
          {!loadingProjects && !projectError && projects?.projects.length === 0 &&
            <p>Проектов пока нет. Запустите приложение с SDK.</p>}
          <div className="browser-list">
            {projects?.projects.map(item => (
              <button key={item.id} type="button" className="browser-item"
                aria-pressed={project?.id === item.id} disabled={disabled || loadingProjects}
                onClick={() => selectProject(item)}>
                <strong>{item.name}</strong>
                <small>{date(item.createdAt)}</small>
              </button>
            ))}
          </div>
          <div className="browser-pagination actions">
            <button type="button" className="secondary" disabled={projectSkip === 0 || disabled || loadingProjects}
              onClick={() => setProjectSkip(x => Math.max(0, x - pageSize))}>Назад</button>
            <button type="button" className="secondary" disabled={!projects?.hasMore || disabled || loadingProjects}
              onClick={() => setProjectSkip(x => x + pageSize)}>Далее</button>
          </div>
        </div>
        <div className="browser-column">
          <h3>{project ? `Запуски · ${project.name}` : "Запуски"}</h3>
          {!project && <p>Выберите проект, чтобы просмотреть его запуски.</p>}
          {loadingRuns && <p role="status">Загружаем запуски…</p>}
          {runError && <p role="alert" className="inline-error">{runError}</p>}
          {project && !loadingRuns && !runError && runs?.runs.length === 0 && <p>Запусков пока нет.</p>}
          <div className="browser-list">
            {runs?.runs.map(run => {
              const status = displayRunStatus(run, opened, openedStatus);
              return (
                <button key={run.id} type="button" className="browser-item run-item"
                  disabled={disabled || loadingRuns}
                  aria-pressed={opened?.projectId === run.projectId && opened?.runId === run.id}
                  onClick={() => onOpen({ projectId: run.projectId, runId: run.id })}>
                  <span><strong>{date(run.startedAt)}</strong><small>{run.id.slice(0, 8)}</small></span>
                  <span className="status" data-status={status}>{statuses[status] ?? status}</span>
                </button>
              );
            })}
          </div>
          {project && <div className="browser-pagination actions">
            <button type="button" className="secondary" disabled={runSkip === 0 || disabled || loadingRuns}
              onClick={() => setRunSkip(x => Math.max(0, x - pageSize))}>Назад</button>
            <button type="button" className="secondary" disabled={!runs?.hasMore || disabled || loadingRuns}
              onClick={() => setRunSkip(x => x + pageSize)}>Далее</button>
          </div>}
        </div>
      </div>
    </section>
  );
}
