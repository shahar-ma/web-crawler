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
npm.cmd test
npm.cmd run build
```

`npm run lint` runs oxlint (including its jsdoc quality rules) plus the TSDoc presence check. Unit tests run on Vitest with jsdom and Testing Library (`npm test`, watch mode via `npm run test:watch`); test files sit next to the code they cover (`*.test.ts(x)`) and cover the API client (problem documents, the empty-body 429, abort handling), formatting helpers, the dashboard polling hook with fake timers, and component smoke tests. There is no coverage runner yet.
