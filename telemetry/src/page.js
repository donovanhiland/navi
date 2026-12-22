const style = `
:root { color-scheme: light; --page: #f7f7f7; --surface: #ffffff; --text: #191919; --dim: #666666; --line: #e6e6e6; --series: #257de0; --wash: #ececec; }
@media (prefers-color-scheme: dark) {
  :root { color-scheme: dark; --page: #111111; --surface: #191919; --text: #efefef; --dim: #9c9c9c; --line: #2c2c2c; --series: #338ced; --wash: #2a2a2a; }
}
* { box-sizing: border-box; }
body { margin: 0; background: var(--page); color: var(--text); font: 400 15px/1.5 -apple-system, "Segoe UI Variable", "Segoe UI", system-ui, sans-serif; }
main { max-width: 960px; margin: 0 auto; padding: 40px 20px 56px; }
header { display: flex; justify-content: space-between; align-items: baseline; gap: 16px; }
h1, h2, p, dl, dd { margin: 0; }
h1 { font-size: 20px; font-weight: 500; }
h2 { font-size: 15px; font-weight: 500; }
a { color: inherit; text-underline-offset: 3px; }
.dim { color: var(--dim); }
.hero { margin: 36px 0 32px; }
.hero strong { display: block; font-size: clamp(56px, 13vw, 88px); line-height: 1.05; font-weight: 500; letter-spacing: -0.03em; }
.people { display: grid; grid-template-columns: repeat(4, 1fr); gap: 20px; margin-bottom: 28px; }
.people div { display: flex; flex-direction: column-reverse; }
.people dd { font-size: 28px; line-height: 1.25; font-weight: 500; }
.people dt { color: var(--dim); font-size: 13px; }
section { background: var(--surface); border: 1px solid var(--line); border-radius: 12px; padding: 20px; margin-top: 16px; min-width: 0; }
.pair { display: grid; grid-template-columns: 1fr 1fr; gap: 16px; }
.filters { display: flex; flex-wrap: wrap; gap: 4px; margin: 12px 0 8px -10px; }
button { font: inherit; font-size: 13px; color: var(--dim); background: none; border: 0; border-radius: 7px; padding: 5px 10px; min-height: 32px; cursor: pointer; }
button:hover { color: var(--text); }
button[aria-pressed="true"] { background: var(--wash); color: var(--text); }
:focus-visible { outline: 2px solid var(--series); outline-offset: 2px; }
.plot svg { display: block; width: 100%; overflow: visible; }
.plot text { fill: var(--dim); font-size: 12px; font-variant-numeric: tabular-nums; }
.plot .grid { stroke: var(--line); stroke-width: 1; }
.plot path { fill: var(--series); }
.plot g:hover path, .plot g:focus path { opacity: 0.75; }
.plot g { outline: none; }
.plot g:focus-visible .hit { stroke: var(--series); }
.hit { fill: transparent; }
.rows { margin-top: 14px; display: grid; gap: 12px; }
.rows div { display: grid; grid-template-columns: 1fr auto; gap: 4px 12px; }
.bar { grid-column: 1 / -1; height: 8px; border-radius: 0 4px 4px 0; background: var(--series); min-width: 2px; }
.number { font-variant-numeric: tabular-nums; }
.records div { padding-bottom: 10px; border-bottom: 1px solid var(--line); }
.records div:last-child { padding-bottom: 0; border: 0; }
.records .when { color: var(--dim); font-size: 13px; }
.records .number { grid-row: span 2; align-self: center; font-size: 20px; font-weight: 500; }
details { margin-top: 16px; }
summary { cursor: pointer; color: var(--dim); }
.scroll { overflow-x: auto; }
table { border-collapse: collapse; width: 100%; margin-top: 12px; font-size: 13px; font-variant-numeric: tabular-nums; }
th, td { font-weight: 400; text-align: right; padding: 6px 8px; border-bottom: 1px solid var(--line); white-space: nowrap; }
th { color: var(--dim); }
th:first-child, td:first-child { text-align: left; }
#tip { position: fixed; pointer-events: none; background: var(--surface); border: 1px solid var(--line); border-radius: 8px; box-shadow: 0 4px 16px rgb(0 0 0 / 0.16); padding: 6px 10px; font-size: 13px; }
footer { margin-top: 24px; font-size: 13px; }
@media (max-width: 640px) { .pair { grid-template-columns: 1fr; gap: 0; } .people { grid-template-columns: 1fr 1fr; } main { padding-top: 24px; } }
`;

