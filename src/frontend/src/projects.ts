export type Project = { id: string; name: string; createdAt: string };
export type Run = { id: string; projectId: string; status: string; startedAt: string; finishedAt: string | null };
export type ProjectPage = { projects: Project[]; hasMore: boolean };
export type RunPage = { runs: Run[]; hasMore: boolean };

export const pageSize = 12;
export function projectsUrl(skip = 0) {
  return "/api/projects?" + new URLSearchParams({ skip: String(skip), limit: String(pageSize) });
}
export function runsUrl(projectId: string, skip = 0) {
  return "/api/projects/" + encodeURIComponent(projectId) + "/runs?" +
    new URLSearchParams({ skip: String(skip), limit: String(pageSize) });
}

export function projectUrl(projectId: string) {
  return "/api/projects/" + encodeURIComponent(projectId);
}

export function displayRunStatus(run: Run, opened: { projectId: string; runId: string } | null, currentStatus?: string) {
  return opened?.projectId === run.projectId && opened?.runId === run.id && currentStatus
    ? currentStatus : run.status;
}
