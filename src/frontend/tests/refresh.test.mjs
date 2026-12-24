import assert from "node:assert/strict";
import test from "node:test";
import { shouldRefreshTrace } from "../src/refresh.ts";

test("polling reloads the graph only when new events or a state transition are observed", () => {
  const running = { eventCount: 8, status: "running" };
  assert.equal(shouldRefreshTrace(running, { ...running }, "auto"), false);
  assert.equal(shouldRefreshTrace(running, { ...running, eventCount: 9 }, "auto"), true);
  assert.equal(shouldRefreshTrace(running, { ...running, status: "succeeded" }, "auto"), true);
  assert.equal(shouldRefreshTrace(null, running, "auto"), true);
});

test("manual refresh retries a failed graph request regardless of event count", () => {
  const finished = { eventCount: 18, status: "succeeded" };
  assert.equal(shouldRefreshTrace(finished, finished, "manual"), true);
  assert.equal(shouldRefreshTrace(finished, finished), false);
  assert.equal(shouldRefreshTrace(finished, null, "auto"), false);
});
