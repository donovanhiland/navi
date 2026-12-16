# Navi usage server

A Cloudflare Worker with a D1 database. It takes usage reports from Navi for Mac and Windows and
serves everyone's last 30 days. The protocol is in [`docs/telemetry.md`](../docs/telemetry.md).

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
public: anyone could post a fake install. Delete one with
`npx wrangler d1 execute navi-telemetry --remote --command "DELETE FROM installs WHERE name = '…'"`.
