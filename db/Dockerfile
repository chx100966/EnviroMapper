# PostgreSQL 17 + TimescaleDB with the EnviroMapper init script built in. The same image runs locally
# (docker-compose.yml) and in AWS (ECS). The script runs once, when the data directory is empty -
# see db/README.md.
FROM timescale/timescaledb:2.31.0-pg17

COPY init/01-init.sh /docker-entrypoint-initdb.d/01-init.sh
