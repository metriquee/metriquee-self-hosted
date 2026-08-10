FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS base
USER root
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
USER $APP_UID
WORKDIR /app
EXPOSE 8080
EXPOSE 8081

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Metriquee.IngestApi/Metriquee.IngestApi.csproj", "Metriquee.IngestApi/"]
COPY ["Metriquee.Shared/Metriquee.Shared.csproj", "Metriquee.Shared/"]
RUN dotnet restore "Metriquee.IngestApi/Metriquee.IngestApi.csproj"
COPY . .
WORKDIR "/src/Metriquee.IngestApi"
RUN dotnet build "./Metriquee.IngestApi.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Metriquee.IngestApi.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final

# The build this image is, for `docker exec ingest-api env | grep METRIQUEE`.
# Defaults keep a local build honest about being unreleased.
ARG APP_VERSION=0.0.0-dev
ARG GIT_SHA=unknown
ENV METRIQUEE_VERSION=${APP_VERSION} \
    METRIQUEE_REVISION=${GIT_SHA}

WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Metriquee.IngestApi.dll"]
