# Composable engine: Apache Spark 4 with Spark Connect (gRPC :15002) and the Iceberg runtime + Azure/GCS file IO,
# so Spark reads Iceberg REST catalogs (Unity Catalog, Snowflake Horizon, BigLake) with vended credentials.
FROM apache/spark:4.0.1
USER root
ARG ICEBERG=1.10.2
RUN cd /opt/spark/jars \
 && for a in iceberg-spark-runtime-4.0_2.13 iceberg-azure-bundle iceberg-gcp-bundle; do \
      curl -fsSLO https://repo1.maven.org/maven2/org/apache/iceberg/$a/$ICEBERG/$a-$ICEBERG.jar; done \
 && ls /opt/spark/jars | grep -E "iceberg|connect" 
USER spark
ENV SPARK_NO_DAEMONIZE=1
EXPOSE 15002 4040
CMD ["/opt/spark/sbin/start-connect-server.sh", \
     "--conf", "spark.sql.extensions=org.apache.iceberg.spark.extensions.IcebergSparkSessionExtensions", \
     "--conf", "spark.driver.memory=2g", \
     "--conf", "spark.connect.grpc.binding.port=15002"]
