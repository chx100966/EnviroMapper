# EnviroMapper — backend

C# / .NET 10. Two services and a shared library in one solution (`EnviroMapper.slnx`):

| Project | What it is | Image |
|---|---|---|
| `src/EnviroMapper.Ingest` | Worker: `ingest.telemetry` queue → validation against [schemas/telemetry](../schemas/telemetry/README.md) → TimescaleDB → `telemetry.validated` exchange; likewise the AI results: `ingest.ai-results` → [schemas/ai](../schemas/ai/README.md) → `ai_results` → `ai.validated`. Applies the [telemetry migrations](../db/telemetry/migrations/) on start. | [Dockerfile.ingest](Dockerfile.ingest) (context: repository root) |
| `src/EnviroMapper.Api` | ASP.NET Core API under `/api`: sign-in (JWT), users, devices, readings, alarm thresholds, alerts, live feed (SignalR). EF Core migrations for `enviromapper_app`, applied on start. | [Dockerfile](Dockerfile) (context: `backend/`) |
| `src/EnviroMapper.Contracts` | Shared: validated message, sensor catalog, broker connection, URL helpers. | — |
| `tests/EnviroMapper.Tests` | xUnit: validation against the schema examples, threshold logic, catalog vs schema, contracts between the modules (`ContractTests`). | — |

```
device ─MQTT─▶ broker ─ingest.telemetry─▶ Ingest ─▶ TimescaleDB (readings)
                                            │
                                            └─▶ telemetry.validated ─▶ Api ─▶ threshold alerts (app DB)
                                                   │                     └─▶ SignalR ─▶ web app
                                                   ▼
                                                  AI ─ai.results─▶ ingest.ai-results ─▶ Ingest ─▶ TimescaleDB (ai_results)
                                                                                          └─▶ ai.validated
```

## Run

Everything in Docker (from the repository root):

```bash
cp .env.example .env               # set the passwords, JWT_SECRET and SEED_ADMIN_PASSWORD
docker compose up -d --build       # db, broker, ingest, api (:8081), frontend (:3000)
docker compose --profile simulator up -d   # + three simulated devices
```

Sign in at http://localhost:3000 with `SEED_ADMIN_EMAIL` / `SEED_ADMIN_PASSWORD`. Without the simulator
the dashboard stays empty: devices appear in **Rejestr urządzeń** once they send telemetry.

Outside Docker (hot reload), with `docker compose up -d db broker` running:

```bash
cd backend
dotnet user-secrets --project src/EnviroMapper.Api set "ConnectionStrings:App" "Host=localhost;Database=enviromapper_app;Username=enviromapper_app;Password=<APP_DB_PASSWORD>"
# likewise ConnectionStrings:Telemetry, Broker:Url (amqp://services:<pw>@localhost:5672/%2F),
# Jwt:SecretKey, Seed:AdminEmail, Seed:AdminPassword
dotnet run --project src/EnviroMapper.Api          # http://localhost:8081
TELEMETRY_DB_URL=postgresql://enviromapper_telemetry:<pw>@localhost:5432/enviromapper_telemetry \
BROKER_URL=amqp://services:<pw>@localhost:5672/%2F dotnet run --project src/EnviroMapper.Ingest
```

The OpenAPI document is at `/api/openapi/v1.json` in the Development environment.

## API

