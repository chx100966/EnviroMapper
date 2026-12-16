# EnviroMapper — message broker

One RabbitMQ 4.3 container ([Dockerfile](Dockerfile)) does two jobs:

- **device gateway** (what IoT Hub did): devices and the simulator publish telemetry over **MQTT**;
- **queues** between the services: the ingest, AI and alerting services read and write durable
  **AMQP** queues.

The same image runs locally ([docker-compose.yml](../docker-compose.yml)) and in AWS
([infra/terraform](../infra/terraform/README.md)).

## Ports

| Port | Protocol | Locally | In AWS |
|---|---|---|---|
| 1883 | MQTT | `localhost:1883` | only from `mqtt_allowed_cidrs` (no TLS) |
| 8082 | MQTT over WebSocket, path `/mqtt` | `ws://localhost:8082/mqtt` | `wss://<CloudFront domain>/mqtt` |
| 5672 | AMQP | `localhost:5672` | `127.0.0.1:5672` for the services on the instance |
| 15672 | management UI and HTTP API | http://localhost:15672 | Session Manager tunnel (infra README) |

## Users

The image creates them on every start from [definitions.template.json](definitions.template.json),
with passwords from environment variables (`.env` locally, SSM Parameter Store in AWS). RabbitMQ's
default `guest` user doesn't exist and anonymous logins are off.

| User | Password variable | For | Can |
|---|---|---|---|
| `admin` | `BROKER_ADMIN_PASSWORD` | people: management UI | everything |
| `services` | `BROKER_SERVICES_PASSWORD` | backend services over AMQP | everything in vhost `/` |
| `device` | `BROKER_DEVICE_PASSWORD` | devices and the simulator over MQTT | publish to **its own** telemetry topic, subscribe to its own commands topic |

The device restriction is a topic permission on `amq.topic`: write
`^enviromapper\.telemetry\.[a-z]+\.{client_id}$`, where RabbitMQ fills in the MQTT client ID. A device
connected as `sim-weather-01` can publish to `enviromapper/telemetry/weather/sim-weather-01` and
nothing else — the same isolation IoT Hub gave per device, even though all devices share one user
for now. Passwords may only contain letters, digits and `. _ ~ -`, so they work unescaped in URLs.

## Topology

```
device ──MQTT──▶ enviromapper/telemetry/<mode>/<deviceId>
                    │  (the MQTT plugin publishes to amq.topic; "/" becomes ".")
                    ▼
amq.topic ──enviromapper.telemetry.#──▶ ingest.telemetry  (queue, durable)  ──▶ ingest service
                                              │ rejected messages
                                              ▼
                                        dead-letter (exchange) ──▶ dead-letter (queue)

ingest service ──stored, valid messages──▶ telemetry.validated (topic exchange, key <mode>.<deviceId>)
                                              ├──▶ API (own exclusive queue): live feed + threshold alerts
                                              └──▶ AI service: bind a durable queue of its own

AI service ──results──▶ ai.results (topic exchange, key <mode>.<deviceId>)
                              └──#──▶ ingest.ai-results (queue, durable, rejects to dead-letter) ──▶ ingest service
ingest service ──stored, valid results──▶ ai.validated (topic exchange, key <mode>.<deviceId>) ──▶ API
```

- `ingest.telemetry` collects every telemetry message even while the ingest service is down, so
  nothing a device sends is lost (with plain MQTT, a message nobody subscribes to is dropped).
- A consumer that can't process a message (fails the [telemetry schema](../schemas/telemetry/README.md))
  rejects it without requeueing (`basic.reject`/`nack`, `requeue=false`); it lands in `dead-letter`
  for inspection.
- `telemetry.validated` carries only what passed validation and was stored (JSON of
  `ValidatedTelemetry` in `backend/src/EnviroMapper.Contracts`), so later consumers never see raw
  device input. A duplicate (same device, sensor and timestamp) is not published again.
- AI results follow the same path: the AI service publishes [schemas/ai](../schemas/ai/README.md)
  messages to `ai.results`; ingest validates and stores them (`ai_results` table) and republishes
  them to `ai.validated` (JSON of `ValidatedAiResult`).
- Routing keys keep the topic levels: `enviromapper.telemetry.weather.sim-weather-01`. Bind your own
  queue with `enviromapper.telemetry.weather.*` to get one mode only.

## Using it from a service

```text
.NET (RabbitMQ.Client):  new ConnectionFactory { Uri = new Uri(config["Broker:Url"]) }
Python (aio-pika):       await aio_pika.connect_robust(os.environ["BROKER_URL"])
URL locally:             amqp://services:<BROKER_SERVICES_PASSWORD>@localhost:5672/%2F
```

In AWS the services get the URL ready-made (`Broker__Url` / `BROKER_URL`, see the infra README).

## Changing the topology or users

Edit [definitions.template.json](definitions.template.json) and rebuild the image
(`docker compose up -d --build broker` locally, push and redeploy in AWS). Definitions are imported
on every start: new queues, bindings and users are added, existing ones updated, nothing is deleted
— remove obsolete objects in the management UI.

A new user with its own password needs a placeholder in the template, the variable in
[docker-entrypoint.sh](docker-entrypoint.sh) and `docker-compose.yml`, and an SSM parameter plus the
secret mapping for the `broker` service in `infra/terraform` (`secrets.tf`, `services.tf`).

## Watching messages

- Management UI → **Queues** → `ingest.telemetry` → **Get messages** (without acknowledging them,
  to leave them in the queue).
- Or count them from the command line:

  ```bash
  docker compose exec broker rabbitmqctl list_queues name messages consumers
  ```

## Reset

```bash
docker compose down broker && docker volume rm enviromapper_brokerdata && docker compose up -d broker
```
