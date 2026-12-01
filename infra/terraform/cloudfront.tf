# The public entry point. CloudFront gives HTTPS on <id>.cloudfront.net without a domain, an ALB
# (~$18/month) or certificates on the instance, and routes by path to the services' ports:
#
#   /          frontend  :8080   (/assets/* cached at the edge)
#   /api/*     api       :8081
#   /mqtt      broker    :8082   MQTT over WebSocket (wss://)
#
# CloudFront talks plain HTTP to the instance's public DNS name; the security group only lets
# CloudFront in (network.tf).

data "aws_cloudfront_cache_policy" "caching_disabled" {
  name = "Managed-CachingDisabled"
}

data "aws_cloudfront_cache_policy" "caching_optimized" {
  name = "Managed-CachingOptimized"
}

# Every header (WebSocket upgrade, Authorization), cookie and query string - except Host, which
# becomes the origin's own name.
data "aws_cloudfront_origin_request_policy" "all_viewer_except_host" {
  name = "Managed-AllViewerExceptHostHeader"
}

resource "aws_cloudfront_distribution" "main" {
  enabled         = true
  comment         = "${local.base}: frontend, /api/*, /mqtt"
  price_class     = "PriceClass_100" # edge locations in Europe and North America only - the cheapest
  http_version    = "http2and3"
  is_ipv6_enabled = true

  dynamic "origin" {
    for_each = local.web_ports

    content {
      origin_id   = origin.key
      domain_name = aws_eip.main.public_dns

      custom_origin_config {
        http_port                = origin.value
        https_port               = 443
        origin_protocol_policy   = "http-only"
        origin_ssl_protocols     = ["TLSv1.2"]
        origin_read_timeout      = 60
        origin_keepalive_timeout = 5
      }
    }
  }

  default_cache_behavior {
    target_origin_id       = "frontend"
    viewer_protocol_policy = "redirect-to-https"
    allowed_methods        = ["GET", "HEAD", "OPTIONS"]
    cached_methods         = ["GET", "HEAD"]
    # index.html and client-side routes: always fresh, so a new frontend shows up right away.
    cache_policy_id = data.aws_cloudfront_cache_policy.caching_disabled.id
    compress        = true
  }

  # Fingerprinted build output (Vite puts it under /assets/): safe to cache for long.
  ordered_cache_behavior {
    path_pattern           = "/assets/*"
    target_origin_id       = "frontend"
    viewer_protocol_policy = "redirect-to-https"
    allowed_methods        = ["GET", "HEAD"]
    cached_methods         = ["GET", "HEAD"]
    cache_policy_id        = data.aws_cloudfront_cache_policy.caching_optimized.id
    compress               = true
  }

  ordered_cache_behavior {
    path_pattern             = "/api/*"
    target_origin_id         = "api"
    viewer_protocol_policy   = "https-only"
    allowed_methods          = ["DELETE", "GET", "HEAD", "OPTIONS", "PATCH", "POST", "PUT"]
    cached_methods           = ["GET", "HEAD"]
    cache_policy_id          = data.aws_cloudfront_cache_policy.caching_disabled.id
    origin_request_policy_id = data.aws_cloudfront_origin_request_policy.all_viewer_except_host.id
    compress                 = true
  }

  ordered_cache_behavior {
    path_pattern             = "/mqtt"
    target_origin_id         = "broker"
    viewer_protocol_policy   = "https-only"
    allowed_methods          = ["GET", "HEAD", "OPTIONS"]
    cached_methods           = ["GET", "HEAD"]
    cache_policy_id          = data.aws_cloudfront_cache_policy.caching_disabled.id
    origin_request_policy_id = data.aws_cloudfront_origin_request_policy.all_viewer_except_host.id
  }

  restrictions {
    geo_restriction {
      restriction_type = "none"
    }
  }

  viewer_certificate {
    cloudfront_default_certificate = true
  }
}
