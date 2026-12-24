import assert from "node:assert/strict";
import test from "node:test";
import { buildTraceExport } from "../src/traceExport.ts";

test("trace export keeps IDs, fetched time, events and explicit truncation", () => {
  const run = { projectId: "p", runId: "r" };
  const events = [{ eventId: "1", operationId: "o", metadata: { code: "timeout" } }];
  const fetchedAt = "2026-01-01T00:00:00.000Z";
  const result = buildTraceExport(run, { events, fetchedAt, truncated: true });
  assert.deepEqual(JSON.parse(JSON.stringify(result)), {
    schemaVersion: 1, ...run, fetchedAt, truncated: true, eventCount: 1, events,
  });
  assert.equal(buildTraceExport(run, { events: [], fetchedAt, truncated: false }).eventCount, 0);
});
