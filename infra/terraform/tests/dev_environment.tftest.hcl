# `tofu test` runs fully offline: every provider is mocked, nothing is created in AWS.
# Guards the cost model and the security boundaries from README.md - changing one on purpose means
# updating these tests too.

mock_provider "aws" {
  # Mocked values still go through the provider's validation, so ARNs and JSON need the right shape.
  mock_data "aws_availability_zones" {
    defaults = {
      names = ["eu-central-1a", "eu-central-1b", "eu-central-1c"]
    }
  }

  mock_data "aws_iam_policy_document" {
    defaults = {
      json = "{\"Version\":\"2012-10-17\",\"Statement\":[]}"
    }
  }

  mock_data "aws_ssm_parameter" {
    defaults = {
      insecure_value = "ami-0123456789abcdef0"
    }
  }

  mock_data "aws_ec2_managed_prefix_list" {
    defaults = {
      id = "pl-a3a144ca"
    }
  }

  mock_resource "aws_iam_role" {
    defaults = {
      arn = "arn:aws:iam::123456789012:role/mock"
    }
  }

  mock_resource "aws_ssm_parameter" {
    defaults = {
      arn = "arn:aws:ssm:eu-central-1:123456789012:parameter/mock"
    }
  }

  mock_resource "aws_ecr_repository" {
    defaults = {
      repository_url = "123456789012.dkr.ecr.eu-central-1.amazonaws.com/enviromapper/mock"
    }
  }

  mock_resource "aws_ecs_task_definition" {
    defaults = {
      arn = "arn:aws:ecs:eu-central-1:123456789012:task-definition/mock:1"
    }
  }

  mock_resource "aws_ebs_volume" {
    defaults = {
      id = "vol-0123456789abcdef0"
    }
  }

  mock_resource "aws_instance" {
    defaults = {
      id  = "i-0123456789abcdef0"
      arn = "arn:aws:ec2:eu-central-1:123456789012:instance/i-0123456789abcdef0"
    }
  }

  mock_resource "aws_eip" {
    defaults = {
      public_ip  = "198.51.100.10"
      public_dns = "ec2-198-51-100-10.eu-central-1.compute.amazonaws.com"
    }
  }

  mock_resource "aws_s3_bucket" {
    defaults = {
      arn = "arn:aws:s3:::enviromapper-dev-models-t3st00"
    }
  }

  mock_resource "aws_cloudfront_distribution" {
    defaults = {
      domain_name = "d111111abcdef8.cloudfront.net"
    }
  }
}

mock_provider "random" {
  mock_resource "random_string" {
    defaults = {
      result = "t3st00"
    }
  }
}

run "defaults_are_cheap" {
  command = apply

  assert {
    condition     = aws_instance.main.instance_type == "t3.medium" && aws_instance.main.credit_specification[0].cpu_credits == "standard"
    error_message = "The default host is a t3.medium that throttles instead of paying for extra CPU credits."
  }

  assert {
    condition     = aws_cloudfront_distribution.main.price_class == "PriceClass_100"
    error_message = "CloudFront must stay on the cheapest price class."
  }

  assert {
    condition     = aws_ebs_volume.data.type == "gp3" && aws_ebs_volume.data.encrypted && aws_ebs_volume.data.size == 20
    error_message = "The data volume is a 20 GB encrypted gp3 volume."
  }

  assert {
    condition     = alltrue([for group in aws_cloudwatch_log_group.service : group.retention_in_days <= 14])
    error_message = "Logs must expire within two weeks to stay in the free tier."
  }

  assert {
    condition     = one([for setting in aws_ecs_cluster.main.setting : setting.value if setting.name == "containerInsights"]) == "disabled"
    error_message = "Container Insights is billed per metric and stays off."
  }

  assert {
    condition     = length(aws_scheduler_schedule.instance) == 0 && length(aws_iam_role.scheduler) == 0
    error_message = "The instance is never stopped automatically unless a schedule is set."
  }
}

