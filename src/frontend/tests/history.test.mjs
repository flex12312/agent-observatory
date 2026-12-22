import assert from "node:assert/strict";
import test from "node:test";
import { emptyFilters, historyUrl } from "../src/history.ts";

const run = { projectId: "project", runId: "run" };
const path = "/api/telemetry/projects/project/runs/run/events";

test("empty filters only send the page size", () => {
  assert.equal(historyUrl(run, emptyFilters, null), path + "?limit=25");
});

test("filter values and cursor are URL encoded without changing their meaning", () => {
  const cursor = "2026-01-01T12:00:00.0000000+00:00|00000000-0000-0000-0000-000000000001";
  const filters = {
    q: " Alpha% & β ", type: "error", status: "failed",
    from: "2026-01-01T12:00", to: "2026-01-01T13:00",
  };
  const url = new URL(historyUrl(run, filters, cursor, 10), "http://localhost");
  assert.equal(url.pathname, path);
  assert.deepEqual(Object.fromEntries(url.searchParams), {
    limit: "10", q: "Alpha% & β", type: "error", status: "failed",
    from: "2026-01-01T12:00:00.000Z", to: "2026-01-01T13:00:00.000Z", cursor,
  });
  assert.equal(new URL(historyUrl(run, filters, null), "http://localhost").searchParams.has("cursor"), false);
});

test("invalid time range is rejected before sending a request", () => {
  assert.throws(() => historyUrl(run, {
    ...emptyFilters, from: "2026-01-01T13:00", to: "2026-01-01T12:00",
  }, null), /Конец периода/);
});
