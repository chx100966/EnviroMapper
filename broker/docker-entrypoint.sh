#!/bin/sh
# Renders /etc/rabbitmq/definitions.json (users, permissions, queues) from the BROKER_*_PASSWORD
# environment variables, then hands over to the RabbitMQ image's own entrypoint.
#
# The passwords never end up in the image or in the data volume: the rendered file lives in the
# container's own filesystem and is rewritten on every start, so changing a password in .env (or in
# SSM in AWS) and restarting the container is enough. See broker/README.md.
set -eu

template=/etc/rabbitmq/definitions.template.json
definitions=/etc/rabbitmq/definitions.json

for name in BROKER_ADMIN_PASSWORD BROKER_SERVICES_PASSWORD BROKER_DEVICE_PASSWORD; do
  value=$(printenv "$name" || true)
  if [ -z "$value" ]; then
    echo "enviromapper-entrypoint: $name is not set (see broker/README.md)" >&2
    exit 1
  fi
  # Keeps the value safe inside sed, JSON and amqp:// URLs without any escaping.
  case "$value" in
    *[!A-Za-z0-9._~-]*)
      echo "enviromapper-entrypoint: $name may only contain letters, digits and . _ ~ -" >&2
      exit 1
      ;;
  esac
done

umask 077
sed \
  -e "s/@BROKER_ADMIN_PASSWORD@/$BROKER_ADMIN_PASSWORD/" \
  -e "s/@BROKER_SERVICES_PASSWORD@/$BROKER_SERVICES_PASSWORD/" \
  -e "s/@BROKER_DEVICE_PASSWORD@/$BROKER_DEVICE_PASSWORD/" \
  "$template" > "$definitions"
# The image's entrypoint drops from root to the rabbitmq user, which has to read the file.
if [ "$(id -u)" = 0 ]; then
  chown rabbitmq:rabbitmq "$definitions"
fi

exec docker-entrypoint.sh "$@"
