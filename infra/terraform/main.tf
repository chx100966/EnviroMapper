data "aws_availability_zones" "available" {
  state = "available"
}

# Suffix for globally unique names (S3). Stable once in state.
resource "random_string" "suffix" {
  length  = 6
  upper   = false
  special = false
}

locals {
  base       = "${var.project}-${var.environment}"
  ssm_prefix = "/${var.project}/${var.environment}"

  # Graviton (arm64) instance families have a "g" after the generation: t4g, m7g, c7gn, r8gd...
  graviton = can(regex("^[a-z]+[0-9]+[a-z]*g[a-z]*\\.", var.instance_type))

  # The instance and its data volume have to be in the same availability zone.
  availability_zone = coalesce(var.availability_zone, data.aws_availability_zones.available.names[0])

  tags = merge({
    project     = var.project
    environment = var.environment
    managed-by  = "opentofu"
  }, var.tags)
}
