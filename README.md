# EnviroMapper

**Design and implementation of an IoT device management system with an AI-based analytics module**

Engineering Diploma Project — Computer Science, Cloud Developer  
WSB Merito University Chorzów / Katowice

| | |
|---|---|
| **Supervisor** | Dr. Inż. Mariusz Mol |
| **Team** | Bezrąk Patrycja · Grad-Drzewiecki Olaf · Gajowski Rafał |
| **Tech stack** | C# .NET · React · Python · PyTorch · PostgreSQL / TimescaleDB · RabbitMQ / MQTT · Docker · AWS (ECS) |

---

## Overview

EnviroMapper is a scalable IoT system that collects sensor data, analyses it using AI, and supports users in operational decision-making through reports and notifications.

The system supports three operating modes:

| Mode | Description |
|------|-------------|
| **Agriculture** | Soil conditions, humidity, crop temperature monitoring |
| **Industry / UR** | Machine monitoring, anomaly detection, failure prediction |
| **Weather** | Meteorological stations, atmospheric trend analysis |

---

## Architecture

```
EnviroMapper/
├── backend/          # C# .NET 10: API + telemetry ingest (see backend/README.md)
├── frontend/         # React + TypeScript web app (see frontend/README.md)
├── ai/               # Python / PyTorch — AI models, IoT simulators
├── infra/            # AWS (ECS on EC2, CloudFront) — OpenTofu IaC (see infra/terraform/README.md)
├── schemas/          # Shared data contracts, e.g. the telemetry message format (schemas/telemetry/)
├── db/               # PostgreSQL + TimescaleDB image: init script, migrations (see db/README.md)
├── broker/           # RabbitMQ image: MQTT for devices + queues for services (see broker/README.md)
└── docs/             # Documentation, mockups, diagrams
```

Key components — every one a Docker container, the same image locally and in AWS:
- **Message broker (RabbitMQ)** — MQTT for devices / the simulator (replaces IoT Hub) and durable
  queues between the services
- **PostgreSQL + TimescaleDB** — application data and sensor readings
- **Telemetry ingest** — validates device messages and stores them in TimescaleDB
- **Backend API** — sign-in, devices, readings, alarm thresholds and alerts, live feed (SignalR)
- **Frontend** — web app: dashboard, device charts, alerts, administration
- **AI service** — own container once the models arrive

---

## Quick start

### Prerequisites
- .NET 10 SDK
- Node.js 22+
- Python 3.11+
- Docker (local database and broker)
- AWS CLI 2.32+ and OpenTofu 1.11+ (infrastructure only)

The whole system runs locally in Docker — only Docker is needed for that:

```bash
cp .env.example .env                        # set the passwords, JWT_SECRET, SEED_ADMIN_PASSWORD
docker compose up -d --build                # db, broker, ingest, api, analytics, frontend
docker compose --profile simulator up -d    # three simulated devices, with occasional fault spikes
```

Open http://localhost:3000 and sign in with `SEED_ADMIN_EMAIL` / `SEED_ADMIN_PASSWORD`; register the
simulated devices in **Rejestr urządzeń**. The API is on http://localhost:8081/api.

Module details: [backend/README.md](backend/README.md), [frontend/README.md](frontend/README.md),
[ai/README.md](ai/README.md) (simulator, analytics), [db/README.md](db/README.md), [broker/README.md](broker/README.md),
[infra/terraform/README.md](infra/terraform/README.md) (AWS).

---

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for commit conventions, branch strategy, and PR guidelines.

---

## Project phases

- [x] Phase 1 — Analysis & Design
- [x] Phase 2 — Data ingestion (MQTT + Simulator)
- [ ] Phase 3 — AI & Data Analysis
- [ ] Phase 4 — Web Application Development

---

## License

Academic project — all rights reserved by the authors.
