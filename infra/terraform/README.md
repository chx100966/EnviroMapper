# EnviroMapper — AWS infrastructure (OpenTofu)

Everything the system needs in AWS, sized for an engineering thesis: one environment, a handful of
users, no production load. **Every component is a container** — the database, the message broker
that replaces IoT Hub, the backend, the AI service and the frontend — run by ECS on a single EC2
instance. The same images run locally with [docker-compose.yml](../../docker-compose.yml).

```
 browser ─────────────HTTPS──▶ CloudFront  ──HTTP──▶  EC2 t3.medium (Elastic IP) · ECS cluster
 device / simulator ──WSS────▶ <id>.cloudfront.net    /         → frontend  :8080
                                                       /api/*    → api       :8081
                                                       /mqtt     → broker    :8082  (MQTT over WebSocket)

 On the instance (host networking, the services reach each other on 127.0.0.1):
   db       PostgreSQL 17 + TimescaleDB   :5432     data on the EBS volume, /data/postgres
   broker   RabbitMQ: MQTT :1883, AMQP :5672, UI :15672      /data/rabbitmq
   api  ·  ingest  ·  ai (:8090, internal)  ·  frontend

 ECR (images) · SSM Parameter Store (passwords) · CloudWatch Logs · S3 (AI models)
 daily EBS snapshots (DLM) · optional night stop (EventBridge Scheduler) · budget alert (bootstrap/)
```

What replaced what from the Azure design:

| Azure | AWS / container |
|---|---|
| IoT Hub + DPS | RabbitMQ with the MQTT plugin ([broker/](../../broker/README.md)): one topic per device, enforced by topic permissions |
| Cosmos DB, Azure SQL | PostgreSQL + TimescaleDB container ([db/](../../db/README.md)) |
| Azure Functions (ingest) | `ingest` container reading the `ingest.telemetry` queue |
| App Service (API) | `api` container on ECS |
| Static Web Apps / Storage website | `frontend` container behind CloudFront |
| Key Vault | SSM Parameter Store (SecureString) |
| Application Insights, Log Analytics | CloudWatch Logs |
| Consumption budget | AWS Budgets ([bootstrap/](bootstrap/)) |

## Resources and estimated cost