const script = `
const stats = JSON.parse(document.getElementById("data").textContent);
const names = { screenshot: "Screenshots", clip: "Clips", dictation: "Dictations", recording: "Recordings", image: "Images", file: "Files" };
const features = Object.keys(names);
const format = (n) => n.toLocaleString("en-US");
const date = (day, options) => new Date(day + "T00:00:00Z").toLocaleDateString("en-US", { timeZone: "UTC", month: "short", day: "numeric", ...options });
const total = (day) => features.reduce((sum, key) => sum + (day.counts[key] || 0), 0);
const $ = (id) => document.getElementById(id);
const tip = $("tip");
let metric = "all";

function el(name, props = {}, ...children) {
  const node = Object.assign(document.createElement(name), props);
  node.append(...children);
  return node;
}

function svg(name, attributes, text) {
  const node = document.createElementNS("http://www.w3.org/2000/svg", name);
  for (const [key, value] of Object.entries(attributes)) node.setAttribute(key, value);
  if (text !== undefined) node.textContent = text;
  return node;
}

function showTip(text, x, y) {
  tip.textContent = text;
  tip.hidden = false;
  const box = tip.getBoundingClientRect();
  tip.style.left = Math.max(8, Math.min(innerWidth - box.width - 8, x - box.width / 2)) + "px";
  tip.style.top = Math.max(8, y - box.height - 12) + "px";
}

function niceTop(max) {
  if (max <= 4) return 4;
  const step = Math.pow(10, Math.floor(Math.log10(max)));
  return [1, 2, 4, 6, 8, 10].map((n) => n * step).find((n) => n >= max);
}

function columns(host, value, unit) {
  const width = host.clientWidth, height = 170, left = 44, bottom = 24, top = 8;
  const plot = height - bottom - top, band = (width - left) / stats.days.length;
  const max = niceTop(Math.max(...stats.days.map(value)));
  const y = (n) => top + plot * (1 - n / max);
  const root = svg("svg", { viewBox: "0 0 " + width + " " + height, height, role: "group", "aria-label": unit[1] + " per day, last 30 days" });
  for (const tick of [0, max / 2, max]) {
    root.append(svg("line", { class: "grid", x1: left, x2: width, y1: y(tick), y2: y(tick) }));
    root.append(svg("text", { x: left - 8, y: y(tick) + 4, "text-anchor": "end" }, format(tick)));
  }
  stats.days.forEach((day, i) => {
    const n = value(day), x = left + band * i, w = Math.min(24, band - 2), h = plot * n / max, r = Math.min(4, w / 2, h);
    const label = format(n) + " " + (n === 1 ? unit[0] : unit[1]).toLowerCase() + ", " + date(day.day);
    const group = svg("g", { tabindex: 0, role: "img", "aria-label": label });
    group.append(svg("rect", { class: "hit", x, y: top, width: band, height: plot }));
    if (n > 0) {
      const a = x + (band - w) / 2, base = top + plot, peak = base - h;
      group.append(svg("path", { d: "M" + a + " " + base + "V" + (peak + r) + "q0 " + -r + " " + r + " " + -r + "h" + (w - 2 * r) + "q" + r + " 0 " + r + " " + r + "V" + base + "Z" }));
    }
    const show = () => { const box = group.getBoundingClientRect(); showTip(label, box.x + box.width / 2, box.y + top + plot - h); };
    group.addEventListener("pointerenter", show);
    group.addEventListener("focus", show);
    group.addEventListener("pointerleave", () => { tip.hidden = true; });
    group.addEventListener("blur", () => { tip.hidden = true; });
    root.append(group);
  });
  const last = stats.days.length - 1;
  for (const [i, anchor] of [[0, "start"], [Math.round(last / 2), "middle"], [last, "end"]]) {
    const x = i === 0 ? left : i === last ? width : left + band * (i + 0.5);
    root.append(svg("text", { x, y: height - 4, "text-anchor": anchor }, date(stats.days[i].day)));
  }
  host.replaceChildren(root);
}

function draw() {
  tip.hidden = true;
  columns($("activity"), (day) => metric === "all" ? total(day) : day.counts[metric] || 0, metric === "all" ? ["capture", "captures"] : [names[metric].slice(0, -1), names[metric]]);
  columns($("active"), (day) => day.people, ["person", "people"]);
}

$("total").textContent = format(stats.total);
$("since").textContent = stats.since ? "captures with Navi since " + date(stats.since, { year: "numeric" }) : "captures so far";
for (const [label, n] of [["Active today", stats.people.today], ["Active in 7 days", stats.people.week], ["Active in 30 days", stats.people.month], ["All installs", stats.people.allTime]]) {
  $("people").append(el("div", {}, el("dt", { textContent: label }), el("dd", { textContent: format(n) })));
}
for (const key of ["all", ...features]) {
  const button = el("button", { type: "button", textContent: key === "all" ? "All" : names[key] });
  button.setAttribute("aria-pressed", key === metric);
  button.addEventListener("click", () => {
    metric = key;
    for (const other of $("filters").children) other.setAttribute("aria-pressed", other === button);
    draw();
  });
  $("filters").append(button);
}
const ranked = [...features].sort((a, b) => stats.totals[b] - stats.totals[a]);
for (const key of ranked) {
  const bar = el("span", { className: "bar", hidden: stats.totals[key] === 0 });
  bar.style.width = 100 * stats.totals[key] / Math.max(1, stats.totals[ranked[0]]) + "%";
  $("features").append(el("div", {}, el("span", { textContent: names[key] }), el("span", { className: "number", textContent: format(stats.totals[key]) }), bar));
}
for (const [key, label] of [["all", "Busiest day"], ["people", "Most people in a day"], ["screenshot", "Most screenshots in a day"], ["dictation", "Most dictations in a day"], ["clip", "Most clips in a day"]]) {
  const record = stats.records[key];
  $("records").append(el("div", {}, el("span", { textContent: label }), el("span", { className: "number", textContent: record ? format(record.value) : "0" }), el("span", { className: "when", textContent: record ? date(record.day, { year: "numeric" }) : "Not set yet" })));
}
$("head").append(...["Day", "Active people", ...features.map((key) => names[key])].map((text) => el("th", { scope: "col", textContent: text })));
for (const day of [...stats.days].reverse()) {
  $("body").append(el("tr", {}, ...[date(day.day), format(day.people), ...features.map((key) => format(day.counts[key] || 0))].map((text) => el("td", { textContent: text }))));
}
new ResizeObserver(draw).observe($("activity"));
`;

