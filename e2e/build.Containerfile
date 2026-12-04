# Builds and unit-tests every flavour of the plugin and packages it, so that nothing but a container
# engine is needed on the host. The .NET 10 SDK compiles the net9.0 flavour too; the .NET 9 runtimes
# are only there to run its unit tests.
FROM mcr.microsoft.com/dotnet/sdk:10.0
COPY --from=mcr.microsoft.com/dotnet/aspnet:9.0 /usr/share/dotnet/shared /usr/share/dotnet/shared
RUN apt-get update \
    && apt-get install -y --no-install-recommends openssl python3 python3-yaml unzip \
    && rm -rf /var/lib/apt/lists/*
ENV DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
