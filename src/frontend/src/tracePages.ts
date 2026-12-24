import type { RunEvent } from "./operations";

export const tracePageLimit = 5;
export type TracePage = { events: RunEvent[]; hasMore: boolean; nextCursor: string | null };

export async function collectTrace(readPage: (cursor: string | null) => Promise<TracePage>) {
  const events: RunEvent[] = [];
  const seen = new Set<string>();
  const cursors = new Set<string>();
  let cursor: string | null = null;
  for (let page = 0; page < tracePageLimit; page++) {
    const response = await readPage(cursor);
    for (const event of response.events) {
      if (!seen.has(event.eventId)) { seen.add(event.eventId); events.push(event); }
    }
    if (!response.hasMore) return { events, truncated: false };
    if (!response.nextCursor || cursors.has(response.nextCursor)) throw new Error("Не удалось прочитать следующую страницу трассы.");
    cursor = response.nextCursor;
    cursors.add(cursor);
  }
  return { events, truncated: true };
}
