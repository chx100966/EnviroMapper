# ECS cluster with the single EC2 instance from compute.tf, one ECR repository, log group, task
# definition and service per entry of local.services (services.tf).

resource "aws_ecs_cluster" "main" {
  name = local.base

  # Container Insights is billed per metric; CloudWatch Logs are enough here.
  setting {
    name  = "containerInsights"
    value = "disabled"
  }
}

resource "aws_ecr_repository" "service" {
  for_each = local.service_names

  name                 = "${var.project}/${each.key}"
  image_tag_mutability = "MUTABLE" # CI pushes under the same tag (var.image_tag) and redeploys
  force_delete         = true

  image_scanning_configuration {
    scan_on_push = true
  }
}

resource "aws_ecr_lifecycle_policy" "service" {
  for_each = local.service_names

  repository = aws_ecr_repository.service[each.key].name
  policy = jsonencode({
    rules = [{
      rulePriority = 1
      description  = "Keep the last 10 images"
      selection = {
        tagStatus   = "any"
        countType   = "imageCountMoreThan"
        countNumber = 10
      }
      action = { type = "expire" }
    }]
  })
}

resource "aws_cloudwatch_log_group" "service" {
  for_each = local.service_names

  name              = "/ecs/${local.base}/${each.key}"
  retention_in_days = var.log_retention_days
}

# --- IAM -------------------------------------------------------------------------------------------

data "aws_iam_policy_document" "ecs_tasks_assume" {
  statement {
    actions = ["sts:AssumeRole"]

    principals {
      type        = "Service"
      identifiers = ["ecs-tasks.amazonaws.com"]
    }
  }
}

# Used by ECS itself to start a task: pull the image, read the secrets, create the log stream.
resource "aws_iam_role" "task_execution" {
  name               = "${local.base}-task-execution"
  assume_role_policy = data.aws_iam_policy_document.ecs_tasks_assume.json
}

resource "aws_iam_role_policy_attachment" "task_execution" {
  role       = aws_iam_role.task_execution.name
  policy_arn = "arn:aws:iam::aws:policy/service-role/AmazonECSTaskExecutionRolePolicy"
}

data "aws_iam_policy_document" "task_execution_secrets" {
  statement {
    actions   = ["ssm:GetParameters"]
    resources = [for parameter in aws_ssm_parameter.secret : parameter.arn]
  }
}

resource "aws_iam_role_policy" "task_execution_secrets" {
  name   = "read-service-secrets"
  role   = aws_iam_role.task_execution.id
  policy = data.aws_iam_policy_document.task_execution_secrets.json
}

# Used by the code inside the containers.
resource "aws_iam_role" "task" {
  name               = "${local.base}-task"
  assume_role_policy = data.aws_iam_policy_document.ecs_tasks_assume.json
}

data "aws_iam_policy_document" "task" {
  # ECS Exec: `aws ecs execute-command` opens a shell in a running container.
  statement {
    sid = "EcsExec"
    actions = [
      "ssmmessages:CreateControlChannel",
      "ssmmessages:CreateDataChannel",
      "ssmmessages:OpenControlChannel",
      "ssmmessages:OpenDataChannel",
    ]
    resources = ["*"]
  }

  # Trained models (ai).
  statement {
    sid       = "ModelsBucket"
    actions   = ["s3:ListBucket"]
    resources = [aws_s3_bucket.models.arn]
  }

  statement {
    sid       = "ModelsObjects"
    actions   = ["s3:GetObject", "s3:PutObject", "s3:DeleteObject"]
    resources = ["${aws_s3_bucket.models.arn}/*"]
  }
}

resource "aws_iam_role_policy" "task" {
  name   = "enviromapper-services"
  role   = aws_iam_role.task.id
  policy = data.aws_iam_policy_document.task.json
}

# --- Tasks and services ----------------------------------------------------------------------------

resource "aws_ecs_task_definition" "service" {
  for_each = local.service_names

  family                   = "${local.base}-${each.key}"
  network_mode             = "host"
  requires_compatibilities = ["EC2"]
  execution_role_arn       = aws_iam_role.task_execution.arn
  task_role_arn            = aws_iam_role.task.arn
  container_definitions    = jsonencode(local.container_definitions[each.key])

  dynamic "volume" {
    for_each = try(local.services[each.key].volumes, {})

    content {
      name      = volume.key
      host_path = volume.value.host_path
    }
  }
}

resource "aws_ecs_service" "service" {
  for_each = local.service_names

  name            = each.key
  cluster         = aws_ecs_cluster.main.id
  task_definition = aws_ecs_task_definition.service[each.key].arn
  desired_count   = contains(var.running_services, each.key) ? 1 : 0
  launch_type     = "EC2"

  # Host networking: the new task can't start while the old one holds the ports, so a deployment
  # stops the old task first (a few seconds of downtime per service).
  deployment_minimum_healthy_percent = 0
  deployment_maximum_percent         = 100

  enable_execute_command  = true
  enable_ecs_managed_tags = true
  propagate_tags          = "SERVICE"
}
