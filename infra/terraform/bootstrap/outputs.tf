data "aws_caller_identity" "current" {}

output "backend_config" {
  description = "Contents of ../backend.hcl - commit it, then everyone runs `tofu init -backend-config=backend.hcl` in ../."
  value       = <<-EOT
    bucket       = "${aws_s3_bucket.tfstate.bucket}"
    key          = "dev.tfstate"
    region       = "${var.region}"
    encrypt      = true
    use_lockfile = true
  EOT
}

output "console_sign_in_url" {
  description = "Where team members sign in with their IAM user name and password."
  value       = "https://${data.aws_caller_identity.current.account_id}.signin.aws.amazon.com/console"
}

output "initial_passwords" {
  description = "Initial console passwords by user (changed at the first sign-in). `tofu output -json initial_passwords`."
  value       = { for name, profile in aws_iam_user_login_profile.team : name => profile.password }
  sensitive   = true
}
