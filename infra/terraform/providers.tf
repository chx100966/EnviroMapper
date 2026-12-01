# Credentials come from the AWS CLI (`aws login`, see README.md), so nobody commits keys.
provider "aws" {
  region = var.region

  default_tags {
    tags = local.tags
  }
}
