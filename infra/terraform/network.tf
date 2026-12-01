# One VPC with one public subnet. No NAT gateway (~$35/month): the instance reaches ECR, SSM and
# CloudWatch through its own public IP, and the security group lets nothing in except CloudFront
# (and, optionally, MQTT from mqtt_allowed_cidrs).

resource "aws_vpc" "main" {
  cidr_block = "10.20.0.0/16"
  # Public DNS names for the Elastic IP - CloudFront's origin is one.
  enable_dns_support   = true
  enable_dns_hostnames = true

  tags = {
    Name = "vpc-${local.base}"
  }
}

resource "aws_internet_gateway" "main" {
  vpc_id = aws_vpc.main.id

  tags = {
    Name = "igw-${local.base}"
  }
}

resource "aws_subnet" "public" {
  vpc_id            = aws_vpc.main.id
  cidr_block        = "10.20.0.0/24"
  availability_zone = local.availability_zone
  # The instance gets an Elastic IP instead.
  map_public_ip_on_launch = false

  tags = {
    Name = "snet-${local.base}-public"
  }
}

resource "aws_route_table" "public" {
  vpc_id = aws_vpc.main.id

  route {
    cidr_block = "0.0.0.0/0"
    gateway_id = aws_internet_gateway.main.id
  }

  tags = {
    Name = "rt-${local.base}-public"
  }
}

resource "aws_route_table_association" "public" {
  subnet_id      = aws_subnet.public.id
  route_table_id = aws_route_table.public.id
}

resource "aws_security_group" "instance" {
  name        = "${local.base}-instance"
  description = "EnviroMapper container host: web ports from CloudFront only, optional direct MQTT."
  vpc_id      = aws_vpc.main.id

  tags = {
    Name = "sg-${local.base}-instance"
  }
}

data "aws_ec2_managed_prefix_list" "cloudfront" {
  name = "com.amazonaws.global.cloudfront.origin-facing"
}

# CloudFront's origin-facing prefix list counts as ~55 rules against the 60-rule limit of a security
# group, so all three web ports (frontend, API, MQTT over WebSocket) sit in one range and one rule.
resource "aws_vpc_security_group_ingress_rule" "web_from_cloudfront" {
  security_group_id = aws_security_group.instance.id
  description       = "frontend, api and broker WebSocket from CloudFront"
  prefix_list_id    = data.aws_ec2_managed_prefix_list.cloudfront.id
  ip_protocol       = "tcp"
  from_port         = min(values(local.web_ports)...)
  to_port           = max(values(local.web_ports)...)
}

resource "aws_vpc_security_group_ingress_rule" "mqtt" {
  for_each = toset(var.mqtt_allowed_cidrs)

  security_group_id = aws_security_group.instance.id
  description       = "plain MQTT for testing"
  cidr_ipv4         = each.value
  ip_protocol       = "tcp"
  from_port         = 1883
  to_port           = 1883
}

resource "aws_vpc_security_group_egress_rule" "all" {
  security_group_id = aws_security_group.instance.id
  description       = "ECR, SSM, CloudWatch, e-mail and anything else the services call"
  cidr_ipv4         = "0.0.0.0/0"
  ip_protocol       = "-1"
}
