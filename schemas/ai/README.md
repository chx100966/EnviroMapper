# AI result message format — version 1

The AI service (`ai/`) reads validated readings from the `telemetry.validated` exchange, runs its
models and publishes what they found as JSON described by [v1.schema.json](v1.schema.json)
(JSON Schema 2020-12). [examples/](examples/) has an anomaly and a forecast message.

```json
{
  "schemaVersion": 1,
  "messageId": "3a1b2c3d-4e5f-4a6b-8c7d-9e0f1a2b3c4d",
  "deviceId": "sim-industry-01",
  "mode": "industry",
  "timestamp": "2026-11-06T20:15:30.456Z",
  "model": "industry-anomaly@1",
  "results": [
    { "sensor": "vibration", "kind": "anomaly", "score": 0.93, "isAnomaly": true },
    { "sensor": "temperature", "kind": "prediction", "value": 71.2, "targetTime": "2026-11-06T21:15:30.456Z" }
  ]
}
```

| Field | Rules |
|---|---|
| `messageId` | Random lowercase UUID of this result message. |
| `deviceId`, `mode` | Of the evaluated telemetry message. |
| `timestamp` | `timestamp` of the evaluated telemetry message (not when the model ran). |
| `model` | Model name and version, `a-z 0-9 . _ @ -`, e.g. `industry-anomaly@1`. |
| `results[]` | One entry per sensor and kind; `sensor` must be a sensor of `mode` ([telemetry schema](../telemetry/README.md)). |
| — `kind: "anomaly"` | `score` 0–1 and `isAnomaly` (the model's verdict). |
| — `kind: "prediction"` | `value` (sensor unit) forecast for `targetTime`. |

## Publishing

AMQP, user `services`: exchange `ai.results` (topic), routing key `<mode>.<deviceId>`, content type
`application/json`, persistent. The ingest service validates the message (schema, sensors of the
mode), stores it in the `ai_results` table of the telemetry database
([migration 0002](../../db/telemetry/migrations/0002_ai_results.sql)) and republishes it to the
`ai.validated` exchange for the API. An invalid message goes to the `dead-letter` queue. The same
reading evaluated again by the same model (same device, sensor, model, kind and timestamp) is
stored once.
