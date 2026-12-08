# Every password is generated here and stored in SSM Parameter Store (SecureString, standard tier:
# free). ECS injects them into the containers at start (services.tf); people read them with
# `aws ssm get-parameter --with-decryption` (README.md). They are also in the state, which is why it
# sits in a private, encrypted bucket (bootstrap/).

resource "random_password" "service" {
  for_each = toset([
    "db-postgres",
    "db-app",
    "db-telemetry",
    "broker-admin",
    "broker-services",
    "broker-device",
    "api-jwt",
    "api-admin",
  ])

  length = each.key == "api-jwt" ? 64 : 32
  # Letters and digits only: safe in connection strings, URLs and broker/docker-entrypoint.sh.
  special = false
}

locals {
  password = { for name, generated in random_password.service : name => generated.result }

  # Name under local.ssm_prefix => value.
  ssm_parameters = {
    "db/postgres-password"     = local.password["db-postgres"]
    "db/app-password"          = local.password["db-app"]
    "db/telemetry-password"    = local.password["db-telemetry"]
    "broker/admin-password"    = local.password["broker-admin"]
    "broker/services-password" = local.password["broker-services"]
    "broker/device-password"   = local.password["broker-device"]
    "api/jwt-signing-key"      = local.password["api-jwt"]
    # First administrator of the web app (Seed__AdminPassword); only used while there are no users.
    "api/admin-password" = local.password["api-admin"]

    # Ready-made connection settings, so no service has to assemble them (host networking: all local).
    "connections/app-db"           = "Host=127.0.0.1;Port=5432;Database=enviromapper_app;Username=enviromapper_app;Password=${local.password["db-app"]}"
    "connections/telemetry-db"     = "Host=127.0.0.1;Port=5432;Database=enviromapper_telemetry;Username=enviromapper_telemetry;Password=${local.password["db-telemetry"]}"
    "connections/telemetry-db-url" = "postgresql://enviromapper_telemetry:${local.password["db-telemetry"]}@127.0.0.1:5432/enviromapper_telemetry"
    "connections/broker-url"       = "amqp://services:${local.password["broker-services"]}@127.0.0.1:5672/%2F"
  }
}

resource "aws_ssm_parameter" "secret" {
  for_each = toset(keys(local.ssm_parameters))

  name  = "${local.ssm_prefix}/${each.key}"
  type  = "SecureString"
  value = local.ssm_parameters[each.key]
}
