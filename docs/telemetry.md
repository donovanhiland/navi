# Usage sharing

Navi can tell the team how much each feature is used, not who uses it. Each install counts how
often each feature runs, keeps the counts on the device, and sends them once an hour (at most) to a
small Cloudflare Worker (`telemetry/`). Navi shows only totals for everyone together: ⌥ in the Navi
menu turns Settings… into Usage… on the Mac, and a right-click on Settings in the Windows tray menu
opens them.

## What is sent

Only counts and versions. Never a name, clipboard text, images, recordings, dictated words, file names,
app names, or paths.

| Field | Example | Notes |
|---|---|---|
| `install` | `6F1C…` | A random UUID made on first launch, tied to nothing else. It stops double counting and lets turning sharing off delete the data. Never shown to anyone. |
| `platform` | `mac` | `mac` or `windows` |
| `channel` | `release` | `release` or `dev` (Navi Dev) |
| `version` | `0.2.12` | Navi's version |
| `os` | `26.1` | macOS or Windows version |
| `days` | see below | The last 7 days that have counts |

Each day is `{ "day": "2026-12-15", "counts": { "launch": 1, "screenshot": 4 } }`, with the day in
the user's own time zone. Counts are the totals for that day so far, so sending a day again is
safe: the server keeps the larger number.

## Events

| Event | When |
|---|---|
| `launch` | Navi starts |
| `clip` | A text copy lands in the history |
| `image` | A copied image lands in the history |
| `file` | A copied file lands in the history |
| `screenshot` | Any screenshot, scrolling shot, or markup copy |
| `recording` | A video or GIF |
| `dictation` | A talk to type dictation |

Event names are lowercase letters, digits, `.`, `_`, and `-`, at most 40 characters. A client may
add new ones; the server takes any name that fits.

## Turning it off

The first launch asks. Settings, About has "Share Usage". Turning it off stops sending and asks the server to delete that install's data
(`POST /v1/forget`).

## Endpoints

- `POST /v1/report`: the report above. 204 on success, 400 for a bad report. Older versions
  also send a `name`; the server drops it.
- `POST /v1/forget`: `{ "install": "<uuid>" }`. Deletes the install and its counts.
- `GET /v1/usage`: the last 30 days, added up across all installs:
  `{ "generatedAt", "activeWeek", "activeMonth", "counts": { "screenshot": 40 }, "people": [] }`.
  `activeWeek` and `activeMonth` are how many installs were active. `people` is always empty; older
  Mac versions need the field.

- `GET /`: the public stats page: all-time total, active people, daily charts, most used features,
  and high scores. High scores are the best day for everyone together, never one person's.
- `GET /v1/stats`: the numbers behind that page. Only the capture events above are counted; `launch`
  and unknown event names are left out.

`shared-fixtures/telemetry/report.json` is a report both apps' tests and the Worker's tests read.

