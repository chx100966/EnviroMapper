# EnviroMapper message broker: RabbitMQ with MQTT for the devices and AMQP queues for the services.
# The same image runs locally (docker-compose.yml) and in AWS (ECS). See broker/README.md.
FROM rabbitmq:4.4.0-management-alpine

# MQTT (1883) and MQTT over WebSocket (8082, path /mqtt) next to AMQP and the management UI.
RUN rabbitmq-plugins enable --offline rabbitmq_mqtt rabbitmq_web_mqtt

# A fixed node name: RabbitMQ keeps its data in a directory named after the node, and the default
# (rabbit@<hostname>) changes with every new container or EC2 instance.
ENV RABBITMQ_NODENAME=rabbit@localhost

COPY rabbitmq.conf /etc/rabbitmq/conf.d/30-enviromapper.conf
COPY definitions.template.json /etc/rabbitmq/definitions.template.json
COPY --chmod=0755 docker-entrypoint.sh /usr/local/bin/enviromapper-entrypoint.sh

EXPOSE 1883 5672 8082 15672

# Renders the definitions from the BROKER_*_PASSWORD variables, then runs the image's own entrypoint.
# Setting ENTRYPOINT clears the base image's CMD, so it is repeated here.
ENTRYPOINT ["enviromapper-entrypoint.sh"]
CMD ["rabbitmq-server"]
