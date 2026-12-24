import assert from "node:assert/strict";
import test from "node:test";
import { pageSize, projectsUrl, runsUrl } from "../src/projects.ts";

test("project and run navigation uses the API pagination contract", () => {
  assert.equal(projectsUrl(), "/api/projects?skip=0&limit=" + pageSize);
  assert.equal(projectsUrl(pageSize), "/api/projects?skip=" + pageSize + "&limit=" + pageSize);
  assert.equal(runsUrl("a/b", pageSize), "/api/projects/a%2Fb/runs?skip=" + pageSize + "&limit=" + pageSize);
});

test("the open run's current status overrides the list without affecting other projects", async () => {
  const { displayRunStatus, projectUrl } = await import("../src/projects.ts");
  const run = { projectId: "a", id: "same", status: "running" };
  assert.equal(displayRunStatus(run, { projectId: "a", runId: "same" }, "succeeded"), "succeeded");
  assert.equal(displayRunStatus(run, { projectId: "b", runId: "same" }, "succeeded"), "running");
  assert.equal(displayRunStatus(run, null, "succeeded"), "running");
  assert.equal(projectUrl("a/b"), "/api/projects/a%2Fb");
});
