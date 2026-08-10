FROM mcr.microsoft.com/dotnet/runtime:9.0 AS base
USER $APP_UID
WORKDIR /app

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Metriquee.WorkerService/Metriquee.WorkerService.csproj", "Metriquee.WorkerService/"]
COPY ["Metriquee.Shared/Metriquee.Shared.csproj", "Metriquee.Shared/"]
RUN dotnet restore "Metriquee.WorkerService/Metriquee.WorkerService.csproj"
COPY . .
WORKDIR "/src/Metriquee.WorkerService"
RUN dotnet build "./Metriquee.WorkerService.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Metriquee.WorkerService.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final

# The build this image is, for `docker exec worker-service env | grep METRIQUEE`.
# Defaults keep a local build honest about being unreleased.
ARG APP_VERSION=0.0.0-dev
ARG GIT_SHA=unknown
ENV METRIQUEE_VERSION=${APP_VERSION} \
    METRIQUEE_REVISION=${GIT_SHA}

WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Metriquee.WorkerService.dll"]
