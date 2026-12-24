import assert from "node:assert/strict";
import test from "node:test";
import { pageSize, projectsUrl, runsUrl } from "../src/projects.ts";

test("project and run navigation uses the API pagination contract", () => {
  assert.equal(projectsUrl(), "/api/projects?skip=0&limit=" + pageSize);
  assert.equal(projectsUrl(pageSize), "/api/projects?skip=" + pageSize + "&limit=" + pageSize);
  assert.equal(runsUrl("a/b", pageSize), "/api/projects/a%2Fb/runs?skip=" + pageSize + "&limit=" + pageSize);
});
