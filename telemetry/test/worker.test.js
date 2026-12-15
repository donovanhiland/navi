import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import worker from "../src/index.js";
import { fakeD1 } from "./fake-d1.js";

const fixture = JSON.parse(readFileSync(new URL("../../shared-fixtures/telemetry/report.json", import.meta.url), "utf8"));

function today(offset = 0) {
  return new Date(Date.now() + offset * 86400000).toISOString().slice(0, 10);
}

function reportFor(overrides = {}) {
  return {
    ...fixture,
    days: [
      { day: today(-1), counts: { launch: 1, screenshot: 4 } },
      { day: today(), counts: { launch: 2, dictation: 7 } },
    ],
    ...overrides,
  };
}

function call(env, method, path, body) {
  const init = { method };
  if (body !== undefined) init.body = typeof body === "string" ? body : JSON.stringify(body);
  return worker.fetch(new Request(`https://navi.test${path}`, init), env);
}

test("a report shows up in usage, under its name", async () => {
  const env = { DB: fakeD1() };
  assert.equal((await call(env, "POST", "/v1/report", reportFor())).status, 204);
  const usage = await (await call(env, "GET", "/v1/usage")).json();
  assert.equal(usage.activeWeek, 1);
  assert.equal(usage.people[0].name, "Alex");
  assert.deepEqual(usage.people[0].counts, { launch: 3, screenshot: 4, dictation: 7 });
  assert.equal(usage.people[0].activeDays, 2);
});

test("sending a day again keeps the larger count", async () => {
  const env = { DB: fakeD1() };
  await call(env, "POST", "/v1/report", reportFor());
  await call(env, "POST", "/v1/report", reportFor({ name: "Alex R", days: [{ day: today(), counts: { launch: 1, dictation: 9 } }] }));
  const usage = await (await call(env, "GET", "/v1/usage")).json();
  assert.equal(usage.people.length, 1);
  assert.equal(usage.people[0].name, "Alex R");
  assert.deepEqual(usage.people[0].counts, { launch: 3, screenshot: 4, dictation: 9 });
});

test("forget deletes the install and its counts", async () => {
  const env = { DB: fakeD1() };
  await call(env, "POST", "/v1/report", reportFor());
  assert.equal((await call(env, "POST", "/v1/forget", { install: fixture.install.toLowerCase() })).status, 204);
  const usage = await (await call(env, "GET", "/v1/usage")).json();
  assert.equal(usage.people.length, 0);
  assert.equal(env.DB.raw.prepare("SELECT COUNT(*) AS n FROM counts").get().n, 0);
});

test("bad requests get 400 or 404", async () => {
  const env = { DB: fakeD1() };
  assert.equal((await call(env, "POST", "/v1/report", "{")).status, 400);
  assert.equal((await call(env, "POST", "/v1/report", { install: "x" })).status, 400);
  assert.equal((await call(env, "POST", "/v1/report", "x".repeat(20000))).status, 400);
  assert.equal((await call(env, "POST", "/v1/forget", {})).status, 400);
  assert.equal((await call(env, "GET", "/v1/report")).status, 404);
});
