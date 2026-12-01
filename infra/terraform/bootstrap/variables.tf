variable "project" {
  description = "Short project name used in resource names (same as in ../)."
  type        = string
  default     = "enviromapper"

  validation {
    condition     = can(regex("^[a-z0-9]{3,12}$", var.project))
    error_message = "project must be 3-12 lowercase letters or digits."
  }
}

variable "region" {
  description = "Region of the state bucket - the same as in ../."
  type        = string
  default     = "eu-central-1"
}

variable "team_members" {
  description = <<-EOT
    People who work in this AWS account, as IAM user name => settings. Each gets an IAM user in the
    team group (team_policy_arns). Don't list the person running this if they already have an IAM
    user - creating it again fails.
      email   - for the record only (a tag on the user); AWS sends no email
      console - create a console password (changed at first sign-in), which is also what
                `aws login` in the CLI uses
  EOT
  type = map(object({
    email   = string
    console = optional(bool, true)
  }))
  default = {}

  validation {
    condition     = alltrue([for name in keys(var.team_members) : can(regex("^[a-z0-9][a-z0-9._-]{0,31}$", name))])
    error_message = "IAM user names (the keys of team_members) must be 1-32 lowercase letters, digits and . _ -."
  }

  validation {
    condition     = alltrue([for m in values(var.team_members) : can(regex("^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$", m.email))])
    error_message = "Every team member needs a valid email address."
  }
}

variable "team_policy_arns" {
  description = "Managed policies of the team group. AdministratorAccess lets everyone run `tofu apply` in ../ (it creates IAM roles)."
  type        = list(string)
  default     = ["arn:aws:iam::aws:policy/AdministratorAccess"]
}

variable "budget_amount" {
  description = "Monthly cost budget for the whole account, in USD."
  type        = number
  default     = 25
}

variable "budget_contact_emails" {
  description = "Who gets budget alerts (50% and 100% actual, 100% forecast). Empty list = no budget is created."
  type        = list(string)
  default     = []
}
