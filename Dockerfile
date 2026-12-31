# syntax=docker/dockerfile:1
# Build stage: restore, then publish a self-contained-in-SDK release build.
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

# Copy only the project files first so a code change does not invalidate the restore layer.
COPY ShopDeskDashboard.sln ./
COPY src/ShopDesk.Dashboard/ShopDesk.Dashboard.csproj src/ShopDesk.Dashboard/
COPY tests/ShopDesk.Dashboard.Tests/ShopDesk.Dashboard.Tests.csproj tests/ShopDesk.Dashboard.Tests/
RUN dotnet restore ShopDeskDashboard.sln

COPY . .
RUN dotnet publish src/ShopDesk.Dashboard/ShopDesk.Dashboard.csproj \
        --configuration Release \
        --output /app/publish \
        /p:UseAppHost=false

# Runtime stage: ASP.NET Core runtime only, non-root, with a health check.
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

ARG APP_UID=1654
ENV ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_RUNNING_IN_CONTAINER=true \
    DOTNET_NOLOGO=true \
    ConnectionStrings__Default="Data Source=/app/data/dashboard.db"

# libsqlite3-0 is the OS SQLite the app uses instead of the bundled native build
# (the bundled SQLitePCLRaw.lib.e_sqlite3 has an open advisory with no patched release).
# tzdata is what makes Shop:TimeZone resolve inside the container; without it every
# date falls back to UTC.
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl libsqlite3-0 tzdata \
    && rm -rf /var/lib/apt/lists/* \
    && ln -sf "$(ls /usr/lib/*/libsqlite3.so.0 | head -1)" /usr/lib/libsqlite3.so \
    && mkdir -p /app/data \
    && chown -R ${APP_UID}:${APP_UID} /app

COPY --from=build --chown=${APP_UID}:${APP_UID} /app/publish ./

USER ${APP_UID}
EXPOSE 8080

HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
    CMD curl -fsS http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["dotnet", "ShopDesk.Dashboard.dll"]
