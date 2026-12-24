export type RefreshMode = "auto" | "manual";
type State = { eventCount: number; status: string } | null;

/** Avoid repeatedly fetching an unchanged trace. Manual refresh always retries it. */
export function shouldRefreshTrace(previous: State, next: State, mode?: RefreshMode) {
  if (mode === "manual") return true;
  return mode === "auto" && next != null &&
    (previous == null || previous.eventCount !== next.eventCount || previous.status !== next.status);
}
