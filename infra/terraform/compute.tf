# The single container host: an ECS-optimized EC2 instance that joins the cluster at boot, plus a
# separate EBS volume for the data, so the instance can be replaced without losing the databases.

data "aws_ssm_parameter" "ecs_ami" {
  name = "/aws/service/ecs/optimized-ami/amazon-linux-2023/${local.graviton ? "arm64/" : ""}recommended/image_id"
}

data "aws_iam_policy_document" "ec2_assume" {
  statement {
    actions = ["sts:AssumeRole"]

    principals {
      type        = "Service"
      identifiers = ["ec2.amazonaws.com"]
    }
  }
}

resource "aws_iam_role" "instance" {
  name               = "${local.base}-instance"
  assume_role_policy = data.aws_iam_policy_document.ec2_assume.json
}

resource "aws_iam_role_policy_attachment" "instance" {
  for_each = toset([
    # Registers with ECS, pulls from ECR, writes container logs to CloudWatch.
    "arn:aws:iam::aws:policy/service-role/AmazonEC2ContainerServiceforEC2Role",
    # Session Manager: a shell and port forwarding without SSH keys or an open port 22.
    "arn:aws:iam::aws:policy/AmazonSSMManagedInstanceCore",
  ])

  role       = aws_iam_role.instance.name
  policy_arn = each.value
}

resource "aws_iam_instance_profile" "instance" {
  name = "${local.base}-instance"
  role = aws_iam_role.instance.name
}

resource "aws_ebs_volume" "data" {
  availability_zone = local.availability_zone
  size              = var.data_volume_size_gb
  type              = "gp3"
  encrypted         = true
  # `tofu destroy` leaves a last snapshot behind (delete it by hand when it's no longer needed).
  final_snapshot = true

  tags = {
    Name     = "ebs-${local.base}-data"
    snapshot = "${local.base}-data"
  }
}

resource "aws_instance" "main" {
  ami                         = data.aws_ssm_parameter.ecs_ami.insecure_value
  instance_type               = var.instance_type
  subnet_id                   = aws_subnet.public.id
  vpc_security_group_ids      = [aws_security_group.instance.id]
  iam_instance_profile        = aws_iam_instance_profile.instance.name
  associate_public_ip_address = false

  user_data = templatefile("${path.module}/templates/user_data.sh.tftpl", {
    cluster_name  = aws_ecs_cluster.main.name
    volume_id     = aws_ebs_volume.data.id
    volume_serial = replace(aws_ebs_volume.data.id, "-", "")
  })

  metadata_options {
    http_endpoint = "enabled"
    http_tokens   = "required"
  }

  root_block_device {
    volume_type = "gp3"
    volume_size = 30
    encrypted   = true
  }

  # Burstable types: throttle when out of CPU credits instead of billing for extra ones.
  dynamic "credit_specification" {
    for_each = startswith(var.instance_type, "t") ? [1] : []

    content {
      cpu_credits = "standard"
    }
  }

  tags = {
    Name = "ec2-${local.base}"
  }

  lifecycle {
    # A newer ECS AMI or changed user data reaches the instance only on purpose:
    # `tofu apply -replace=aws_instance.main` (the data volume is re-attached). See README.md.
    ignore_changes = [ami, user_data]
  }
}

resource "aws_volume_attachment" "data" {
  device_name = "/dev/sdf"
  volume_id   = aws_ebs_volume.data.id
  instance_id = aws_instance.main.id
  # Lets Postgres and RabbitMQ shut down cleanly before the volume goes away.
  stop_instance_before_detaching = true
}

# Stable public address: CloudFront's origin is its DNS name, and it survives stop/start and
# instance replacement.
resource "aws_eip" "main" {
  domain   = "vpc"
  instance = aws_instance.main.id

  tags = {
    Name = "eip-${local.base}"
  }

  depends_on = [aws_internet_gateway.main]
}

# --- Daily snapshots of the data volume ------------------------------------------------------------

data "aws_iam_policy_document" "dlm_assume" {
  statement {
    actions = ["sts:AssumeRole"]

    principals {
      type        = "Service"
      identifiers = ["dlm.amazonaws.com"]
    }
  }
}

resource "aws_iam_role" "dlm" {
  name               = "${local.base}-dlm"
  assume_role_policy = data.aws_iam_policy_document.dlm_assume.json
}

resource "aws_iam_role_policy_attachment" "dlm" {
  role       = aws_iam_role.dlm.name
  policy_arn = "arn:aws:iam::aws:policy/service-role/AWSDataLifecycleManagerServiceRole"
}

resource "aws_dlm_lifecycle_policy" "data" {
  description        = "Daily snapshots of the ${local.base} data volume"
  execution_role_arn = aws_iam_role.dlm.arn
  state              = "ENABLED"

  policy_details {
    resource_types = ["VOLUME"]
    target_tags = {
      snapshot = "${local.base}-data"
    }

    schedule {
      name      = "daily"
      copy_tags = true

      create_rule {
        interval      = 24
        interval_unit = "HOURS"
        times         = ["02:00"]
      }

      retain_rule {
        count = var.snapshot_retention_days
      }
    }
  }
}
