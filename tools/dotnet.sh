#!/bin/sh
# Runs the .NET 10 SDK in Docker, for machines without it. Example: sh tools/dotnet.sh test
# The Docker socket is shared because the tests start a temporary PostgreSQL container.
export MSYS_NO_PATHCONV=1
root=$(cd "$(dirname "$0")/.." && (pwd -W 2>/dev/null || pwd))
docker start portfolio-build >/dev/null 2>&1 || docker run -d --name portfolio-build -v "$root:/src" -w /src \
  -v portfolio-nuget:/root/.nuget -v portfolio-artifacts:/artifacts -v //var/run/docker.sock:/var/run/docker.sock \
  -e UseArtifactsOutput=true -e ArtifactsPath=/artifacts -e CONTRACT_PATH=/src/web/openapi.json \
  -e DOTNET_CLI_TELEMETRY_OPTOUT=1 -e DOTNET_NOLOGO=1 -e TESTCONTAINERS_HOST_OVERRIDE=host.docker.internal \
  mcr.microsoft.com/dotnet/sdk:10.0 sleep infinity >/dev/null || exit 1
exec docker exec -e TEST_DATABASE_DIRECT=1 -e UPDATE_CONTRACT="$UPDATE_CONTRACT" portfolio-build dotnet "$@"
