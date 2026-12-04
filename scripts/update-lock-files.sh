#!/usr/bin/env bash
# Regenerates every NuGet lock file: the plugin's and the unit tests' once per Jellyfin version
# (packages.<version>.lock.json), the end-to-end tests' once. Run it after changing a package reference;
# builds restore in locked mode and fail until the lock files match.
#
# With the .NET 10 SDK installed: scripts/update-lock-files.sh
# Without, in the build container of e2e/run.sh:
#   podman run --rm -v "$PWD:/src:z" -w /src localhost/jellyfin-plugin-authelia-build scripts/update-lock-files.sh
set -euo pipefail

cd "$(dirname "$0")/.."
for version in $(dotnet msbuild Authelia-Auth/Authelia-Auth.csproj -nologo -getProperty:JellyfinVersions | tr ';' ' '); do
    dotnet restore Authelia-Auth.sln -nologo --force-evaluate -p:JellyfinVersion="$version"
done
dotnet restore Authelia-Auth.E2E -nologo --force-evaluate
