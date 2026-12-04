---
title: AWS
description: Deploy and operate a ValuePulse environment on AWS with scripts/aws.sh — prerequisites, commands, resources created, cost, teardown, troubleshooting and the recommended production architecture.
---
`deploy/scripts/aws.sh` creates one Ubuntu 24.04 EC2 instance with an Elastic IP in the region's default VPC and runs
ValuePulse on it in Docker. Read [Environments](environments.md) first if you run more than one environment.

## Prerequisites

- **AWS CLI v2**, signed in (`aws login`, SSO or another credential method). The script runs
  `aws sts get-caller-identity` and stops with "Sign in first: aws login" if it fails. Use an IAM identity with EC2
  and SSM Parameter Store read permissions, not the account root user.
- **A default VPC** in the region. The script stops with `no default VPC in <region>` otherwise.
- **vCPU quota:** the "Running On-Demand Standard (A, C, D, H, I, M, R, T, Z) instances" quota must allow at least 4
  more vCPUs (`r6i.xlarge`). New accounts sometimes start with a low limit; request an increase in Service Quotas.
- **DNS** for your `ROOT_DOMAIN` (see [DNS records](#dns-records)).
- **Workstation tools and repository access** as in [Environments](environments.md#known-limitations-of-the-kit-for-multiple-environments).
- **Sign-in redirect URIs** for `https://aws.example.com/signin-google` (plus the authorized origin) and
  `https://aws.example.com/signin-microsoft`.

## Settings

| Variable | Default | Meaning |
|---|---|---|
| `AWS_REGION` | `us-east-1` | Region (exported for every `aws` call) |
| `AWS_TYPE` | `r6i.xlarge` | Instance type (4 vCPU, 32 GB) |
| `ROOT_DOMAIN` | — set it | App address is `aws.<ROOT_DOMAIN>` |

The resource name `vp-aws-test` is fixed in the script. Separate environments by AWS account (recommended) or by
region.

## Commands

| Command | What it does |
|---|---|
| `scripts/aws.sh up` | Creates the instance if none named `vp-aws-test` is pending, running, stopping or stopped (reuses it otherwise), sets DNS in the background, generates settings, snapshots local data if none is saved, bundles, copies, builds and starts. First run ≈30 minutes, plus ≈30–45 minutes of sample database loading. |
| `scripts/aws.sh redeploy` | New code only; data kept. |
| `scripts/aws.sh fresh-data` | New local snapshot; **replaces** the instance's Postgres, ArangoDB and Qdrant data. Back up first. |
| `scripts/aws.sh databases` | Rebuilds the sample source databases. |
| `scripts/aws.sh status` | Instance id, type, state, public IP, and every container's state. |
| `scripts/aws.sh ssh` | SSH session as `vpadmin`. |
| `scripts/aws.sh logs [service]` | Last 200 log lines of all containers or one service. |
| `scripts/aws.sh down` | Terminates the instance, releases the Elastic IP, deletes the security group and key pair, removes or lists the DNS records. |

Commands other than `up` find the instance through the Elastic IP tagged `Name=vp-aws-test`; without it they stop with
"no VM: run up".

### What `up` creates

| Resource | Name / tag | Details |
|---|---|---|
| Key pair | `vp-aws-test` | Imported from `SSH_KEY.pub` |
| Security group | `vp-aws-test` (default VPC) | TCP 22 from the workstation's current public IP `/32`; TCP 80, 443, 25 and UDP 10000 from `0.0.0.0/0` |
| EC2 instance | `Name=vp-aws-test`, `app=valuepulse` | Latest Canonical Ubuntu 24.04 AMI (from the public SSM parameter), `$AWS_TYPE`, 128 GB gp3 root volume deleted on termination; cloud-init creates the `vpadmin` user with passwordless sudo |
| Elastic IP | `Name=vp-aws-test` | Associated with the instance |

The security group is created only if it doesn't exist; an existing group keeps its rules.

## DNS records

| Type | Name (relative to `ROOT_DOMAIN`) | Value |
|---|---|---|
| A | `aws` | Elastic IP |
| A | `meet.aws`, `mail.aws`, `trino.aws`, `spark.aws`, `airflow.aws` | Elastic IP |
| MX | `collabiq.aws` | `mail.aws.<ROOT_DOMAIN>`, priority 10 |

`scripts/dns.sh` creates them through the GoDaddy API when `local-dev/secrets/godaddy.env` exists; otherwise it prints
them for you to add (in Route 53 or any provider) and waits up to an hour for them to resolve.

## Cost

`r6i.xlarge` ≈ **$0.25 per hour** (≈ $185 per month if left on), plus the 128 GB gp3 volume and the Elastic IP (AWS
charges for public IPv4 addresses). Stopping the instance stops compute charges but the kit has no stop command; use
`down` for idle dev and UAT.

## Teardown

```bash
scripts/aws.sh down
```

Terminates the instance (and waits), releases the Elastic IP, deletes the security group and the key pair, then
removes or prints the DNS records. The root volume is deleted with the instance. Verify nothing is left:

```bash
aws ec2 describe-instances --filters Name=tag:Name,Values=vp-aws-test \
  --query 'Reservations[].Instances[].State.Name'
aws ec2 describe-addresses --filters Name=tag:Name,Values=vp-aws-test
```

## Troubleshooting

| Message or symptom | Cause and fix |
|---|---|
| `AWS CLI not found` / `Sign in first: aws login` | Install the CLI and sign in; check `aws sts get-caller-identity`. |
| `no default VPC in <region>` | Create a default VPC (`aws ec2 create-default-vpc`) or use a region that has one. |
| `VcpuLimitExceeded` on `run-instances` | Raise the On-Demand Standard vCPU quota. |
| `commit … isn't on GitHub yet: push it first` | Push the commit. |
| `DNS still doesn't resolve … after an hour` | Add or fix the records, then `redeploy`. |
| `… not answering yet (certificate may still be issuing)` | Wait for DNS; `scripts/aws.sh logs web`. |
| `API not healthy yet` | `scripts/aws.sh logs api`. |
| `Sample databases didn't finish loading` | `scripts/aws.sh databases`. |
| SSH times out | Your public IP changed. Add it: `aws ec2 authorize-security-group-ingress --group-id <sg> --protocol tcp --port 22 --cidr <your-ip>/32` (and revoke the old rule). |

The other messages are the same as on [Azure](azure.md#troubleshooting).

## Production hardening (recommended)

> **Guidance only.** Nothing in this section is created or run by `aws.sh` today. Build it with CloudFormation, CDK
> or Terraform.

- **Accounts:** one AWS account per environment in AWS Organizations, with budgets and SCPs.
- **Images:** build once in CI and push to **Amazon ECR** (one repository per image), tagged with the git SHA and the
  release tag; enable image scanning; deploy by digest.
- **Compute:** **ECS on Fargate** in private subnets. The API as a service with at least two tasks behind an
  **Application Load Balancer** (HTTPS with ACM certificates, idle timeout raised for long-lived chat and stream
  connections, optional AWS WAF). Internal services (SQLGlot, DecisionIQ, Gotenberg, Trino, Spark) as internal
  services reached through ECS Service Connect or Cloud Map.
- **Postgres:** **Amazon RDS for PostgreSQL** (Multi-AZ in prod, automated backups and point-in-time restore,
  encrypted, private).
- **ArangoDB and Qdrant:** tasks or EC2 instances with EBS/EFS storage, or the vendors' managed services; scheduled
  backups to S3.
- **Secrets:** **AWS Secrets Manager**, injected into task definitions as `secrets`; task roles instead of keys
  wherever AWS services are called. See [Secrets](secrets.md).
- **DNS:** Route 53 hosted zone per environment.
- **Pipeline:** GitHub Actions with OIDC to an IAM role per environment; GitHub Environments with required reviewers
  on `prod`; a **migrations step** as a one-off ECS task before the service update; **blue/green** with CodeDeploy
  for ECS (or ALB weighted target groups), keeping the previous task set for rollback. See
  [Releases](releases.md#production-hardening-recommended).
- **Observability:** CloudWatch Logs (awslogs driver), alarms on ALB 5xx and target health, RDS CPU and storage.
- **CollabIQ mail:** AWS blocks outbound port 25 by default; external delivery needs a relay such as Amazon SES with
  SPF/DKIM, which the kit does not configure.
