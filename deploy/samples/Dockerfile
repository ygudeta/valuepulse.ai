# Sample-database loader for setup.sh --with-samples (compose service samples-loader, profile "tools").
# The Docker CLI is included because load_bird.py bulk-loads MySQL and SQL Server through files copied into those
# containers (docker cp); compose mounts the Docker socket for that.
FROM docker:27.5.1-cli AS dockercli

FROM python:3.12-slim
COPY --from=dockercli /usr/local/bin/docker /usr/local/bin/docker
RUN pip install --no-cache-dir psycopg2-binary==2.9.10 pymysql==1.1.1 python-tds==1.16.0 oracledb==2.5.1
WORKDIR /app
COPY load_bird.py seed_decisioniq.py load_samples.py ./
ENTRYPOINT ["python", "-u", "/app/load_samples.py"]
