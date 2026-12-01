# Optional: stop the instance at night (and start it in the morning) - the EC2 instance is most of
# the bill, and a stopped one costs only its disks and public IP. ECS restarts the services when
# the instance is back. EventBridge Scheduler is free at this volume.

locals {
  instance_schedules = {
    for action, expression in { stop = var.auto_stop_schedule, start = var.auto_start_schedule } :
    action => expression if expression != null
  }
}

data "aws_iam_policy_document" "scheduler_assume" {
  statement {
    actions = ["sts:AssumeRole"]

    principals {
      type        = "Service"
      identifiers = ["scheduler.amazonaws.com"]
    }
  }
}

resource "aws_iam_role" "scheduler" {
  count = length(local.instance_schedules) > 0 ? 1 : 0

  name               = "${local.base}-scheduler"
  assume_role_policy = data.aws_iam_policy_document.scheduler_assume.json
}

data "aws_iam_policy_document" "scheduler" {
  statement {
    actions   = ["ec2:StartInstances", "ec2:StopInstances"]
    resources = [aws_instance.main.arn]
  }
}

resource "aws_iam_role_policy" "scheduler" {
  count = length(local.instance_schedules) > 0 ? 1 : 0

  name   = "start-stop-instance"
  role   = aws_iam_role.scheduler[0].id
  policy = data.aws_iam_policy_document.scheduler.json
}

resource "aws_scheduler_schedule" "instance" {
  for_each = local.instance_schedules

  name                         = "${local.base}-${each.key}"
  description                  = "${title(each.key)} the EnviroMapper container host"
  schedule_expression          = each.value
  schedule_expression_timezone = var.schedule_timezone

  flexible_time_window {
    mode = "OFF"
  }

  target {
    arn      = "arn:aws:scheduler:::aws-sdk:ec2:${each.key}Instances"
    role_arn = aws_iam_role.scheduler[0].arn
    input    = jsonencode({ InstanceIds = [aws_instance.main.id] })
  }
}
