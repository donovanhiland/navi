import { parseInstall, parseReport, summarize, windowStart } from "./report.js";
import { renderPage } from "./page.js";
import { readStats } from "./stats.js";

const maxBody = 16 * 1024;
const maxInstalls = 5000;

function json(value, status = 200, extra = {}) {
  return new Response(JSON.stringify(value), {
    status,
    headers: { "content-type": "application/json; charset=utf-8", ...extra },
  });
}

async function readJSON(request) {
  const text = await request.text();
  if (text.length > maxBody) return { error: "Report is too large" };
  try {
    return { body: JSON.parse(text) };
  } catch {
    return { error: "Body must be JSON" };
  }
}

async function report(request, env) {
  const read = await readJSON(request);
  if (read.error) return json({ error: read.error }, 400);
  const now = new Date();
  const parsed = parseReport(read.body, now);
  if (parsed.error) return json({ error: parsed.error }, 400);
  const { install, platform, channel, version, os, days } = parsed.report;
  const known = await env.DB.prepare("SELECT 1 FROM installs WHERE id = ?").bind(install).first();
  if (!known) {
    const total = await env.DB.prepare("SELECT COUNT(*) AS n FROM installs").first("n");
    if (total >= maxInstalls) return json({ error: "Too many installs" }, 429);
  }
  const seen = now.toISOString();
  const statements = [
    env.DB.prepare(
      `INSERT INTO installs (id, name, platform, channel, version, os, first_seen, last_seen)
       VALUES (?1, NULL, ?2, ?3, ?4, ?5, ?6, ?6)
       ON CONFLICT(id) DO UPDATE SET name = NULL, platform = excluded.platform,
         channel = excluded.channel, version = excluded.version, os = excluded.os, last_seen = excluded.last_seen`,
    ).bind(install, platform, channel, version, os, seen),
  ];
  const upsert = env.DB.prepare(
    `INSERT INTO counts (install_id, day, event, count) VALUES (?1, ?2, ?3, ?4)
     ON CONFLICT(install_id, day, event) DO UPDATE SET count = MAX(count, excluded.count)`,
  );
  for (const { day, counts } of days) {
    for (const [event, count] of Object.entries(counts)) {
      statements.push(upsert.bind(install, day, event, count));
    }
  }
  await env.DB.batch(statements);
  return new Response(null, { status: 204 });
}

async function forget(request, env) {
  const read = await readJSON(request);
  if (read.error) return json({ error: read.error }, 400);
  const install = parseInstall(read.body?.install);
  if (!install) return json({ error: "install must be a UUID" }, 400);
  await env.DB.batch([
    env.DB.prepare("DELETE FROM counts WHERE install_id = ?").bind(install),
    env.DB.prepare("DELETE FROM installs WHERE id = ?").bind(install),
  ]);
  return new Response(null, { status: 204 });
}

async function usage(env) {
  const now = new Date();
  const start = windowStart(now);
  const [installs, counts] = await Promise.all([
    env.DB.prepare("SELECT last_seen FROM installs WHERE last_seen >= ?").bind(start).all(),
    env.DB.prepare("SELECT day, event, count FROM counts WHERE day >= ?").bind(start).all(),
  ]);
  return json(summarize(installs.results, counts.results, now), 200, { "cache-control": "max-age=60" });
}

async function page(env) {
  return new Response(renderPage(await readStats(env.DB)), {
    headers: {
      "content-type": "text/html; charset=utf-8",
      "cache-control": "max-age=60",
      "content-security-policy": "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; base-uri 'none'; form-action 'none'",
      "x-content-type-options": "nosniff",
    },
  });
}

export default {
  async fetch(request, env) {
    const { pathname } = new URL(request.url);
    try {
      if (request.method === "POST" && pathname === "/v1/report") return await report(request, env);
      if (request.method === "POST" && pathname === "/v1/forget") return await forget(request, env);
      if (request.method === "GET" && pathname === "/v1/usage") return await usage(env);
      if (request.method === "GET" && pathname === "/v1/stats") return json(await readStats(env.DB), 200, { "cache-control": "max-age=60" });
      if (request.method === "GET" && pathname === "/") return await page(env);
      return json({ error: "Not found" }, 404);
    } catch (error) {
      console.error(error);
      return json({ error: "Server error" }, 500);
    }
  },
};
