FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/StormConnect.Protocol/ src/StormConnect.Protocol/
COPY src/StormConnect.Relay/ src/StormConnect.Relay/
RUN dotnet publish src/StormConnect.Relay/StormConnect.Relay.csproj -c Release -o /app/publish --no-self-contained

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
RUN apt-get update && apt-get install -y --no-install-recommends curl && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .
USER app
ENV STORM_RELAY_PORT=7443
ENV STORM_RELAY_UDP_PORT=7444
EXPOSE 7443 7444/udp
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s --retries=3 \
  CMD curl -fsS http://127.0.0.1:7443/health || exit 1
ENTRYPOINT ["dotnet", "StormConnect.Relay.dll"]
