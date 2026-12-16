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
| `GET/POST /api/users`, `DELETE /api/users/{id}` | admin | user accounts (roles `Admin`, `User`) |
| `GET /api/meta/modes` | signed in | modes, sensors, units and ranges |
| `GET /api/devices`, `GET /api/devices/{id}` | signed in | registered devices with latest readings and active alert count |
| `GET /api/devices/discovered` | admin | devices sending telemetry that are not registered |
| `POST/PUT/DELETE /api/devices/{id}` | admin | device registry |
| `GET /api/devices/{id}/readings?from&to&sensor` | signed in | time series, averaged into buckets (≤ 500 points) |
| `GET /api/devices/{id}/ai?from&to&sensor` | signed in | AI results: `anomalies` (readings a model flagged, ≤ 1000 newest) and `predictions` per sensor and model (forecasts for the range, bucketed like readings) |
| `GET/PUT /api/devices/{id}/thresholds` | signed in / admin | alarm thresholds (PUT replaces the list) |
| `GET /api/alerts?status&deviceId`, `POST /api/alerts/{id}/acknowledge` | signed in | alerts: `active` (default), `open`, `acknowledged`, `resolved`, `all` |
| `GET /api/health` | anyone | both databases reachable |
| `/api/hubs/telemetry` | signed in | SignalR: `reading` and `alert` events |

## Alerts

A threshold alert opens on the first reading outside a sensor's threshold, follows the episode while
readings stay outside (last and most extreme value), and resolves on the first reading back inside.
Acknowledging only records that someone saw it. `source` is `threshold` today; the AI anomaly detection
will add `ai` alerts to the same table, so both can be compared (the thesis hypothesis).

## Development

```bash
dotnet build && dotnet test
# + the database contract tests, against any TimescaleDB (skipped without the variable; CI sets it):
TEST_TELEMETRY_DB_URL=postgresql://postgres:<pw>@localhost:5432/<scratch-db> dotnet test
dotnet tool restore && dotnet ef migrations add <Name> -p src/EnviroMapper.Api -o Data/Migrations
dotnet format
```
