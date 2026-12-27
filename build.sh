#!/bin/sh
# Runs the tests and builds dist/catfin_<version>.zip. Needs only Docker.
set -eu
cd "$(dirname "$0")"
name=Jellyfin.Plugin.CatFin
version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$name/$name.csproj")
docker run --rm --user "$(id -u):$(id -g)" -e HOME=/tmp -v "$PWD:/src" -w /src -e NUGET_PACKAGES=/src/.nuget -e DOTNET_CLI_TELEMETRY_OPTOUT=1 \
  -e DOTNET_NOLOGO=1 mcr.microsoft.com/dotnet/sdk:10.0 sh -euc "
    dotnet test $name.Tests -v quiet
    dotnet publish $name -c Release -o /tmp/out -v quiet
    mkdir -p dist && cp /tmp/out/$name.dll dist/"
rm -f "dist/catfin_$version.zip"
(cd dist && zip -q "catfin_$version.zip" "$name.dll")
ls -l dist
