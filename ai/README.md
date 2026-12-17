# EnviroMapper — AI module

This module holds the **IoT device simulator**, the **analytics service** and the **ML models** it
serves (`ml/`: training sets, features, training, the AI-vs-thresholds experiment).

## Simulator

`simulators/` simulates one device per mode — `sim-agriculture-01`, `sim-industry-01`,
`sim-weather-01` — each sending its readings every 15 s as one message in the
[telemetry format](../schemas/telemetry/README.md). Every device opens its own MQTT connection
(client ID = device ID) to the broker and publishes to `enviromapper/telemetry/<mode>/<deviceId>`
with QoS 1.

### Setup

Python 3.11 (what CI uses) or newer.

```bash
cd ai
python3 -m venv .venv && source .venv/bin/activate   # Windows: .venv\Scripts\activate
pip install -r requirements-dev.txt
```

### Connection settings

The broker is the `broker` service (RabbitMQ with MQTT, [broker/README.md](../broker/README.md))
from [docker-compose.yml](../docker-compose.yml):

```bash
docker compose up -d broker   # from the repository root; needs the root .env (cp .env.example .env)
cp ai/.env.example ai/.env    # localhost:1883, user device; set MQTT_PASSWORD = BROKER_DEVICE_PASSWORD
```

`ai/.env` (git-ignored, template in [.env.example](.env.example)) holds `MQTT_HOST`, `MQTT_PORT`,
`MQTT_USERNAME`, `MQTT_PASSWORD` and, if needed, `MQTT_TLS=true`. The broker lets each device
publish only to its own topic, so the device ID has to match the topic — the simulator does that.

