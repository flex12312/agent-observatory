import type { RunAddress } from "./history";

export const guidPattern = "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}";
const guid = new RegExp("^" + guidPattern + "$");
const empty = "00000000-0000-0000-0000-000000000000";

export function normalizeRun(run: RunAddress): RunAddress | null {
  const projectId = run.projectId.trim().toLowerCase();
  const runId = run.runId.trim().toLowerCase();
  if (![projectId, runId].every(id => guid.test(id) && id !== empty)) return null;
  return { projectId, runId };
}

export function readRunAddress(search: string): { run: RunAddress | null; invalid: boolean } {
  const params = new URLSearchParams(search);
  if (!params.has("project") && !params.has("run")) return { run: null, invalid: false };
  if (params.getAll("project").length !== 1 || params.getAll("run").length !== 1) {
    return { run: null, invalid: true };
  }
  const run = normalizeRun({ projectId: params.get("project") ?? "", runId: params.get("run") ?? "" });
  return { run, invalid: !run };
}

export function runSearch(search: string, run: RunAddress) {
  const params = new URLSearchParams(search);
  params.set("project", run.projectId);
  params.set("run", run.runId);
  return "?" + params.toString();
}
