import assert from "node:assert/strict";
import test from "node:test";
import { normalizeRun, readRunAddress, runSearch } from "../src/runAddress.ts";

const projectId = "a0000000-0000-0000-0000-000000000010";
const runId = "b0000000-0000-0000-0000-000000000100";
const run = { projectId, runId };

test("a direct run link can be reopened and unrelated query parameters are preserved", () => {
  const search = runSearch("?view=history", run);
  assert.deepEqual(readRunAddress(search), { run, invalid: false });
  assert.equal(new URLSearchParams(search).get("view"), "history");
  assert.deepEqual(normalizeRun({ projectId: " " + projectId.toUpperCase(), runId }), run);
});

test("missing, duplicate, malformed and empty UUIDs are rejected", () => {
  assert.deepEqual(readRunAddress("?view=history"), { run: null, invalid: false });
  assert.deepEqual(readRunAddress("?project=" + projectId), { run: null, invalid: true });
  assert.equal(readRunAddress("?project=" + projectId + "&project=" + projectId + "&run=" + runId).invalid, true);
  assert.equal(readRunAddress("?project=bad&run=" + runId).invalid, true);
  assert.equal(normalizeRun({ projectId, runId: "00000000-0000-0000-0000-000000000000" }), null);
});
