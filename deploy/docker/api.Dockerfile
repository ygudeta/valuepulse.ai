# ValuePulse API (.NET 9). Build context: backend/ of the repository.
#   default target: the API
#   --target migrations: the EF Core migrations as one idempotent SQL script, applied with psql (setup.sh runs it as the
#                        compose service "migrate"; safe to run on every update)
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
WORKDIR /src
COPY . .
RUN dotnet publish ValuePulse.Backend/ValuePulse.Backend.API.csproj -c Release -o /out /p:UseAppHost=false

FROM build AS migrations-sql
RUN dotnet tool install --global dotnet-ef --version 9.0.4
ENV PATH="$PATH:/root/.dotnet/tools"
RUN cd ValuePulse.Backend && dotnet ef migrations script --idempotent --no-build --configuration Release -o /migrations.sql

FROM postgres:17-bookworm AS migrations
COPY --from=migrations-sql /migrations.sql /migrations.sql
# PGHOST / PGUSER / PGPASSWORD / PGDATABASE come from compose
CMD ["sh", "-c", "psql -q -v ON_ERROR_STOP=1 -f /migrations.sql >/dev/null && echo 'database migrations applied'"]

FROM mcr.microsoft.com/dotnet/aspnet:9.0
RUN apt-get update && apt-get install -y --no-install-recommends curl git libgssapi-krb5-2 fontconfig && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /out .
ENV ASPNETCORE_URLS=http://+:8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DOTNET_gcServer=0
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=90s CMD curl -fsS http://localhost:8080/health || exit 1
ENTRYPOINT ["dotnet", "ValuePulse.Backend.API.dll"]
