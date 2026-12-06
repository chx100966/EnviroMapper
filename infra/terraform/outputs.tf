output "app_url" {
  description = "The frontend; the API is under /api/."
  value       = "https://${aws_cloudfront_distribution.main.domain_name}"
}

output "cloudfront_domain" {
  description = "MQTT_HOST for devices and the simulator (MQTT_TRANSPORT=websockets, MQTT_TLS=true)."
  value       = aws_cloudfront_distribution.main.domain_name
}

output "mqtt_websocket_url" {
  value = "wss://${aws_cloudfront_distribution.main.domain_name}/mqtt"
}

output "mqtt_direct_endpoint" {
  description = "Plain MQTT (no TLS) for the addresses in mqtt_allowed_cidrs; null when there are none."
  value       = length(var.mqtt_allowed_cidrs) > 0 ? "${aws_eip.main.public_ip}:1883" : null
}

output "instance_id" {
  value = aws_instance.main.id
}

output "ecs_cluster_name" {
  value = aws_ecs_cluster.main.name
}

output "ecr_registry" {
  description = "For `docker login` (README.md)."
  value       = split("/", aws_ecr_repository.service["db"].repository_url)[0]
}

output "ecr_repository_urls" {
  value = { for name, repository in aws_ecr_repository.service : name => repository.repository_url }
}

output "log_groups" {
  value = { for name, group in aws_cloudwatch_log_group.service : name => group.name }
}

output "models_bucket" {
  value = aws_s3_bucket.models.bucket
}

output "ssm_parameter_prefix" {
  description = "Where the generated passwords and connection strings live."
  value       = local.ssm_prefix
}

output "device_password_command" {
  description = "Prints the broker password of the device user (MQTT_PASSWORD). Git Bash: prefix with MSYS_NO_PATHCONV=1."
  value       = "aws ssm get-parameter --region ${var.region} --name ${aws_ssm_parameter.secret["broker/device-password"].name} --with-decryption --query Parameter.Value --output text"
}

output "port_forward_commands" {
  description = "Session Manager tunnels to the services that aren't public (needs the session-manager-plugin)."
  value = {
    for name, port in { db = 5432, broker_ui = 15672, broker_amqp = 5672 } :
    name => "aws ssm start-session --region ${var.region} --target ${aws_instance.main.id} --document-name AWS-StartPortForwardingSession --parameters \"portNumber=${port},localPortNumber=${port}\""
  }
}
