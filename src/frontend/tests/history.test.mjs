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

test("HTTP errors are surfaced and optional abort signals are passed to fetch", async () => {
  const { getJson } = await import("../src/history.ts");
  const original = globalThis.fetch;
  try {
    globalThis.fetch = async (_url, options) => {
      assert.ok(options.signal instanceof AbortSignal);
      return new Response(null, { status: 404 });
    };
    await assert.rejects(getJson("/api/missing", new AbortController().signal), /не найден/);
  } finally {
    globalThis.fetch = original;
  }
});

test("opening operation events replaces other history filters and starts on the first page", async () => {
  const { operationFilters } = await import("../src/history.ts");
  const filters = operationFilters("a0000000-0000-0000-0000-000000000010");
  assert.deepEqual(filters, { ...emptyFilters, q: "a0000000-0000-0000-0000-000000000010" });
  const query = new URL(historyUrl(run, filters, null), "http://localhost");
  assert.deepEqual(Object.fromEntries(query.searchParams), { limit: "25", q: filters.q });
});
