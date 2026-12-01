# Offline like ../tests: every provider is mocked, nothing is created in AWS. Plan only - the state
# bucket has prevent_destroy, so `tofu test` couldn't clean up after an apply.

mock_provider "aws" {
  # Mocked values still go through the provider's validation, so policies have to be JSON.
  mock_data "aws_iam_policy_document" {
    defaults = {
      json = "{\"Version\":\"2012-10-17\",\"Statement\":[]}"
    }
  }

  mock_data "aws_caller_identity" {
    defaults = {
      account_id = "123456789012"
    }
  }
}

mock_provider "random" {}

variables {
  team_members = {
    alice = { email = "alice@student.example.edu" }
    bob   = { email = "bob@example.com", console = false }
  }
}

run "team_gets_users_in_one_group" {
  command = plan

  assert {
    condition     = toset(keys(aws_iam_user.team)) == toset(["alice", "bob"])
    error_message = "Every team member should get an IAM user."
  }

  assert {
    condition     = alltrue([for m in aws_iam_user_group_membership.team : m.groups == toset(["enviromapper-team"])])
    error_message = "Every team member should be in the team group."
  }

  assert {
    condition     = keys(aws_iam_user_login_profile.team) == ["alice"] && aws_iam_user_login_profile.team["alice"].password_reset_required
    error_message = "Only members with console = true get a password, and it must be changed at the first sign-in."
  }

  assert {
    condition     = contains(keys(aws_iam_group_policy_attachment.team), "arn:aws:iam::aws:policy/IAMUserChangePassword")
    error_message = "The team must always be able to change the initial password."
  }
}

run "state_bucket_is_private_and_versioned" {
  command = plan

  assert {
    condition     = aws_s3_bucket_versioning.tfstate.versioning_configuration[0].status == "Enabled"
    error_message = "The state bucket needs versioning to roll back a broken state."
  }

  assert {
    condition = alltrue([
      aws_s3_bucket_public_access_block.tfstate.block_public_acls,
      aws_s3_bucket_public_access_block.tfstate.block_public_policy,
      aws_s3_bucket_public_access_block.tfstate.ignore_public_acls,
      aws_s3_bucket_public_access_block.tfstate.restrict_public_buckets,
    ])
    error_message = "The state holds secrets - the bucket must block every kind of public access."
  }

  assert {
    condition     = length(aws_budgets_budget.monthly) == 0
    error_message = "No budget is created without contact emails."
  }
}

run "budget_with_contacts" {
  command = plan

  variables {
    budget_contact_emails = ["team@example.com"]
  }

  assert {
    condition     = aws_budgets_budget.monthly[0].limit_amount == "25" && aws_budgets_budget.monthly[0].time_unit == "MONTHLY"
    error_message = "The default budget is 25 USD a month."
  }
}

run "rejects_invalid_user_names" {
  command = plan

  variables {
    team_members = {
      "Alice Smith" = { email = "alice@example.com" }
    }
  }

  expect_failures = [var.team_members]
}
