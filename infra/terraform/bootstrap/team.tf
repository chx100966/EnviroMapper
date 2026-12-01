# Team access: one IAM group with the team's policies, one IAM user per person. Everyone signs in to
# the console with their own password and uses `aws login` in the CLI - no long-lived access keys.

resource "aws_iam_group" "team" {
  name = "${var.project}-team"
  path = "/${var.project}/"
}

locals {
  # Everyone has to be able to change the initial password, whatever team_policy_arns says.
  team_policy_arns = toset(concat(var.team_policy_arns, ["arn:aws:iam::aws:policy/IAMUserChangePassword"]))
}

resource "aws_iam_group_policy_attachment" "team" {
  for_each = local.team_policy_arns

  group      = aws_iam_group.team.name
  policy_arn = each.value
}

resource "aws_iam_user" "team" {
  for_each = var.team_members

  name = each.key
  path = "/${var.project}/"
  # Removing someone from team_members also removes their MFA devices and any access keys.
  force_destroy = true

  tags = {
    email = each.value.email
  }
}

resource "aws_iam_user_group_membership" "team" {
  for_each = var.team_members

  user   = aws_iam_user.team[each.key].name
  groups = [aws_iam_group.team.name]
}

# Initial console password, in this configuration's local state only; AWS asks for a new one at the
# first sign-in. Hand it over in person or over a private channel (`tofu output initial_passwords`).
resource "aws_iam_user_login_profile" "team" {
  for_each = { for name, member in var.team_members : name => member if member.console }

  user                    = aws_iam_user.team[each.key].name
  password_length         = 24
  password_reset_required = true

  lifecycle {
    # The password has been changed by its owner by then; don't fight over it.
    ignore_changes = [password_length, password_reset_required]
  }
}
