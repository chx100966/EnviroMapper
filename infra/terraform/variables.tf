variable "project" {
  description = "Short project name used in resource names."
  type        = string
  default     = "enviromapper"

  validation {
    condition     = can(regex("^[a-z0-9]{3,12}$", var.project))
    error_message = "project must be 3-12 lowercase letters or digits."
  }
}

variable "environment" {
  description = "Environment name, e.g. dev or demo."
  type        = string
  default     = "dev"

  validation {
    condition     = can(regex("^[a-z0-9]{2,4}$", var.environment))
    error_message = "environment must be 2-4 lowercase letters or digits."
  }
}

variable "region" {
  description = "AWS region for everything except CloudFront (global)."
  type        = string
  default     = "eu-central-1"
}

variable "availability_zone" {
  description = "Availability zone of the instance and its data volume (they must share one). null = the region's first."
  type        = string
  default     = null
}

variable "tags" {
  description = "Extra tags added to every resource."
  type        = map(string)
  default     = {}
}

# --- Container host ------------------------------------------------------------------------------

variable "instance_type" {
  description = "EC2 instance that runs every container. t3.medium (2 vCPU, 4 GiB) fits all services with room for the AI model; a Graviton type (t4g.medium) is cheaper but needs arm64 images."
  type        = string
  default     = "t3.medium"
}

variable "data_volume_size_gb" {
  description = "Size of the EBS volume with the databases and the broker's data (gp3)."
  type        = number
  default     = 20

  validation {
    condition     = var.data_volume_size_gb >= 10 && var.data_volume_size_gb <= 200
    error_message = "data_volume_size_gb must be between 10 and 200."
  }
}

variable "snapshot_retention_days" {
  description = "How many daily snapshots of the data volume to keep."
  type        = number
  default     = 7
}

# --- Services --------------------------------------------------------------------------------------

variable "running_services" {
  description = "ECS services that should run (desired count 1); the others exist with desired count 0. Add a service once its image is in ECR - see README.md."
  type        = set(string)
  default     = ["db", "broker"]

  validation {
    condition     = alltrue([for name in var.running_services : contains(["db", "broker", "api", "ingest", "ai", "frontend"], name)])
    error_message = "running_services may only contain db, broker, api, ingest, ai and frontend."
  }
}

variable "admin_email" {
  description = "Sign-in e-mail of the web app's first administrator, created when the API starts with no users. Its password is generated into SSM (api/admin-password, README.md)."
  type        = string
  default     = "admin@enviromapper.local"
}

variable "image_tag" {
  description = "Image tag every service runs. CI pushes a new image under this tag and forces a new deployment (README.md)."
  type        = string
  default     = "latest"
}

variable "mqtt_allowed_cidrs" {
  description = "IPv4 ranges that may reach the broker's plain MQTT port 1883 directly (no TLS - e.g. your own IP/32 for testing). Devices normally use MQTT over WebSocket through CloudFront."
  type        = list(string)
  default     = []

  validation {
    condition     = alltrue([for cidr in var.mqtt_allowed_cidrs : can(cidrnetmask(cidr))])
    error_message = "mqtt_allowed_cidrs must be IPv4 CIDR ranges, e.g. 203.0.113.10/32."
  }
}

variable "log_retention_days" {
  description = "How long CloudWatch keeps container logs."
  type        = number
  default     = 7

  validation {
    condition     = contains([1, 3, 5, 7, 14, 30], var.log_retention_days)
    error_message = "log_retention_days must be one of 1, 3, 5, 7, 14, 30."
  }
}

# --- Cost guards ---------------------------------------------------------------------------------

variable "auto_stop_schedule" {
  description = "EventBridge Scheduler expression that stops the instance, e.g. \"cron(0 23 * * ? *)\" (every day at 23:00). null = never stopped automatically."
  type        = string
  default     = null
}

variable "auto_start_schedule" {
  description = "EventBridge Scheduler expression that starts the instance, e.g. \"cron(0 8 ? * MON-FRI *)\". null = started by hand (`aws ec2 start-instances`)."
  type        = string
  default     = null
}

variable "schedule_timezone" {
  description = "Time zone of the auto stop/start expressions."
  type        = string
  default     = "Europe/Warsaw"
}
