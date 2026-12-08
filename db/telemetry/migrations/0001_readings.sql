-- Sensor readings: one row per sensor value (a device message with three readings gives three rows).
-- The narrow layout keeps every mode in one table and makes per-sensor queries and time_bucket
-- aggregates simple. Written by the ingest service, read by the API and the AI service.
CREATE TABLE readings (
    time        timestamptz      NOT NULL,  -- when the device took the reading (message timestamp)
    device_id   text             NOT NULL,
    mode        text             NOT NULL,
    sensor      text             NOT NULL,
    value       double precision NOT NULL,
    message_id  uuid             NOT NULL,
    received_at timestamptz      NOT NULL DEFAULT now()
);

SELECT create_hypertable('readings', by_range('time', INTERVAL '1 day'));

-- Also the duplicate filter: a resent message (QoS 1, same timestamp) adds nothing
-- (INSERT ... ON CONFLICT DO NOTHING in the ingest service).
CREATE UNIQUE INDEX readings_device_sensor_time ON readings (device_id, sensor, time DESC);
