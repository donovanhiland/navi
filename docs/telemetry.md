# Usage sharing

Navi can tell the team who uses it and how much. Each install counts how often each feature runs,
keeps the counts on the device, and sends them once an hour (at most) to a small Cloudflare Worker
(`telemetry/`). Everyone with Navi can see the list: ⌥ in the Navi menu turns Settings… into
Usage… on the Mac, and a right-click on Settings in the Windows tray menu opens it.

## What is sent

Only counts and versions. Never clipboard text, images, recordings, dictated words, file names,
app names, or paths.

| Field | Example | Notes |
|---|---|---|
| `install` | `6F1C…` | A random UUID made on first launch. Never shown to anyone. |
| `name` | `Alex` | What the user typed in the first-launch prompt or Settings. Optional, up to 60 characters. Shown to every Navi user. |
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

The first launch asks (on by default, with an optional name). Settings, About has "Share Usage"
and the name. Turning it off stops sending and asks the server to delete that install's data
(`POST /v1/forget`).

## Endpoints

- `POST /v1/report`: the report above. 204 on success, 400 for a bad report.
- `POST /v1/forget`: `{ "install": "<uuid>" }`. Deletes the install and its counts.
- `GET /v1/usage`: everyone's last 30 days, newest first, without install IDs:
  `{ "generatedAt", "activeWeek", "activeMonth", "people": [{ "name", "platform", "channel",
  "version", "os", "firstSeen", "lastSeen", "activeDays", "counts" }] }`.

`shared-fixtures/telemetry/report.json` is a report both apps' tests and the Worker's tests read.
