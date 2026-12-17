"""Reads telemetry.validated, publishes the detector's results to ai.results (broker/README.md).

Run: BROKER_URL=amqp://services:<password>@localhost:5672/%2F python -m analytics.service
"""

from __future__ import annotations

import json
import logging
import os

import pika

from analytics.detector import Detector

SOURCE_EXCHANGE = "telemetry.validated"
RESULTS_EXCHANGE = "ai.results"
QUEUE = "ai.telemetry"

log = logging.getLogger("analytics")


def main() -> None:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(message)s")
    detector = Detector()
    connection = pika.BlockingConnection(pika.URLParameters(os.environ["BROKER_URL"]))
    channel = connection.channel()
    # Durable, so readings that arrive while the service restarts are still evaluated.
    channel.queue_declare(queue=QUEUE, durable=True)
    channel.queue_bind(queue=QUEUE, exchange=SOURCE_EXCHANGE, routing_key="#")
    channel.basic_qos(prefetch_count=50)
    properties = pika.BasicProperties(
        content_type="application/json", delivery_mode=pika.DeliveryMode.Persistent
    )

    def on_message(ch, method, _properties, body: bytes) -> None:
        try:
            result = detector.evaluate(json.loads(body))
        except (ValueError, KeyError, TypeError) as error:
            log.warning("Dropping unreadable telemetry: %s", error)
            ch.basic_nack(delivery_tag=method.delivery_tag, requeue=False)
            return
        if result:
            ch.basic_publish(
                RESULTS_EXCHANGE,
                f"{result['mode']}.{result['deviceId']}",
                json.dumps(result, separators=(",", ":")).encode(),
                properties,
            )
            for item in result["results"]:
                if item.get("isAnomaly"):
                    log.info("Anomaly: %s %s", result["deviceId"], item["sensor"])
        ch.basic_ack(delivery_tag=method.delivery_tag)

    channel.basic_consume(QUEUE, on_message)
    log.info("Listening to %s", SOURCE_EXCHANGE)
    try:
        channel.start_consuming()
    except KeyboardInterrupt:
        channel.stop_consuming()
    connection.close()


if __name__ == "__main__":
    main()
