-- Results of the AI models (schemas/ai/v1.schema.json): one row per sensor and kind of one result
-- message. Written by the ingest service, read by the API.
CREATE TABLE ai_results (
    time        timestamptz      NOT NULL,  -- timestamp of the evaluated telemetry message
    device_id   text             NOT NULL,
    mode        text             NOT NULL,
    sensor      text             NOT NULL,
    model       text             NOT NULL,
    kind        text             NOT NULL CHECK (kind IN ('anomaly', 'prediction')),
    score       double precision,           -- anomaly: 0..1
    is_anomaly  boolean,                    -- anomaly: the model's verdict
    predicted   double precision,           -- prediction: forecast value at target_time
    target_time timestamptz,                -- prediction
    message_id  uuid             NOT NULL,
    received_at timestamptz      NOT NULL DEFAULT now(),
    CHECK ((kind = 'anomaly' AND score IS NOT NULL AND is_anomaly IS NOT NULL)
        OR (kind = 'prediction' AND predicted IS NOT NULL AND target_time IS NOT NULL))
);

SELECT create_hypertable('ai_results', by_range('time', INTERVAL '1 day'));

-- Also the duplicate filter (INSERT ... ON CONFLICT DO NOTHING in the ingest service).
CREATE UNIQUE INDEX ai_results_device_sensor_model_kind_time ON ai_results (device_id, sensor, model, kind, time DESC);
