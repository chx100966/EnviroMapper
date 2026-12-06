terraform {
  required_version = ">= 1.11.0"

  required_providers {
    aws = {
      source  = "hashicorp/aws"
      version = "~> 6.74"
    }
    random = {
      source  = "hashicorp/random"
      version = "~> 3.9"
    }
  }

  # Shared state in the S3 bucket created by bootstrap/; the settings are in backend.hcl
  # (`tofu init -backend-config=backend.hcl`). See README.md, "Working as a team".
  backend "s3" {}
}
