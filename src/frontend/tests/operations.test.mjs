import assert from "node:assert/strict";
import test from "node:test";
import { buildOperations, operationTree, timelineBounds } from "../src/operations.ts";

const event = (id, operationId, type, seconds, extra = {}) => ({
  eventId: id, operationId, type, timestamp: new Date(seconds * 1000).toISOString(), status: "running", ...extra,
});

test("reconstructs nested operations independently of event arrival order and marks retries", () => {
  const events = [
    event("finish", "tool", "toolCallFinished", 5, { parentId: "agent", status: "failed", durationMs: 2000 }),
    event("retry", "tool", "retry", 6, { parentId: "agent", metadata: { nextOperationId: "again" } }),
    event("start", "agent", "agentStarted", 1, { parentId: "run", name: "worker" }),
    event("begin", "tool", "toolCallStarted", 3, { parentId: "agent", name: "lookup" }),
    event("root", "run", "runStarted", 0),
    event("new", "again", "toolCallStarted", 7, { parentId: "agent" }),
    event("error", "tool", "error", 4, { parentId: "agent", status: "failed" }),
  ];
  const operations = buildOperations([...events, events[0]]);
  const rows = operationTree(operations);
  assert.deepEqual(rows.map(row => [row.operation.id, row.depth]), [["run", 0], ["agent", 1], ["tool", 2], ["again", 2]]);
  assert.equal(rows[2].operation.status, "failed");
  assert.equal(rows[2].operation.durationMs, 2000);
  assert.equal(rows[2].operation.eventCount, 4);
  assert.equal(rows[3].operation.retryOf, "tool");
  assert.deepEqual(timelineBounds(operations), { start: 0, end: 7000 });
});

test("missing and cyclic parents remain visible and incomplete operations are not given a duration", () => {
  const rows = operationTree(buildOperations([
    event("a", "a", "agentStarted", 1, { parentId: "b" }),
    event("b", "b", "agentStarted", 2, { parentId: "a" }),
    event("c", "c", "toolCallFinished", 3, { parentId: "absent", status: "succeeded", durationMs: 8 }),
  ]));
  assert.equal(rows.length, 3);
  assert.ok(rows.every(row => row.warning));
  assert.equal(rows[0].operation.durationMs, null);
  assert.equal(rows[2].operation.started, false);
  assert.equal(rows[2].operation.finished, true);
});