export function renderPage(stats) {
  const data = JSON.stringify(stats).replaceAll("<", "\\u003c");
  return `<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>Navi stats</title>
<meta name="description" content="How much Navi gets used, added up across everyone.">
<style>${style}</style>
</head>
<body>
<main>
<header><h1>Navi stats</h1><a href="https://github.com/donovanhiland/navi">Get Navi</a></header>
<div class="hero"><strong id="total"></strong><span class="dim" id="since"></span></div>
<dl class="people" id="people"></dl>
<section><h2>Daily activity</h2><div class="filters" id="filters" role="group" aria-label="Feature"></div><div class="plot" id="activity"></div></section>
<section><h2>Active people per day</h2><div class="plot" id="active" style="margin-top:12px"></div></section>
<div class="pair">
<section><h2>Most used</h2><div class="rows" id="features"></div></section>
<section><h2>High scores</h2><div class="rows records" id="records"></div></section>
</div>
<details><summary>Show the last 30 days as a table</summary><div class="scroll"><table><thead><tr id="head"></tr></thead><tbody id="body"></tbody></table></div></details>
<footer class="dim">Totals across everyone who shares usage. No names, and never what anyone captures, copies, or says. Each install counts as one person.</footer>
</main>
<div id="tip" hidden></div>
<script id="data" type="application/json">${data}</script>
<script>${script}</script>
</body>
</html>
`;
}
