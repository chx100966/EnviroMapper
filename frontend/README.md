# EnviroMapper — web app

React 19 + TypeScript (Vite), TanStack Query, React Router, Recharts, SignalR for the live feed.
The UI is in Polish. Type: Atkinson Hyperlegible Next (self-hosted via Fontsource, no font CDN).
`Ctrl K` (`⌘K`) opens quick jump to any page or device; on phones the menu is a drawer. The app calls the API at `/api` on its own origin: in development Vite forwards
`/api` to the API (vite.config.ts), in the container nginx does (nginx.conf.template), in AWS
CloudFront does.

## Run in development

```bash
docker compose up -d          # from the repository root: db, broker, api, ingest (+ simulator, see below)
cd frontend
npm install
npm run dev                   # http://localhost:5173, /api -> http://localhost:8081 (API_URL to change)
```

Sign in with `SEED_ADMIN_EMAIL` / `SEED_ADMIN_PASSWORD` from the root `.env`.

## Scripts

| | |
|---|---|
| `npm run dev` | dev server with hot reload |
| `npm run build` | type check + production build into `dist/` |
| `npm run lint` | ESLint |
| `npm run format` / `format:check` | Prettier |

## Structure

```
src/
├── api/        fetch wrapper (token, problem details) and API types
├── auth/       sign-in state (JWT in localStorage)
├── live/       SignalR connection: live readings and alert changes
├── components/ layout, sensor chart, badges, form fields
├── pages/      dashboard, device, alerts, admin (devices, users), account
└── lib/        formatting (pl-PL), shared queries
```

## Image

`docker build -t enviromapper/frontend frontend` — the build served by nginx (unprivileged) on 8080.
`API_UPSTREAM` (default `http://127.0.0.1:8081`) is where nginx forwards `/api`.
