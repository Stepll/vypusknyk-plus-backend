# ---- build stage ----
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /source

# Copy project files first for layer caching of restore
COPY VypusknykPlus.sln .
COPY src/VypusknykPlus.Api/VypusknykPlus.Api.csproj                      src/VypusknykPlus.Api/
COPY src/VypusknykPlus.Application/VypusknykPlus.Application.csproj      src/VypusknykPlus.Application/

# Restore only API (and its Application dependency) — avoids restoring test packages
RUN dotnet restore src/VypusknykPlus.Api/VypusknykPlus.Api.csproj

# Copy full source and publish
COPY src/ src/
RUN dotnet publish src/VypusknykPlus.Api/VypusknykPlus.Api.csproj \
    -c Release -o /app/publish --no-restore

# ---- runtime stage ----
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# curl is needed by HEALTHCHECK: the aspnet:8.0 image ships neither curl nor wget
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*

# Non-root user for security
RUN addgroup --system appgroup && adduser --system --ingroup appgroup appuser

COPY --from=build /app/publish .

RUN mkdir -p logs && chown -R appuser:appgroup /app

USER appuser

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=10s --start-period=60s --retries=3 \
    CMD curl -fsS http://localhost:8080/healthz || exit 1

ENTRYPOINT ["dotnet", "VypusknykPlus.Api.dll"]
