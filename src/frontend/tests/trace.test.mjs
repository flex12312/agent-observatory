import assert from "node:assert/strict";
import test from "node:test";
import { collectTrace, tracePageLimit } from "../src/tracePages.ts";

test("trace follows cursors without duplicating events", async () => {
  const calls = [];
  const data = await collectTrace(async cursor => {
    calls.push(cursor);
    return cursor === null
      ? { events: [{ eventId: "first" }], hasMore: true, nextCursor: "next" }
      : { events: [{ eventId: "first" }, { eventId: "second" }], hasMore: false, nextCursor: null };
  });
  assert.deepEqual(calls, [null, "next"]);
  assert.deepEqual(data.events.map(e => e.eventId), ["first", "second"]);
  assert.equal(data.truncated, false);
});

test("trace ends after the configured page limit and reports truncation", async () => {
  let page = 0;
  const result = await collectTrace(async () => ({ events: [], hasMore: true, nextCursor: String(++page) }));
  assert.equal(page, tracePageLimit);
  assert.equal(result.truncated, true);
});

test("invalid cursor sequences are rejected", async () => {
  await assert.rejects(collectTrace(async () => ({ events: [], hasMore: true, nextCursor: "same" })), /следующую страницу/);
});