To send to the AWS environment, use MQTT over WebSocket through CloudFront:
`MQTT_HOST=<tofu output -raw cloudfront_domain>`, `MQTT_TRANSPORT=websockets`, `MQTT_TLS=true`
(port 443, path `/mqtt`), and the device password from SSM — see
[infra/terraform/README.md](../infra/terraform/README.md#connecting).

### Running

```bash
python -m simulators.run_simulator --dry-run --count 3     # print messages, nothing sent
python -m simulators.run_simulator                         # 3 devices, every 15 s, until Ctrl+C
python -m simulators.run_simulator --mode industry --device-id sim-industry-02 --count 20
```

| Option | Default | |
|---|---|---|
| `--mode` | `all` | `agriculture`, `industry`, `weather`, or `all` (one device each) |
| `--device-id` | `sim-<mode>-01` | device ID (and MQTT client ID); with a single `--mode` |
| `--interval` | `15` | seconds between messages of a device |
| `--count` | until Ctrl+C | messages per device, then exit |
| `--fault-rate` | `0` | chance (0–1) that a reading is a one-off fault spike; compose uses `0.02` |
| `--seed` | random | reproducible readings (and message IDs) |
| `--dry-run` | off | print the messages as JSON lines instead of sending them |
| `--env-file` | `ai/.env` | connection settings; variables already in the environment win |

To watch the messages arrive, open the broker's management UI (http://localhost:15672, user
`admin`): every message lands in the `ingest.telemetry` queue — **Queues** → `ingest.telemetry` →
**Get messages**. See [broker/README.md](../broker/README.md#watching-messages).

### How the readings are generated

Each sensor is a mean-reverting random walk (Ornstein–Uhlenbeck process) around a baseline, with a
daily cycle for air temperature and humidity, clipped to the measuring range from the schema
([sensors.py](simulators/sensors.py)). Consecutive values are correlated like real measurements,
which matters once the data is used to train anomaly detection. With `--fault-rate` a reading now
and then jumps 8 standard deviations up or down (a spike or a dropout) for that one message.

## Analytics service

`analytics/` reads every validated reading from `telemetry.validated` (its own durable queue
`ai.telemetry`) and publishes one [schemas/ai](../schemas/ai/README.md) message per reading to
`ai.results`:

- **trained models** ([models.py](analytics/models.py)), model `<mode>-ml@1`, for every mode with
  a model file in `MODELS_DIR` (default `ai/models`, from `python -m ml.train`; the Docker image
  trains them at build time): per sensor the classifier's anomaly probability as `score`
  (`isAnomaly` from 0.5) and the forecast an hour ahead. Each sensor needs half an hour of
  readings (120) before its first verdict.
- **baseline** `baseline-trend@1` ([detector.py](analytics/detector.py)) for modes without a model:
  - **anomaly** per sensor: how far the reading jumps from the last accepted one, in standard
    deviations of the recent steps (estimated from their median, so a past spike doesn't blunt
    it). 10 or more is an anomaly (score 0.5 there, towards 1 above); the simulator's faults are
    40 or more. The spike stays out of the history; after 3 anomalies in a row the new level is
    accepted.
  - **prediction** per sensor: a linear trend over the last 40 readings, 5 minutes ahead. No
    verdicts for the first 12 readings of a sensor.

The history lives in memory, so a restart warms up again.

```bash
docker compose up -d --build analytics     # with the rest of the stack
BROKER_URL=amqp://services:<BROKER_SERVICES_PASSWORD>@localhost:5672/%2F python -m analytics.service
```

## ML models

`ml/` trains the models with scikit-learn ([requirements-ml.txt](requirements-ml.txt), included in
`requirements-dev.txt`). Each training or experiment run is appended to `ml/runs.jsonl`
(git-ignored) with its parameters, metrics and commit:

```bash
python -m ml.tracking     # the runs so far
```

### Training sets

`python -m ml.dataset` writes one labelled set per mode to `data/processed/<mode>.npz`
(git-ignored, regenerated the same from fixed seeds; training generates it when missing): 21 days
of readings every 15 s from the simulator's sensor models, with four kinds of anomaly injected per
sensor and labelled per reading ([dataset.py](ml/dataset.py)):

| Kind | What happens | Real-world cause |
|---|---|---|
| spike | one reading 3–8 spreads off | glitch |
| drift | ramp to 3–6 spreads off over 30–120 min | calibration loss, clogging |
| stuck | reading frozen for 20–60 min | hung sensor |
| noise | extra noise of 0.5–1.5 spreads for 10–30 min | loose contact, interference |

About 4 episodes per sensor and day, an hour apart at least; ~10 % of the readings are anomalous.
The first 70 % of the time trains, the last 30 % tests (no shuffling: it is a time series).

### Features and exploration

[features.py](ml/features.py) describes each reading by 14 features computed from it and the half
hour before it (120 readings): the value and hour of day, the jump from the previous reading,
distances from the recent mean and trend, recent slopes and spreads, the share of zero steps
(stuck sensor) and the recent step size against the usual one (noise). Training and the analytics
service call the same function, so the model sees identical inputs in both.

`python -m ml.explore` writes [results/eda.md](ml/results/eda.md): signal statistics, anomaly
shares per kind, and the mutual information of each feature with the anomaly label.

### Threshold baseline

What the hypothesis compares the models with: a reading below min or above max is an anomaly,
like the alarm thresholds of the app. `python -m ml.thresholds` fits min/max per sensor as the
percentile pair (p, 100 − p) with the best F1 on the training part (so the baseline is tuned, not
guessed) and scores it on the test part: [results/thresholds.json](ml/results/thresholds.json).

### Training

```bash
python -m ml.train                  # every mode, ~10 s each -> models/<mode>.joblib (git-ignored)
python -m ml.train --mode weather
```

Per sensor, two gradient-boosted tree models:

- **anomaly classifier** (`HistGradientBoostingClassifier`): probability that the reading is
  anomalous (any kind); 0.5 or more is an anomaly. Scored per reading on the test part with
  precision, recall, F1, recall per anomaly kind, ROC AUC, average precision and the confusion
  matrix.
- **forecast** (`HistGradientBoostingRegressor`): the reading an hour ahead (as a change from the current one, trained on the clean signal). Hyperparameters of both are
chosen by grid search with 3 forward-chaining folds (`TimeSeriesSplit`: each fold validates on
data after the data it trained on) over the training part; the best model is scored on the test
part against two baselines: persistence (the reading stays) and the linear trend of the last 10
minutes. MAE and RMSE go to `ml/results/<mode>.json` with the classifier's scores; the forecast beats persistence on
every sensor (weather temperature: MAE 1.32 °C against 1.69 °C), while extending the short trend
an hour ahead is 3–4 times worse than either.

### Experiment: AI vs thresholds

`python -m ml.experiment` (trains first if the models are missing, ~10 s) scores three detectors
on the test part of every set — the tuned thresholds, the untrained `baseline-trend` detector of
the analytics service, and the trained classifiers — per reading (precision, recall, F1, recall
per anomaly kind) and per episode (share of anomaly episodes detected, false alarms per day), adds
the forecast comparison, and writes the tables with the verdict on the hypothesis to
[results/experiment.md](ml/results/experiment.md). Current result: mean F1 0.735 for the models
against 0.281 for thresholds; 93 % of anomaly episodes detected against 65 %.

## Tests

```bash
pytest          # schemas, MQTT settings, CLI, detectors, datasets, features, training, AI pipeline
ruff check .
```

CI runs both on every pull request.
