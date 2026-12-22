# Navi usage server

A Cloudflare Worker with a D1 database. It takes usage reports from Navi for Mac and Windows and
serves the last 30 days added up across all installs. The root URL is a public stats page (`src/page.js`). The protocol is in [`docs/telemetry.md`](../docs/telemetry.md).

```sh
npm test                                              # Node 24; node:sqlite stands in for D1
npx wrangler login
npx wrangler d1 create navi-telemetry                 # once; put the id in wrangler.toml
npx wrangler d1 execute navi-telemetry --remote --file schema.sql
npx wrangler deploy                                   # prints the workers.dev URL
```

The URL goes in `Telemetry.endpoint` (Mac, `Packages/NaviCore`) and `Telemetry.Endpoint`
(Windows, `windows/App`).

Reports are capped (16 KB, 14 days, 32 events a day, 5,000 installs), but the endpoints are
public: anyone could post a fake install. Delete one by its ID from both `counts` and `installs`.

Names are no longer collected. The `name` column stays so old databases keep working; it is always
NULL. To clear names stored before this change:
`npx wrangler d1 execute navi-telemetry --remote --command "UPDATE installs SET name = NULL"`.
