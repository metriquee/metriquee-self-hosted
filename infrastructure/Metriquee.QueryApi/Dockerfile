FROM mcr.microsoft.com/dotnet/aspnet:9.0 AS base
USER root
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl \
    && rm -rf /var/lib/apt/lists/*
USER $APP_UID
WORKDIR /app
EXPOSE 8080

FROM mcr.microsoft.com/dotnet/sdk:9.0 AS build
ARG BUILD_CONFIGURATION=Release
WORKDIR /src
COPY ["Metriquee.QueryApi/Metriquee.QueryApi.csproj", "Metriquee.QueryApi/"]
RUN dotnet restore "Metriquee.QueryApi/Metriquee.QueryApi.csproj"
COPY . .
WORKDIR "/src/Metriquee.QueryApi"
RUN dotnet build "./Metriquee.QueryApi.csproj" -c $BUILD_CONFIGURATION -o /app/build

FROM build AS publish
ARG BUILD_CONFIGURATION=Release
RUN dotnet publish "./Metriquee.QueryApi.csproj" -c $BUILD_CONFIGURATION -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "Metriquee.QueryApi.dll"]
