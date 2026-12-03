FROM trinodb/trino:484
COPY config.properties jvm.config /etc/trino/
USER root
RUN mkdir -p /etc/trino/catalog && chown -R trino:trino /etc/trino/catalog
USER trino