On-demand list prices for eu-central-1 (Frankfurt) in USD; check the
[AWS Pricing Calculator](https://calculator.aws/) before relying on them.

| Component | Resource | Cost / month (24/7) |
|---|---|---|
| Container host | EC2 **t3.medium** (2 vCPU, 4 GiB), CPU credits `standard` | ≈ $35.0 |
| Disks | EBS gp3: 30 GB root + 20 GB data | ≈ $4.8 |
| Public address | Elastic IP (public IPv4 is billed per hour) | ≈ $3.7 |
| Backups | 7 daily incremental snapshots of the data volume | < $0.5 |
| HTTPS entry point | CloudFront, PriceClass_100 | $0 (always-free: 1 TB, 10 M requests) |
| Images | ECR, last 10 images per repository | ≈ $0.3 |
| Logs | CloudWatch Logs, 7-day retention | $0 (5 GB/month free) |
| Secrets, schedules, snapshot policy, budget | SSM Parameter Store standard, EventBridge Scheduler, DLM, Budgets | $0 |
| Models | S3 | cents |
| **Total** | | **≈ $44** |

**With the night stop** (`auto_stop_schedule = "cron(0 23 * * ? *)"`,
`auto_start_schedule = "cron(0 8 ? * MON-FRI *)"`) the instance runs ~330 h a month: **≈ $25**. A
stopped instance still pays for its disks and its public IP. `instance_type = "t3.small"` (2 GiB)
running 24/7 costs about the same, but doesn't fit the AI model next to the rest.

New AWS accounts get starter credits (Billing and Cost Management → Credits); the older 12-month
free tier covers only t2/t3.micro instances, too small for this stack.

Deliberately **not** used: a NAT gateway (≈ $35), an Application Load Balancer (≈ $18), Fargate
(≈ $60–80 for six always-on tasks, and Postgres would have to live on EFS), Container Insights,
Secrets Manager ($0.40 per secret).

## Before the first apply

- [OpenTofu](https://opentofu.org/docs/intro/install/) ≥ 1.11 (CI uses 1.13.2). The configuration is
  plain HCL, so the directory is still called `terraform/` and the variables file `terraform.tfvars`.
- [AWS CLI](https://docs.aws.amazon.com/cli/latest/userguide/getting-started-install.html) ≥ 2.32, for
  `aws login` (signs the CLI in with your console user, no access keys), and the
  [Session Manager plugin](https://docs.aws.amazon.com/systems-manager/latest/userguide/session-manager-working-with-install-plugin.html)
  for tunnels to the database and the broker UI.
- Docker, to build and push the images.
- An IAM user in the account — see [Working as a team](#working-as-a-team). Then:

```bash
aws login                                  # opens the browser; pick your IAM user
aws configure set region eu-central-1
aws sts get-caller-identity                # should show arn:aws:iam::<account>:user/enviromapper/<you>
```

The commands below are written for bash. In **Git Bash** prefix commands that take an SSM name with
`MSYS_NO_PATHCONV=1` (it rewrites `/enviromapper/...` into a Windows path otherwise); PowerShell needs
nothing special.

## First deployment

Once per account, after [bootstrap/](#working-as-a-team) has written `backend.hcl`:

```bash
cd infra/terraform
cp terraform.tfvars.example terraform.tfvars   # optional overrides, git-ignored
tofu init -backend-config=backend.hcl

# 1. The image repositories first - the services can't start without images.
tofu apply -target=aws_ecr_repository.service

# 2. Build and push the database and broker images (linux/amd64 for the default t3 instance;
#    on Apple Silicon add --platform linux/amd64 to docker build).
REGISTRY=$(aws sts get-caller-identity --query Account --output text).dkr.ecr.eu-central-1.amazonaws.com
aws ecr get-login-password | docker login --username AWS --password-stdin "$REGISTRY"
for image in db broker; do
  docker build -t "$REGISTRY/enviromapper/$image:latest" "../../$image"
  docker push "$REGISTRY/enviromapper/$image:latest"
done

# 3. Everything else (~5 minutes, most of it CloudFront).
tofu apply
tofu output
```

Within a few minutes of the apply the instance has joined the cluster and started `db` and `broker`:

```bash
aws ecs describe-services --cluster enviromapper-dev --services db broker \
  --query "services[].{service:serviceName,running:runningCount,events:events[0].message}"
```

`tofu test` needs no AWS login: it applies the configuration against mocked providers and fails if
a paid extra slips in, a port opens to the internet or a password lands in a plain environment
variable (CI runs it with `tofu validate`, for this directory and `bootstrap/`, on every PR;
`tofu init -backend=false` is enough). Changing one of those on purpose means updating
[tests/dev_environment.tftest.hcl](tests/dev_environment.tftest.hcl) and the cost table above.

## Deploying a service

Each component is one ECS service with one container, defined in [services.tf](services.tf). An
image has to follow this contract:

| Service | Built from | Listens on | Gets (ECS secrets from SSM unless noted) |
|---|---|---|---|
| `db` | [db/](../../db/) | 5432 | `POSTGRES_PASSWORD`, `APP_DB_PASSWORD`, `TELEMETRY_DB_PASSWORD` |
| `broker` | [broker/](../../broker/) | 1883, 5672, 8082, 15672 | `BROKER_ADMIN_PASSWORD`, `BROKER_SERVICES_PASSWORD`, `BROKER_DEVICE_PASSWORD` |
| `api` | `backend/` ([Dockerfile](../../backend/Dockerfile)) | 8081 (`ASPNETCORE_HTTP_PORTS`), routes under `/api` | `ConnectionStrings__App`, `ConnectionStrings__Telemetry` (Npgsql), `Broker__Url` (amqp://), `Jwt__SecretKey`, `Seed__AdminPassword`; plain env `Seed__AdminEmail` (`admin_email`) |
| `ingest` | repository root, [backend/Dockerfile.ingest](../../backend/Dockerfile.ingest) | nothing | `TELEMETRY_DB_URL` (postgresql://), `BROKER_URL` (amqp://) |
| `ai` | `ai/` | 8090 (`PORT`), internal only | `TELEMETRY_DB_URL`, `BROKER_URL`; plain env `MODELS_BUCKET`, `AWS_REGION` |
| `frontend` | `frontend/` ([Dockerfile](../../frontend/Dockerfile)) | 8080, serves the SPA, calls the API at `/api` (same origin, no CORS) | — |

Every service reaches Postgres at `127.0.0.1:5432` and the broker at `127.0.0.1:5672` (host
networking). The connection strings already contain the generated passwords.

To ship a new version, push the image under the same tag and restart the service:

```bash
docker build -t "$REGISTRY/enviromapper/api:latest" ../../backend
docker push "$REGISTRY/enviromapper/api:latest"
# ingest is built from the repository root (it embeds the telemetry schema and migrations):
#   docker build -f ../../backend/Dockerfile.ingest -t "$REGISTRY/enviromapper/ingest:latest" ../..
aws ecs update-service --cluster enviromapper-dev --service api --force-new-deployment
```

The first time, also add the service to `running_services` in `terraform.tfvars` and run
`tofu apply` — until then it exists with a desired count of 0. A deployment stops the old task
before starting the new one (host networking can't run both on the same ports), so each restart
means a few seconds of downtime for that service. Automating this in GitHub Actions is still to do.

## Connecting

| What | How |
|---|---|
| App and API | `tofu output app_url` — the API is `<app_url>/api/...` |
| Devices, simulator | MQTT over WebSocket: `tofu output mqtt_websocket_url`, user `device`, password from `tofu output -raw device_password_command` (run the printed command). Simulator settings: [ai/.env.example](../../ai/.env.example) |
| Database, broker UI, AMQP | Session Manager tunnel, e.g. `tofu output -json port_forward_commands`, then `localhost:5432` / `http://localhost:15672` |
| Web app sign-in | `admin_email` (default `admin@enviromapper.local`), password: `aws ssm get-parameter --region <region> --name /enviromapper/dev/api/admin-password --with-decryption --query Parameter.Value --output text` |
| Passwords | `aws ssm get-parameters-by-path --path /enviromapper/dev --recursive --with-decryption --query "Parameters[].[Name,Value]" --output table` |
| Shell in a container | `aws ecs execute-command --cluster enviromapper-dev --task <task id> --container db --interactive --command "psql -U postgres"` |
| Logs | `aws logs tail /ecs/enviromapper-dev/broker --follow` |
| Shell on the instance | `aws ssm start-session --target $(tofu output -raw instance_id)` |

Plain MQTT on port 1883 (no TLS) is closed unless you list your address in `mqtt_allowed_cidrs`.

## Working as a team

[bootstrap/](bootstrap/) is a separate configuration, applied once by whoever owns the AWS account.
It creates the S3 bucket for the shared state, an IAM user for every team member and the monthly
budget alert. It is separate so that `tofu destroy` here never removes anyone's access, the state
itself or the cost alerts.

| What | Details |
|---|---|
| State bucket | versioned, encrypted, private, TLS-only; `prevent_destroy`; locking with a lock file (`use_lockfile`) |
| Team | IAM group `enviromapper-team` with `team_policy_arns` (AdministratorAccess by default), one IAM user per entry in `team_members`, console password changed at the first sign-in |
| Budget | account-wide monthly cost budget (25 USD by default), e-mails at 50 % and 100 % actual and 100 % forecast |

```bash
cd infra/terraform/bootstrap
aws login                                      # the account owner (root only this once is fine)
cp terraform.tfvars.example terraform.tfvars   # team members and budget e-mails (git-ignored)

tofu init
tofu apply
tofu output -raw backend_config > ../backend.hcl   # commit this file, it holds no secrets
tofu output console_sign_in_url
tofu output -json initial_passwords                # hand each one over privately
```

If you run it as the account's root user, list yourself in `team_members` too and use that IAM
user from then on. Everyone then signs in at the console URL, sets a new password (turn on MFA in
the IAM console while there), runs `aws login` and follows [First deployment](#first-deployment)
from `tofu init`. Adding or removing someone later means editing `team_members` and running
`tofu apply` in `bootstrap/` again.

The state of `bootstrap/` stays local on the owner's machine and holds the initial passwords, so
never commit it. The state bucket keeps old versions of `dev.tfstate` for 90 days, so a broken
apply can be rolled back from the S3 console.

## Maintenance

- **Newer ECS AMI or changed user data:** `tofu apply -replace=aws_instance.main`. The data volume
  is detached cleanly and attached to the new instance, which keeps the Elastic IP; the services
  restart after a few minutes.
- **Restore the data:** create a volume from one of the daily snapshots (EC2 → Snapshots) in the
  same availability zone and swap it in for `aws_ebs_volume.data` with `tofu import`.
- **Rotate a password:** `tofu apply -replace='random_password.service["broker-device"]'`, then
  restart the services that use it. Database passwords are set on the first start only — change them
  in Postgres too (`ALTER ROLE ... PASSWORD`).

## Tear down

`tofu destroy` removes everything except a final snapshot of the data volume (delete it in EC2 →
Snapshots when it's no longer needed) and what `bootstrap/` created. CloudFront takes a few minutes
to disable and delete.

## Design decisions

- **ECS on one EC2 instance, not Fargate:** about half the price for always-on containers, and the
  databases get a real EBS disk instead of EFS. The trade-off is no high availability — one
  instance in one availability zone. The daily snapshots are the recovery plan, which is enough
  for a thesis.
- **Host networking:** on a single instance the services find each other on `127.0.0.1` without
  service discovery or extra network interfaces. In exchange two copies of a task can't run side by
  side, hence the stop-then-start deployments.
- **RabbitMQ instead of AWS IoT Core:** IoT Core is the managed IoT Hub equivalent, but it can't run
  locally. A RabbitMQ container is the same broker on a laptop and in AWS, gives MQTT to the devices
  and durable queues to the services in one component. Per-device isolation comes from topic
  permissions (`{client_id}`), see [broker/README.md](../../broker/README.md).
- **CloudFront instead of a load balancer:** free HTTPS without owning a domain, WebSocket support
  for MQTT, path routing to the three web ports, edge caching for the frontend. The security group
  accepts only CloudFront's address ranges. Those ranges are shared by every CloudFront customer, so
  anyone could point a distribution of their own at the instance: the public endpoints stay public,
  and nothing private (database, broker AMQP and UI) is in the allowed port range.
- **Public subnet, no NAT gateway:** the instance needs outbound internet for ECR, SSM and
  CloudWatch; a NAT gateway or VPC endpoints would cost more than the instance itself.
- **SSM Parameter Store instead of Secrets Manager:** free for standard parameters, and ECS reads
  both the same way.
- **Burstable credits `standard`:** a t3 instance that runs out of CPU credits slows down instead
  of adding charges.

Not covered yet: CI/CD deployments (a GitHub Actions OIDC role and workflow), a custom domain,
per-device broker credentials (the RabbitMQ HTTP auth backend against the device registry in the
application database), TLS on the direct MQTT port.
