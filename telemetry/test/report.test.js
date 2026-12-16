import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { parseReport, summarize } from "../src/report.js";

const fixture = JSON.parse(readFileSync(new URL("../../shared-fixtures/telemetry/report.json", import.meta.url), "utf8"));
const now = new Date("2026-12-15T18:00:00Z");

test("the shared fixture is a valid report", () => {
  const { report, error } = parseReport(fixture, now);
  assert.equal(error, undefined);
  assert.equal(report.install, "6F1C2B9A-3D4E-4F50-8A61-7B8C9D0E1F23");
  assert.equal(report.name, "Alex");
  assert.deepEqual(report.days[0], { day: "2026-12-14", counts: { launch: 1, screenshot: 4, clip: 12 } });
});

test("install IDs are stored in upper case", () => {
  const { report } = parseReport({ ...fixture, install: fixture.install.toLowerCase() }, now);
  assert.equal(report.install, fixture.install);
});

test("names are trimmed, cut to 60 characters, and blank names become null", () => {
  assert.equal(parseReport({ ...fixture, name: "  Sam\n " }, now).report.name, "Sam");
  assert.equal(parseReport({ ...fixture, name: "x".repeat(80) }, now).report.name.length, 60);
  assert.equal(parseReport({ ...fixture, name: "   " }, now).report.name, null);
  assert.equal(parseReport({ ...fixture, name: undefined }, now).report.name, null);
  assert.ok(parseReport({ ...fixture, name: 5 }, now).error);
});

test("bad reports are refused", () => {
  const bad = [
    null,
    [],
    { ...fixture, install: "not-a-uuid" },
    { ...fixture, platform: "linux" },
    { ...fixture, channel: "beta" },
    { ...fixture, version: "" },
    { ...fixture, days: "today" },
    { ...fixture, days: Array.from({ length: 15 }, (_, i) => ({ day: `2026-12-${String(i + 1).padStart(2, "0")}`, counts: {} })) },
    { ...fixture, days: [{ day: "2026-02-30", counts: {} }] },
    { ...fixture, days: [{ day: "2025-01-01", counts: {} }] },
    { ...fixture, days: [{ day: "2026-12-30", counts: {} }] },
    { ...fixture, days: [{ day: "2026-12-15", counts: { "Bad Event": 1 } }] },
    { ...fixture, days: [{ day: "2026-12-15", counts: { launch: -1 } }] },
    { ...fixture, days: [{ day: "2026-12-15", counts: { launch: 1.5 } }] },
    { ...fixture, days: [{ day: "2026-12-15", counts: { launch: 100001 } }] },
    { ...fixture, days: [{ day: "2026-12-15", counts: {} }, { day: "2026-12-15", counts: {} }] },
  ];
  for (const body of bad) assert.ok(parseReport(body, now).error, JSON.stringify(body));
});

test("zero counts are dropped", () => {
  const { report } = parseReport({ ...fixture, days: [{ day: "2026-12-15", counts: { launch: 0, clip: 2 } }] }, now);
  assert.deepEqual(report.days[0].counts, { clip: 2 });
});

test("summarize adds up the last 30 days and leaves out install IDs", () => {
  const installs = [
    { id: "A", name: "Alex", platform: "mac", channel: "release", version: "0.2.12", os: "26.1", first_seen: "2026-11-20T10:00:00Z", last_seen: "2026-12-15T09:00:00Z" },
    { id: "B", name: null, platform: "windows", channel: "release", version: "0.2.11", os: "10.0.26100", first_seen: "2026-11-01T10:00:00Z", last_seen: "2026-12-01T09:00:00Z" },
    { id: "C", name: "Old", platform: "mac", channel: "dev", version: "0.1.0", os: "15.0", first_seen: "2026-10-01T10:00:00Z", last_seen: "2026-10-02T09:00:00Z" },
  ];
  const counts = [
    { install_id: "A", day: "2026-12-14", event: "screenshot", count: 4 },
    { install_id: "A", day: "2026-12-15", event: "screenshot", count: 1 },
    { install_id: "A", day: "2026-12-15", event: "launch", count: 1 },
    { install_id: "A", day: "2026-11-01", event: "screenshot", count: 50 },
    { install_id: "B", day: "2026-12-01", event: "dictation", count: 3 },
  ];
  const summary = summarize(installs, counts, now);
  assert.equal(summary.activeMonth, 2);
  assert.equal(summary.activeWeek, 1);
  assert.deepEqual(summary.people.map((person) => person.name), ["Alex", null]);
  assert.deepEqual(summary.people[0].counts, { screenshot: 5, launch: 1 });
  assert.equal(summary.people[0].activeDays, 2);
  assert.equal(summary.people[1].activeDays, 1);
  assert.ok(!JSON.stringify(summary).includes('"id"'));
});