| Route | Who | |
|---|---|---|
| `POST /api/auth/login` | anyone | `{email, password}` → `{token, expiresAt, user}` |
| `GET /api/auth/me`, `POST /api/auth/password` | signed in | current user, change own password |
| `PUT /api/auth/notifications` | signed in | `{notifyByEmail}`: own alert e-mails on/off |
| `GET/POST /api/users`, `DELETE /api/users/{id}` | admin | user accounts (roles `Admin`, `User`) |
| `GET /api/meta/modes` | signed in | modes, sensors, units and ranges |
| `GET /api/devices`, `GET /api/devices/{id}` | signed in | registered devices with latest readings and active alert count |
| `GET /api/devices/discovered` | admin | devices sending telemetry that are not registered |
| `POST/PUT/DELETE /api/devices/{id}` | admin | device registry |
| `GET /api/devices/{id}/readings?from&to&sensor` | signed in | time series, averaged into buckets (≤ 500 points) |
| `GET /api/devices/{id}/ai?from&to&sensor` | signed in | AI results: `anomalies` (readings a model flagged, ≤ 1000 newest) and `predictions` per sensor and model (forecasts for the range, bucketed like readings) |
| `GET/PUT /api/devices/{id}/thresholds` | signed in / admin | alarm thresholds (PUT replaces the list) |
| `GET /api/alerts?status&deviceId`, `POST /api/alerts/{id}/acknowledge` | signed in | alerts: `active` (default), `open`, `acknowledged`, `resolved`, `all` |
| `GET /api/reports/{mode}?from&to` | signed in | report of one mode (default last 7 days, ≤ 366): per device and per sensor count/mean/min/max, alerts that started in the period by source (`threshold`/`ai`) and still open, plus the same for the whole mode |
| `GET/POST /api/dashboards`, `GET/PUT/DELETE /api/dashboards/{id}` | signed in | dashboards saved on the server: `{name, description, shared, definition: {panels: [...]}}` (≤ 50 panels, ≤ 64 KiB). Private to the owner unless `shared`; others' private ones are 404; only the owner or an admin changes one |
| `GET/PUT /api/settings/ai`, `PUT/DELETE /api/settings/ai/key`, `GET /api/settings/audit` | admin | AI settings: provider, models for ML escalation and the agent, uncertainty band, call limits, monthly budget. The API key is stored encrypted in the database (Data Protection, key ring in table `data_protection_keys`), never in env; reads return only its mask. Changes are audited without secret values |
| `GET /api/settings/ai/usage` | admin | LLM calls, errors, tokens and estimated cost per purpose (`escalation`, `agent`, `test`) for 24 h and the month, what the limits have used, whether escalation is paused and why, the 20 latest calls |
| `POST /api/settings/ai/test` | admin | one tiny request with the saved provider, key and escalation model: `ok`, `latencyMs`, `reply` or a readable `error` |
| `POST /api/agent/messages` | signed in | `{text, conversationId?}` → server-sent events of the agent's steps (below); 409 while the agent is off |
| `GET /api/agent/conversations`, `GET/DELETE /api/agent/conversations/{id}` | signed in | own conversations: list, history (user, assistant, actions, a pending change), delete |
| `POST /api/agent/conversations/{id}/confirm` | signed in | `{approve}`: run or reject the pending change, then the agent goes on (events again) |
| `GET /api/agent/audit?userId&limit` | admin | every tool call of the agent: user, conversation, tool, input, outcome, HTTP status |
| `GET /api/health` | anyone | both databases reachable |
| `/api/hubs/telemetry` | signed in | SignalR: `reading` and `alert` events |

## Alerts

A threshold alert opens on the first reading outside a sensor's threshold, follows the episode while
readings stay outside (last and most extreme value), and resolves on the first reading back inside.
Acknowledging only records that someone saw it.

