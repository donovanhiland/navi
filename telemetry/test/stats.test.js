import assert from "node:assert/strict";
import { test } from "node:test";
import worker from "../src/index.js";
import { renderPage } from "../src/page.js";
import { buildStats } from "../src/stats.js";
import { fakeD1 } from "./fake-d1.js";

const now = new Date("2026-12-22T18:00:00Z");
const empty = { counts: [], active: [], activeWeek: 0, activeMonth: 0, installs: 0 };

test("stats give totals, a 30-day series, and records with their day", () => {
  const stats = buildStats({
    ...empty,
    counts: [
      { day: "2026-10-01", event: "screenshot", count: 90 },
      { day: "2026-12-21", event: "screenshot", count: 10 },
      { day: "2026-12-21", event: "dictation", count: 95 },
      { day: "2026-12-22", event: "launch", count: 500 },
    ],
    active: [{ day: "2026-12-21", people: 3 }, { day: "2026-12-22", people: 1 }],
  }, now);
  assert.equal(stats.total, 195);
  assert.equal(stats.since, "2026-10-01");
  assert.equal(stats.people.today, 1);
  assert.equal(stats.days.length, 30);
  assert.equal(stats.days[0].day, "2026-11-23");
  assert.equal(stats.days.at(-1).day, "2026-12-22");
  assert.deepEqual(stats.records.all, { value: 105, day: "2026-12-21" });
  assert.deepEqual(stats.records.screenshot, { value: 90, day: "2026-10-01" });
  assert.deepEqual(stats.records.people, { value: 3, day: "2026-12-21" });
  assert.equal(stats.records.recording, null);
});

test("an empty server still gives a full page of zeros", () => {
  const stats = buildStats(empty, now);
  assert.equal(stats.total, 0);
  assert.equal(stats.records.all, null);
  assert.ok(renderPage(stats).includes("Navi stats"));
});

test("page data cannot close its script tag", () => {
  assert.ok(!renderPage({ since: "</script><b>" }).includes("</script><b>"));
});

test("the public stats hold no install IDs, names, or made-up events", async () => {
  const env = { DB: fakeD1() };
  const day = new Date().toISOString().slice(0, 10);
  const ids = ["6F1C2B9A-3D4E-4F50-8A61-7B8C9D0E1F23", "0A1B2C3D-3D4E-4F50-8A61-7B8C9D0E1F23"];
  for (const install of ids) {
    const body = { install, name: "Alex", platform: "mac", channel: "release", version: "1", os: "26", days: [{ day, counts: { screenshot: 4, rude: 9 } }] };
    const sent = await worker.fetch(new Request("https://navi.test/v1/report", { method: "POST", body: JSON.stringify(body) }), env);
    assert.equal(sent.status, 204);
  }
  const text = await (await worker.fetch(new Request("https://navi.test/v1/stats"), env)).text();
  const stats = JSON.parse(text);
  assert.equal(stats.totals.screenshot, 8);
  assert.deepEqual(stats.people, { today: 2, week: 2, month: 2, allTime: 2 });
  const page = await worker.fetch(new Request("https://navi.test/"), env);
  assert.match(page.headers.get("content-type"), /text\/html/);
  for (const output of [text, await page.text()]) {
    for (const hidden of [...ids, "Alex", "rude"]) assert.ok(!output.includes(hidden), hidden);
  }
});
