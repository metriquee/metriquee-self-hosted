FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["global.json", "./"]
COPY ["Metriquee.IngestApi/Metriquee.IngestApi.csproj", "Metriquee.IngestApi/"]
COPY ["Metriquee.Shared/Metriquee.Shared.csproj", "Metriquee.Shared/"]
RUN dotnet restore "Metriquee.IngestApi/Metriquee.IngestApi.csproj"
COPY . .
WORKDIR "/src/Metriquee.IngestApi"
RUN dotnet publish "./Metriquee.IngestApi.csproj" -c $BUILD_CONFIGURATION -o /app/publish --no-restore /p:UseAppHost=false

# Chiseled Ubuntu: no shell, no package manager, runs as the non-root "app" user (uid 1654).
# The compose healthcheck therefore runs this binary with --healthcheck instead of curl.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled AS final

# The build this image is.
# Defaults keep a local build honest about being unreleased.
ARG APP_VERSION=0.0.0-dev
ARG GIT_SHA=unknown
ENV METRIQUEE_VERSION=${APP_VERSION} \
    METRIQUEE_REVISION=${GIT_SHA} \
    ASPNETCORE_HTTP_PORTS="8080;9090"

WORKDIR /app
COPY --from=build /app/publish .
# 8080: the service (health included). 9090: /metrics, internal only (never published or proxied).
EXPOSE 8080 9090
ENTRYPOINT ["dotnet", "Metriquee.IngestApi.dll"]
