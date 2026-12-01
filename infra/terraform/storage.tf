# Trained models exported by ai/ (e.g. ONNX), read by the ai service (MODELS_BUCKET). Cents a month.
resource "aws_s3_bucket" "models" {
  bucket        = "${local.base}-models-${random_string.suffix.result}"
  force_destroy = true
}

resource "aws_s3_bucket_public_access_block" "models" {
  bucket = aws_s3_bucket.models.id

  block_public_acls       = true
  block_public_policy     = true
  ignore_public_acls      = true
  restrict_public_buckets = true
}
