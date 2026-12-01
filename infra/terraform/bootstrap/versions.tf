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

  # Local state on purpose: this configuration creates the S3 bucket that holds the state of ../
  # (chicken and egg). It also holds the team's initial console passwords (changed at first
  # sign-in), so it stays on the machine of whoever runs it and is never committed.
}