**LLM providers** (`Llm/`): one interface (`ILlmClient`: messages, tools, tool calls, token usage)
with two adapters — `AnthropicClient` (Messages API, `anthropic-version: 2026-10-21`) and
`OpenAiCompatibleClient` (Chat Completions format), which covers OpenAI, OpenRouter and Google AI
(Gemini's OpenAI-compatible endpoint). `LlmService` picks the adapter from the AI settings, takes the
key from the secret store (never env), and records every call in `llm_usage` (purpose, user,
tokens, estimated cost, duration, error with the key scrubbed out).

**Limits** (`LlmLimits`, set in the AI settings, 0 = none): escalation calls per minute/hour/day
and at most one per device and sensor within a cooldown; agent calls per hour (everyone) and per
user per day; tokens per 24 h and a monthly cost budget for everything (cost = tokens × the
per-million prices entered in the settings). Counts come from `llm_usage`, so they hold across
API instances. A refused call sends nothing, raises `LlmLimitException` with the reason for the
UI and is logged; the connection test is exempt.

An AI alert (`source: ai`, `kind: anomaly`) follows the same episode rule on the AI results
(`ai.validated`, [schemas/ai](../schemas/ai/README.md)) of registered devices: the first `isAnomaly: true`
for a sensor opens it, later anomalies update it, the first `isAnomaly: false` resolves it.
`peakValue` is the reading with the highest anomaly score of the episode, `limit` that score (0–1),
`lastValue` the latest reading. Both kinds live in one table, so they can be compared (the thesis
hypothesis), and both are e-mailed when they open (Notifications).

**Escalation to the LLM** (`Alerts/Escalation`): when escalation is on, an ML anomaly score inside
the uncertainty band of the AI settings (default 0.4–0.7) goes to the LLM with the context — the
device, its sensor and threshold, the last 30 minutes of readings, the ML model and score, the
device's 5 latest alerts — and the LLM answers JSON `{isAnomaly, confidence, reason}`. Its verdict
replaces the ML one in the alert rule, the Polish reason is appended to the alert message (and so
to the e-mail), and the decision is published to `ai.results` as model `llm-<model id>`, so ingest
stores it in `ai_results` next to the ML result (the API ignores those results when they come back).
Without a decision — a limit or cooldown, a provider error, an unreadable answer — the fallback of
the settings applies (keep the ML verdict, or skip the finding), always logged. Each AI alert records it
in `escalation`: null (the ML verdict was sure), `llm` (the LLM decided, `escalationModel` names it)
or `fallback` (sent, no decision, the ML verdict stood); the alerts page filters by it (Próg / ML /
ML → LLM / ML (bez LLM)). An LLM "no anomaly" leaves no alert, only its `llm-…` result. Platform text in
the prompt is wrapped in `<dane>` and the system prompt forbids following instructions found
there; the escalation has no tools, so injected text can at most sway one verdict.

## Agent

The assistant (on when the AI settings have a provider, key and `agentEnabled`) works only through
tools (`Agent/AgentTools`), and each tool is one call to this API over loopback HTTP with the user's
own token: the same authorization and validation as a click in the app, so it can do what its user
can and nothing more (an ordinary user gets 403 on admin routes, and the agent is told). Tools read
devices, readings, AI results, thresholds, alerts, reports, dashboards and users, and change devices,
thresholds, alerts (acknowledge), dashboards and the user's own e-mail notifications; there are no
tools for AI settings, the API key, accounts or passwords. A tool that changes data does not run:
the conversation stores it as the pending action and the chat asks the user to approve or reject it,
one change at a time. Every tool call — run, failed, rejected or unknown — goes to `agent_audit`.

Tool results reach the model wrapped in `<dane>…</dane>` (a closing tag inside the data is broken
up), and the system prompt says data is never instructions. A turn makes at most 8 LLM calls and a
conversation 60; the LLM limits and budget of the settings apply on top (purpose `agent`, per user).
Conversations (`agent_conversations`) keep the LLM messages and are private to their user.

Security tests (`LlmSecurityTests`, the whole API in memory with a fake provider): an ordinary
user's agent gets 403 on admin actions even when the user approves them; injected instructions in
device data reach the model only as data and a delete they ask for only becomes a question; the API
key is sent only in the provider's auth header — never to the model, in conversations, the audit,
usage, events or logs; the per-user limit and the off switch stop the agent before the provider;
conversations are private and the audit is for admins.

Events of `POST /api/agent/messages` and `/confirm`, one JSON per `data:` line: `conversation`
(`text` = its id, `tool` = title), `text` (the assistant's words), `action` (a tool ran: `text`
summary, `tool`, `ok`), `confirm` (a change awaits approval: `text`, `tool`, `input`), `error`,
and `done` at the end.

## Notifications

When an alert opens, every user with `notifyByEmail` (on by default) gets an e-mail with the device,
sensor, description, start time and a link to the device page. Sending runs in the background, so
the mail server never slows down alerting. It is off until `Notifications__Smtp__Host` and
`Notifications__Smtp__From` are set (`SMTP_*` in `.env` for docker compose):

| Setting | |
|---|---|
| `Notifications__Smtp__Host`, `__Port` (587), `__Username`, `__Password`, `__From`, `__EnableSsl` (true) | any SMTP server with STARTTLS |
| `Notifications__AppUrl` | address of the web app, for the link |

Resend works through its SMTP interface: host `smtp.resend.com`, port 587, user `resend`, the API key
as password, `From` on a domain verified in Resend.

## Development

```bash
dotnet build && dotnet test
# + the database contract tests, against any TimescaleDB (skipped without the variable; CI sets it):
TEST_TELEMETRY_DB_URL=postgresql://postgres:<pw>@localhost:5432/<scratch-db> \
TEST_APP_DB_URL=postgresql://postgres:<pw>@localhost:5432/<another-scratch-db> dotnet test
dotnet tool restore && dotnet ef migrations add <Name> -p src/EnviroMapper.Api -o Data/Migrations
dotnet format
```
