# Multi-stage Dockerfile for Anela Heblo
# Builds React frontend and ASP.NET Core backend into single container

# Stage 1: Build React Frontend
FROM node:20-alpine AS frontend-build
WORKDIR /app/frontend

# Accept build arguments for React environment variables.
# REACT_APP_API_URL is intentionally empty: runtimeConfig.ts falls back to
# window.location.origin when empty, so the same image serves frontend + API from one
# host in stg/prod. A truthy default (e.g. http://localhost:8080) gets baked into the
# bundle and ships to users, causing ERR_CONNECTION_REFUSED in their browsers.
ARG REACT_APP_API_URL=
ARG REACT_APP_USE_MOCK_AUTH=true
ARG REACT_APP_AZURE_CLIENT_ID=
ARG REACT_APP_AZURE_AUTHORITY=
ARG REACT_APP_AZURE_BACKEND_CLIENT_ID=
ARG REACT_APP_AZURE_TENANT_ID=
ARG REACT_APP_AI_CONNECTION_STRING=

# Set environment variables for React build
ENV REACT_APP_API_URL=$REACT_APP_API_URL
ENV REACT_APP_USE_MOCK_AUTH=$REACT_APP_USE_MOCK_AUTH
ENV REACT_APP_AZURE_CLIENT_ID=$REACT_APP_AZURE_CLIENT_ID
ENV REACT_APP_AZURE_AUTHORITY=$REACT_APP_AZURE_AUTHORITY
ENV REACT_APP_AZURE_BACKEND_CLIENT_ID=$REACT_APP_AZURE_BACKEND_CLIENT_ID
ENV REACT_APP_AZURE_TENANT_ID=$REACT_APP_AZURE_TENANT_ID
ENV REACT_APP_AI_CONNECTION_STRING=$REACT_APP_AI_CONNECTION_STRING

# Copy package files and install all dependencies (needed for build)
COPY frontend/package*.json ./
RUN npm install --legacy-peer-deps

# Copy frontend source and build
COPY frontend/ ./
RUN npm run build

# Stage 2: Build ASP.NET Core Backend
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS backend-build
WORKDIR /src

# Copy all backend files at once
COPY Anela.Heblo.sln ./
COPY backend/ ./backend/
# Process docs are embedded into Anela.Heblo.Application (see its csproj)
COPY docs/processes/ ./docs/processes/

# Clear NuGet cache and restore with rebuild
RUN dotnet nuget locals all --clear
RUN dotnet restore Anela.Heblo.sln \
    --verbosity normal \
    --force \
    --no-cache

# Build and publish (with restore to be safe)
RUN dotnet publish backend/src/Anela.Heblo.API/Anela.Heblo.API.csproj \
    -c Release \
    -o /app/publish \
    --force

# Stage 3: Runtime - ASP.NET Core serving React + API
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app

# Install system dependencies (libfontconfig1 + libfreetype6 required by SkiaSharp)
RUN apt-get update && apt-get install -y \
    tzdata \
    curl \
    wget \
    libfontconfig1 \
    libfreetype6 \
    && ln -sf /usr/share/zoneinfo/Europe/Prague /etc/localtime \
    && echo "Europe/Prague" > /etc/timezone \
    && apt-get clean && rm -rf /var/lib/apt/lists/*

# Install Node.js and Plaud CLI (@plaud-ai/cli is a Node.js tool).
# The CLI version is pinned on purpose: an unpinned install made the version in the image depend on
# when the Docker layer cache was last rebuilt (Plaud ingest incident 2026-12-09). Bump
# PLAUD_CLI_VERSION deliberately, and test the new version on staging first (recent/files output
# format, token file handling). `plaud version` fails the build if the CLI is missing or broken;
# it also makes a short (2 s) update check and exits 0 even when a newer version exists.
# The ARG is declared in this (runtime) stage; an ARG from another stage is not visible here.
ARG PLAUD_CLI_VERSION=0.3.20
RUN curl -fsSL https://deb.nodesource.com/setup_20.x | bash - \
    && apt-get install -y nodejs \
    && npm install -g @plaud-ai/cli@${PLAUD_CLI_VERSION} \
    && plaud version \
    && apt-get clean && rm -rf /var/lib/apt/lists/*

# Copy published backend
COPY --from=backend-build /app/publish ./

# Copy built React frontend to wwwroot (ASP.NET Core serves static files)
COPY --from=frontend-build /app/frontend/build ./wwwroot

# Configure ASP.NET Core
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
ENV TZ=Europe/Prague

# Create non-root user for security
RUN adduser --disabled-password --gecos "" --uid 1001 appuser
RUN chown -R appuser:appuser /app

USER appuser

# Health check
HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
    CMD curl -f http://localhost:8080/health || exit 1

# Expose port
EXPOSE 8080

# Start the application
ENTRYPOINT ["dotnet", "Anela.Heblo.API.dll"]