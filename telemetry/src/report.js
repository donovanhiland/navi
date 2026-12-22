export const limits = {
  version: 32,
  os: 32,
  days: 14,
  eventsPerDay: 32,
  count: 100000,
  pastDays: 35,
  windowDays: 30,
  weekDays: 7,
};

const uuidPattern = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const eventPattern = /^[a-z][a-z0-9._-]{0,39}$/;
const dayPattern = /^\d{4}-\d{2}-\d{2}$/;
const platforms = new Set(["mac", "windows"]);
const channels = new Set(["release", "dev"]);
const dayMs = 24 * 60 * 60 * 1000;

export function dayString(date) {
  return date.toISOString().slice(0, 10);
}

export function parseInstall(value) {
  if (typeof value !== "string" || !uuidPattern.test(value)) return null;
  return value.toUpperCase();
}

function shortText(value, max) {
  if (value === undefined || value === null) return null;
  if (typeof value !== "string") return undefined;
  const trimmed = value.replace(/[\u0000-\u001f\u007f]/g, "").trim();
  if (trimmed.length === 0) return null;
  return [...trimmed].slice(0, max).join("");
}

function parseDay(entry, earliest, latest) {
  if (!entry || typeof entry !== "object") return null;
  const { day, counts } = entry;
  if (typeof day !== "string" || !dayPattern.test(day)) return null;
  const time = Date.parse(`${day}T00:00:00Z`);
  if (Number.isNaN(time) || dayString(new Date(time)) !== day) return null;
  if (day < earliest || day > latest) return null;
  if (!counts || typeof counts !== "object" || Array.isArray(counts)) return null;
  const entries = Object.entries(counts);
  if (entries.length > limits.eventsPerDay) return null;
  const clean = {};
  for (const [event, count] of entries) {
    if (!eventPattern.test(event)) return null;
    if (!Number.isInteger(count) || count < 0 || count > limits.count) return null;
    if (count > 0) clean[event] = count;
  }
  return { day, counts: clean };
}

export function parseReport(body, now = new Date()) {
  if (!body || typeof body !== "object" || Array.isArray(body)) return { error: "Report must be an object" };
  const install = parseInstall(body.install);
  if (!install) return { error: "install must be a UUID" };
  if (!platforms.has(body.platform)) return { error: "platform must be mac or windows" };
  if (!channels.has(body.channel)) return { error: "channel must be release or dev" };
  const version = shortText(body.version, limits.version);
  const os = shortText(body.os, limits.os);
  if (!version || !os) return { error: "version and os are required" };
  if (!Array.isArray(body.days) || body.days.length > limits.days) return { error: `days must be a list of at most ${limits.days}` };
  const earliest = dayString(new Date(now.getTime() - limits.pastDays * dayMs));
  const latest = dayString(new Date(now.getTime() + 2 * dayMs));
  const days = [];
  const seen = new Set();
  for (const entry of body.days) {
    const day = parseDay(entry, earliest, latest);
    if (!day) return { error: "Each day needs a valid date in the last 35 days and counts" };
    if (seen.has(day.day)) return { error: "A day is listed twice" };
    seen.add(day.day);
    days.push(day);
  }
  return { report: { install, platform: body.platform, channel: body.channel, version, os, days } };
}

export function windowStart(now = new Date()) {
  return dayString(new Date(now.getTime() - limits.windowDays * dayMs));
}

export function summarize(installs, counts, now = new Date()) {
  const start = windowStart(now);
  const weekStart = dayString(new Date(now.getTime() - limits.weekDays * dayMs));
  const seenDays = installs.map((install) => install.last_seen.slice(0, 10)).filter((day) => day >= start);
  const totals = {};
  for (const { day, event, count } of counts) {
    if (day >= start && count > 0) totals[event] = (totals[event] ?? 0) + count;
  }
  return {
    generatedAt: now.toISOString(),
    activeWeek: seenDays.filter((day) => day >= weekStart).length,
    activeMonth: seenDays.length,
    counts: totals,
    people: [],
  };
}
