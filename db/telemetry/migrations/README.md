# Telemetry database migrations

Plain SQL files for `enviromapper_telemetry`, applied in name order by the ingest service when it
starts (`backend/src/EnviroMapper.Ingest/TelemetryMigrator.cs`). Each file runs once, in its own
transaction, and is recorded in the `schema_migrations` table.

- Name new files `NNNN_description.sql`, with the next number.
- Never change a file that has been applied anywhere: add a new one instead.
- The files are built into the ingest image, so a new migration ships with the next ingest release.
