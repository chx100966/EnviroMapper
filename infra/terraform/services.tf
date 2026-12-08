# What runs on the container host: one ECS service (one container) per component. Every image is
# built from this repository and pushed to its ECR repository (ecs.tf); see README.md for the
# contract each image has to follow (ports, environment variables).
#
# All tasks use host networking - on a single instance that is the simplest way for the services to
# reach each other: Postgres is 127.0.0.1:5432 and the broker 127.0.0.1:5672 for everyone.

locals {
  # Ports CloudFront forwards to. They must stay one contiguous range (network.tf).
  web_ports = {
    frontend = 8080
    api      = 8081
    broker   = 8082 # MQTT over WebSocket, path /mqtt (broker/rabbitmq.conf)
  }

  services = {
    # PostgreSQL 17 + TimescaleDB with db/init/01-init.sh (db/Dockerfile).
    db = {
      memory = 768
      ports  = [5432]
      environment = {
        POSTGRES_USER         = "postgres"
        TIMESCALEDB_TELEMETRY = "off"
        # timescaledb-tune sizes shared_buffers and friends from this, not from the whole instance.
        TS_TUNE_MEMORY = "768MB"
      }
      secrets = {
        POSTGRES_PASSWORD     = "db/postgres-password"
        APP_DB_PASSWORD       = "db/app-password"
        TELEMETRY_DB_PASSWORD = "db/telemetry-password"
      }
      volumes = {
        pgdata = { host_path = "/data/postgres", container_path = "/var/lib/postgresql/data" }
      }
      health_check = "pg_isready -h 127.0.0.1 -U postgres -d postgres"
      stop_timeout = 120
    }

    # RabbitMQ: MQTT for devices, AMQP queues for the services (broker/).
    broker = {
      memory = 512
      ports  = [1883, 5672, local.web_ports.broker, 15672]
      secrets = {
        BROKER_ADMIN_PASSWORD    = "broker/admin-password"
        BROKER_SERVICES_PASSWORD = "broker/services-password"
        BROKER_DEVICE_PASSWORD   = "broker/device-password"
      }
      volumes = {
        brokerdata = { host_path = "/data/rabbitmq", container_path = "/var/lib/rabbitmq" }
      }
      health_check = "rabbitmq-diagnostics -q check_port_connectivity"
      stop_timeout = 60
    }

    # ASP.NET Core API, served under /api/* by CloudFront.
    api = {
      memory = 384
      ports  = [local.web_ports.api]
      environment = {
        ASPNETCORE_HTTP_PORTS = tostring(local.web_ports.api)
        # CloudFront is in front: take the scheme and client IP from X-Forwarded-* headers.
        ASPNETCORE_FORWARDEDHEADERS_ENABLED = "true"
        # First administrator, created on the first start (password: SSM api/admin-password).
        Seed__AdminEmail = var.admin_email
      }
      secrets = {
        ConnectionStrings__App       = "connections/app-db"
        ConnectionStrings__Telemetry = "connections/telemetry-db"
        Broker__Url                  = "connections/broker-url"
        Jwt__SecretKey               = "api/jwt-signing-key"
        Seed__AdminPassword          = "api/admin-password"
      }
    }

    # Telemetry ingest: ingest.telemetry queue -> validation -> TimescaleDB (backend/Dockerfile.ingest).
    ingest = {
      memory = 256
      secrets = {
        TELEMETRY_DB_URL = "connections/telemetry-db-url"
        BROKER_URL       = "connections/broker-url"
      }
    }

    # AI models (Python). Internal HTTP API on 8090 for the backend, not exposed through CloudFront.
    ai = {
      memory = 1024
      ports  = [8090]
      environment = {
        PORT          = "8090"
        MODELS_BUCKET = aws_s3_bucket.models.bucket
        AWS_REGION    = var.region
      }
      secrets = {
        TELEMETRY_DB_URL = "connections/telemetry-db-url"
        BROKER_URL       = "connections/broker-url"
      }
    }

    # React SPA behind a static web server (e.g. nginx-unprivileged) listening on 8080.
    frontend = {
      memory = 64
      ports  = [local.web_ports.frontend]
    }
  }

  service_names = toset(keys(local.services))

  container_definitions = {
    for name, service in local.services : name => [merge(
      {
        name      = name
        image     = "${aws_ecr_repository.service[name].repository_url}:${var.image_tag}"
        essential = true
        # Soft limit: what ECS reserves when placing the task; a container may use more while the
        # instance has memory to spare.
        memoryReservation = service.memory
        cpu               = 0
        portMappings = [
          for port in try(service.ports, []) : { containerPort = port, hostPort = port, protocol = "tcp" }
        ]
        environment = [
          for key, value in try(service.environment, {}) : { name = key, value = value }
        ]
        # Injected by ECS from SSM Parameter Store at start - never part of the task definition.
        secrets = [
          for key, parameter in try(service.secrets, {}) : { name = key, valueFrom = aws_ssm_parameter.secret[parameter].arn }
        ]
        mountPoints = [
          for volume, mount in try(service.volumes, {}) : { sourceVolume = volume, containerPath = mount.container_path, readOnly = false }
        ]
        volumesFrom = []
        stopTimeout = try(service.stop_timeout, 30)
        logConfiguration = {
          logDriver = "awslogs"
          options = {
            awslogs-group         = aws_cloudwatch_log_group.service[name].name
            awslogs-region        = var.region
            awslogs-stream-prefix = name
          }
        }
      },
      {
        for check in compact([try(service.health_check, "")]) : "healthCheck" => {
          command     = ["CMD-SHELL", check]
          interval    = 15
          timeout     = 10
          retries     = 5
          startPeriod = 60
        }
      },
    )]
  }
}
