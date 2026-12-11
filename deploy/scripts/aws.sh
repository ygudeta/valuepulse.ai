#!/usr/bin/env bash
# ValuePulse on AWS: one Ubuntu 24.04 EC2 instance, everything in Docker, at https://$DOMAIN (settings: see common.sh).
#   aws.sh up | redeploy | databases | signin-link | status | ssh | logs [service] | down   (fresh-data: DATA=snapshot only)
# Cost while it exists: r6i.xlarge (4 vCPU, 32 GB) ≈ $0.25/h (≈ $185/month if left on) + 128 GB gp3 + Elastic IP. Sign in first: aws login
. "$(dirname "$0")/lib-cloud.sh"
CLOUD=aws
export AWS_REGION="${AWS_REGION:-us-east-1}"; TYPE="${AWS_TYPE:-r6i.xlarge}"; NAME="vp-aws-test"; TAG="Key=app,Value=valuepulse"
if [ "$DRY_RUN" != 1 ]; then
  command -v aws >/dev/null || die "AWS CLI not found"
  aws sts get-caller-identity >/dev/null 2>&1 || die "Sign in first: aws login"
fi

instance() { aws ec2 describe-instances --filters "Name=tag:Name,Values=$NAME" "Name=instance-state-name,Values=pending,running,stopping,stopped" --query 'Reservations[0].Instances[0].InstanceId' --output text 2>/dev/null | grep -v None || true; }
vm_ip() { aws ec2 describe-addresses --filters "Name=tag:Name,Values=$NAME" --query 'Addresses[0].PublicIp' --output text 2>/dev/null | grep -v None || true; }
describe() { aws ec2 describe-instances --instance-ids "$(instance)" --query 'Reservations[0].Instances[0].[InstanceId,InstanceType,State.Name,PublicIpAddress]' --output table; }

create() {
  ensure_ssh_key
  [ -n "$(instance)" ] && { say "Instance $NAME exists"; return; }
  say "Key pair, security group (SSH from this computer only; web, mail, video open)"
  aws ec2 describe-key-pairs --key-names "$NAME" >/dev/null 2>&1 || aws ec2 import-key-pair --key-name "$NAME" --public-key-material "fileb://$SSH_KEY.pub" --tag-specifications "ResourceType=key-pair,Tags=[{$TAG}]" >/dev/null
  vpc="$(aws ec2 describe-vpcs --filters Name=isDefault,Values=true --query 'Vpcs[0].VpcId' --output text)"
  [ "$vpc" != None ] || die "no default VPC in $AWS_REGION"
  sg="$(aws ec2 describe-security-groups --filters "Name=group-name,Values=$NAME" "Name=vpc-id,Values=$vpc" --query 'SecurityGroups[0].GroupId' --output text)"
  if [ "$sg" = None ]; then
    sg="$(aws ec2 create-security-group --group-name "$NAME" --description "ValuePulse VM" --vpc-id "$vpc" --tag-specifications "ResourceType=security-group,Tags=[{$TAG}]" --query GroupId --output text)"
    aws ec2 authorize-security-group-ingress --group-id "$sg" --ip-permissions \
      "IpProtocol=tcp,FromPort=22,ToPort=22,IpRanges=[{CidrIp=$(my_ip)/32}]" \
      "IpProtocol=tcp,FromPort=80,ToPort=80,IpRanges=[{CidrIp=0.0.0.0/0}]" "IpProtocol=tcp,FromPort=443,ToPort=443,IpRanges=[{CidrIp=0.0.0.0/0}]" \
      "IpProtocol=tcp,FromPort=25,ToPort=25,IpRanges=[{CidrIp=0.0.0.0/0}]" "IpProtocol=udp,FromPort=10000,ToPort=10000,IpRanges=[{CidrIp=0.0.0.0/0}]" >/dev/null
  fi
  ami="$(aws ssm get-parameter --name /aws/service/canonical/ubuntu/server/24.04/stable/current/amd64/hvm/ebs-gp3/ami-id --query Parameter.Value --output text)"
  say "Instance $NAME: Ubuntu 24.04 ($ami), $TYPE, 128 GB gp3"
  id="$(aws ec2 run-instances --image-id "$ami" --instance-type "$TYPE" --key-name "$NAME" --security-group-ids "$sg" \
    --block-device-mappings 'DeviceName=/dev/sda1,Ebs={VolumeSize=128,VolumeType=gp3,DeleteOnTermination=true}' \
    --user-data "#cloud-config
system_info:
  default_user:
    name: $VM_USER
    groups: [adm, sudo]
    sudo: [\"ALL=(ALL) NOPASSWD:ALL\"]
    shell: /bin/bash
    lock_passwd: true" \
    --tag-specifications "ResourceType=instance,Tags=[{Key=Name,Value=$NAME},{$TAG}]" "ResourceType=volume,Tags=[{$TAG}]" \
    --query 'Instances[0].InstanceId' --output text)"
  aws ec2 wait instance-running --instance-ids "$id"
  say "Elastic IP"
  alloc="$(aws ec2 allocate-address --domain vpc --tag-specifications "ResourceType=elastic-ip,Tags=[{Key=Name,Value=$NAME},{$TAG}]" --query AllocationId --output text)"
  aws ec2 associate-address --instance-id "$id" --allocation-id "$alloc" >/dev/null
  ip="$(vm_ip)"; for i in $(seq 1 30); do ssh_vm "$ip" true 2>/dev/null && break; sleep 10; done
}

destroy() {
  id="$(instance)"
  if [ -n "$id" ]; then say "Terminating $id"; aws ec2 terminate-instances --instance-ids "$id" >/dev/null; aws ec2 wait instance-terminated --instance-ids "$id"; fi
  alloc="$(aws ec2 describe-addresses --filters "Name=tag:Name,Values=$NAME" --query 'Addresses[0].AllocationId' --output text 2>/dev/null)"
  [ "$alloc" != None ] && [ -n "$alloc" ] && { say "Releasing Elastic IP"; aws ec2 release-address --allocation-id "$alloc"; }
  sg="$(aws ec2 describe-security-groups --filters "Name=group-name,Values=$NAME" --query 'SecurityGroups[0].GroupId' --output text 2>/dev/null)"
  [ "$sg" != None ] && [ -n "$sg" ] && { say "Deleting security group"; aws ec2 delete-security-group --group-id "$sg" || true; }
  aws ec2 delete-key-pair --key-name "$NAME" >/dev/null 2>&1 || true
  say "AWS resources removed"
}
main "$@"
