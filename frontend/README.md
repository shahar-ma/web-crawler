# UrlCrawler frontend

Responsive React + TypeScript dashboard built with Vite. It submits and monitors UrlCrawler crawl jobs, displays discovered pages and domain-link ratios, and fetches page links on demand. The UI communicates with the ASP.NET Core API; crawl execution and persistence are handled by the backend worker, SQL Server, and RabbitMQ.

## Structure

- `src/api/` - typed API client (`client.ts`, including 429 and abort handling) and shared types.
- `src/hooks/useCrawlDashboard.ts` - state and polling: requests are aborted when the selection changes, polling is fast (2 s) only while a job is queued or running, otherwise slow (8 s), and a failing API backs off (5 s).
- `src/components/` - presentational components (layout, overview/form, job details, status badge, icons).
- `scripts/check-tsdoc.mjs` - fails the lint when an exported declaration under `src/` has no TSDoc comment (oxlint validates comment quality; this checks presence).
- `src/a11y.css` - focus rings, an 11 px text floor, contrast fixes and reduced-motion support layered on `App.css`.

## Run locally (PowerShell)

Requires Node 26 (see `.nvmrc` and the `engines` field in `package.json`, matching CI and the production Dockerfile).

```powershell
npm.cmd ci
npm.cmd run dev
```

The Vite development server proxies `/api`, `/health` and `/swagger` to `http://localhost:5080`; run the API and worker with SQL Server and RabbitMQ. To launch the full stack, use `docker compose up --build` from the repository root. The production image is `nginxinc/nginx-unprivileged` (non-root, port 8080) with a content-security policy for the SPA.

## Verify

```powershell
npm.cmd run lint
npm.cmd run build
```

`npm run lint` runs oxlint (including its jsdoc quality rules) plus the TSDoc presence check. There is no unit-test or coverage runner yet. To add one: `npm.cmd install -D vitest jsdom @testing-library/react @testing-library/user-event msw`, then test `src/api/client.ts` (429/validation handling), `src/format.ts`, and the polling hook with fake timers.
