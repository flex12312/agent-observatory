import { emptyFilters, getJson, historyUrl, type RunAddress } from "./history";
import { collectTrace, type TracePage } from "./tracePages";

export function loadTrace(run: RunAddress, signal?: AbortSignal) {
  return collectTrace(cursor => getJson<TracePage>(historyUrl(run, emptyFilters, cursor, 100), signal));
}
