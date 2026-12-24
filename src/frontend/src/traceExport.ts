import type { RunAddress } from "./history";
import type { RunEvent } from "./operations";

export function buildTraceExport(run: RunAddress, trace: {
  events: RunEvent[]; truncated: boolean; fetchedAt: string;
}) {
  return {
    schemaVersion: 1,
    projectId: run.projectId,
    runId: run.runId,
    fetchedAt: trace.fetchedAt,
    truncated: trace.truncated,
    eventCount: trace.events.length,
    events: trace.events,
  };
}
