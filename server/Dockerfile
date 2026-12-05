# VaultHawk Server — docker build -f server/Dockerfile -t vaulthawk-server .   (from the repository root)
# The build runs on the machine's own platform; the output is portable .NET, so one build serves x64 and ARM64 images.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY server/VaultHawk.Sync/VaultHawk.Sync.csproj server/VaultHawk.Sync/
COPY server/VaultHawk.Server/VaultHawk.Server.csproj server/VaultHawk.Server/
RUN dotnet restore server/VaultHawk.Server/VaultHawk.Server.csproj
COPY server/ server/
COPY src/VaultHawk.Desktop/Assets/vaulthawk.ico src/VaultHawk.Desktop/Assets/
RUN dotnet publish server/VaultHawk.Server/VaultHawk.Server.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0
LABEL org.opencontainers.image.title="VaultHawk Server" \
      org.opencontainers.image.description="Self-hosted, end-to-end encrypted sync and sharing server for the VaultHawk password manager, with a web panel." \
      org.opencontainers.image.vendor="Bytehawk Studio" \
      org.opencontainers.image.source="https://github.com/adamglassner/VaultHawk"
WORKDIR /app
COPY --from=build /app .
ENV VH_DATA=/data VH_PORT=8590
VOLUME /data
EXPOSE 8590
HEALTHCHECK --interval=30s --timeout=5s --start-period=15s CMD ["dotnet", "VaultHawkServer.dll", "--healthcheck"]
ENTRYPOINT ["dotnet", "VaultHawkServer.dll"]
