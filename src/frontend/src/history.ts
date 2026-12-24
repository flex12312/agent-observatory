export type EventFilters = {
  q: string;
  type: string;
  status: string;
  from: string;
  to: string;
};

export const emptyFilters: EventFilters = { q: "", type: "", status: "", from: "", to: "" };

export type RunAddress = { projectId: string; runId: string };
export function runUrl(run: RunAddress) {
  return `/api/telemetry/projects/${encodeURIComponent(run.projectId)}/runs/${encodeURIComponent(run.runId)}`;
}

function utc(value: string) {
  return value ? new Date(value + "Z").toISOString() : "";
}

export function historyUrl(run: RunAddress, filters: EventFilters, cursor: string | null, limit = 25) {
  const from = utc(filters.from);
  const to = utc(filters.to);
  if (from && to && Date.parse(from) >= Date.parse(to)) {
    throw new Error("Конец периода должен быть позже начала.");
  }
  const params = new URLSearchParams({ limit: String(limit) });
  for (const [key, value] of Object.entries({
    q: filters.q.trim(), type: filters.type, status: filters.status, from, to, cursor,
  })) {
    if (value) params.set(key, value);
  }
  return runUrl(run) + "/events?" + params.toString();
}

export async function getJson<T>(url: string, signal?: AbortSignal): Promise<T> {
  const timeout = AbortSignal.timeout(10000);
  const response = await fetch(url, { signal: signal ? AbortSignal.any([signal, timeout]) : timeout });
  if (!response.ok) {
    if (response.status === 404) throw new Error("Проект или запуск не найден.");
    if (response.status === 400) throw new Error("Проверьте параметры поиска и фильтров.");
    throw new Error(`API вернул статус ${response.status}. Проверьте запуск API и базы данных.`);
  }
  return response.json();
}

export function operationFilters(operationId: string): EventFilters {
  return { ...emptyFilters, q: operationId };
}