run "only_cloudfront_reaches_the_instance" {
  command = apply

  assert {
    condition = (
      aws_vpc_security_group_ingress_rule.web_from_cloudfront.prefix_list_id == "pl-a3a144ca" &&
      aws_vpc_security_group_ingress_rule.web_from_cloudfront.from_port == 8080 &&
      aws_vpc_security_group_ingress_rule.web_from_cloudfront.to_port == 8082
    )
    error_message = "Only CloudFront may reach the instance, and only on the web ports 8080-8082."
  }

  assert {
    condition     = length(aws_vpc_security_group_ingress_rule.mqtt) == 0 && output.mqtt_direct_endpoint == null
    error_message = "Plain MQTT stays closed unless mqtt_allowed_cidrs is set."
  }

  assert {
    condition     = !aws_instance.main.associate_public_ip_address && aws_instance.main.metadata_options[0].http_tokens == "required"
    error_message = "The instance is reached only through its Elastic IP and requires IMDSv2."
  }

  assert {
    condition     = toset([for origin in aws_cloudfront_distribution.main.origin : origin.domain_name]) == toset(["ec2-198-51-100-10.eu-central-1.compute.amazonaws.com"])
    error_message = "Every CloudFront origin is the Elastic IP's DNS name."
  }

  assert {
    condition     = output.mqtt_websocket_url == "wss://d111111abcdef8.cloudfront.net/mqtt"
    error_message = "Devices connect to wss://<distribution>/mqtt."
  }
}

run "only_db_and_broker_run_until_their_images_exist" {
  command = apply

  assert {
    condition = {
      for name, service in aws_ecs_service.service : name => service.desired_count
      } == {
      db = 1, broker = 1, api = 0, ingest = 0, ai = 0, frontend = 0
    }
    error_message = "By default only db and broker run; the rest are started via running_services."
  }

  assert {
    condition     = alltrue([for service in aws_ecs_service.service : service.deployment_minimum_healthy_percent == 0])
    error_message = "Host networking: a deployment must stop the old task before starting the new one."
  }
}

run "secrets_come_only_from_ssm" {
  command = apply

  assert {
    condition = alltrue(flatten([
      for definition in aws_ecs_task_definition.service : [
        for container in jsondecode(definition.container_definitions) : [
          for variable in container.environment : !can(regex("(?i)(password|secret|connectionstrings|_url$)", variable.name))
        ]
      ]
    ]))
    error_message = "Passwords and connection strings must be ECS secrets (SSM), never plain environment variables."
  }

  assert {
    condition     = length(jsondecode(aws_ecs_task_definition.service["db"].container_definitions)[0].secrets) == 3
    error_message = "The database gets its three passwords from SSM."
  }

  assert {
    condition     = alltrue([for parameter in aws_ssm_parameter.secret : parameter.type == "SecureString"])
    error_message = "Every generated secret is a SecureString."
  }

  assert {
    condition     = alltrue([for definition in aws_ecs_task_definition.service : definition.network_mode == "host"])
    error_message = "All tasks use host networking (services.tf)."
  }
}

run "opt_in_mqtt_and_night_stop" {
  command = apply

  variables {
    mqtt_allowed_cidrs  = ["203.0.113.10/32"]
    auto_stop_schedule  = "cron(0 23 * * ? *)"
    running_services    = ["db", "broker", "api", "frontend"]
    availability_zone   = "eu-central-1b"
    data_volume_size_gb = 30
  }

  assert {
    condition     = aws_vpc_security_group_ingress_rule.mqtt["203.0.113.10/32"].from_port == 1883 && output.mqtt_direct_endpoint == "198.51.100.10:1883"
    error_message = "mqtt_allowed_cidrs opens port 1883 to those addresses only."
  }

  assert {
    condition     = keys(aws_scheduler_schedule.instance) == ["stop"] && aws_scheduler_schedule.instance["stop"].target[0].arn == "arn:aws:scheduler:::aws-sdk:ec2:stopInstances"
    error_message = "auto_stop_schedule alone creates only the stop schedule."
  }

  assert {
    condition     = aws_ecs_service.service["api"].desired_count == 1 && aws_ecs_service.service["ai"].desired_count == 0
    error_message = "running_services decides which services run."
  }

  assert {
    condition     = aws_subnet.public.availability_zone == "eu-central-1b" && aws_ebs_volume.data.availability_zone == "eu-central-1b"
    error_message = "The instance's subnet and the data volume share the chosen availability zone."
  }
}

run "graviton_uses_the_arm64_ami" {
  command = plan

  variables {
    instance_type = "t4g.medium"
  }

  assert {
    condition     = data.aws_ssm_parameter.ecs_ami.name == "/aws/service/ecs/optimized-ami/amazon-linux-2023/arm64/recommended/image_id"
    error_message = "A Graviton instance type needs the arm64 ECS AMI."
  }
}

run "rejects_unknown_services" {
  command = plan

  variables {
    running_services = ["db", "grafana"]
  }

  expect_failures = [var.running_services]
}
