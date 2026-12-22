import { dayString } from "./report.js";

const dayMs = 24 * 60 * 60 * 1000;
export const chartDays = 30;
export const features = ["screenshot", "clip", "dictation", "recording", "image", "file"];

const allCaptures = (counts) => features.reduce((sum, event) => sum + (counts[event] ?? 0), 0);

function best(days, value) {
  return days.reduce((top, day) => (value(day) > (top?.value ?? 0) ? { value: value(day), day: day.day } : top), null);
}

export function daysBack(now, count) {
  return dayString(new Date(now.getTime() - count * dayMs));
}

export function buildStats({ counts, active, activeWeek, activeMonth, installs }, now = new Date()) {
  const byDay = new Map();
  const at = (day) => {
    if (!byDay.has(day)) byDay.set(day, { day, people: 0, counts: {} });
    return byDay.get(day);
  };
  for (const { day, event, count } of counts) {
    if (features.includes(event) && count > 0) at(day).counts[event] = count;
  }
  for (const { day, people } of active) at(day).people = people;

  const history = [...byDay.values()].sort((a, b) => (a.day < b.day ? -1 : 1));
  const totals = Object.fromEntries(features.map((event) => [event, history.reduce((sum, day) => sum + (day.counts[event] ?? 0), 0)]));
  return {
    generatedAt: now.toISOString(),
    since: history[0]?.day ?? null,
    people: { today: byDay.get(dayString(now))?.people ?? 0, week: activeWeek, month: activeMonth, allTime: installs },
    total: allCaptures(totals),
    totals,
    days: Array.from({ length: chartDays }, (_, i) => {
      const day = daysBack(now, chartDays - 1 - i);
      return byDay.get(day) ?? { day, people: 0, counts: {} };
    }),
    records: {
      all: best(history, (day) => allCaptures(day.counts)),
      people: best(history, (day) => day.people),
      ...Object.fromEntries(features.map((event) => [event, best(history, (day) => day.counts[event] ?? 0)])),
    },
  };
}

export async function readStats(db, now = new Date()) {
  const activeSince = (day) =>
    db.prepare("SELECT COUNT(DISTINCT install_id) AS n FROM counts WHERE count > 0 AND day >= ?").bind(day).first("n");
  const [counts, active, activeWeek, activeMonth, installs] = await Promise.all([
    db.prepare("SELECT day, event, SUM(count) AS count FROM counts GROUP BY day, event").all(),
    db.prepare("SELECT day, COUNT(DISTINCT install_id) AS people FROM counts WHERE count > 0 GROUP BY day").all(),
    activeSince(daysBack(now, 6)),
    activeSince(daysBack(now, chartDays - 1)),
    db.prepare("SELECT COUNT(*) AS n FROM installs").first("n"),
  ]);
  return buildStats({ counts: counts.results, active: active.results, activeWeek, activeMonth, installs }, now);
}
