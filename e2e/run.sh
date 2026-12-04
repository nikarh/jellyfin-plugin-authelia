#!/usr/bin/env bash
# End-to-end tests: each build of the plugin installed in real Jellyfin servers (e2e/servers), logging
# users in through a real Authelia. Everything, the builds included, runs in containers, so the host
# only needs podman (rootless) or docker.
#
# Usage: e2e/run.sh [<jellyfin image tag>...]    (default: every server in e2e/servers)
# CONTAINER_ENGINE=docker picks docker when both are installed.
set -euo pipefail

cd "$(dirname "$0")/.."
root=$PWD
out=e2e/.out
engine=${CONTAINER_ENGINE:-$(command -v podman || command -v docker || true)}
[[ -n $engine ]] || { echo "neither podman nor docker found" >&2; exit 1; }

authelia_image=docker.io/authelia/authelia:4.39
builder_image=localhost/jellyfin-plugin-authelia-build
run_id=jpa-e2e-$$
containers=()
networks=()

cleanup() {
    ((${#containers[@]})) && "$engine" rm -f -v "${containers[@]}" >/dev/null 2>&1 || true
    ((${#networks[@]})) && "$engine" network rm "${networks[@]}" >/dev/null 2>&1 || true
    containers=() networks=()
}
trap cleanup EXIT

builder() {
    "$engine" run --rm -v "$root:/src:z" -v jellyfin-plugin-authelia-nuget:/root/.nuget/packages -w /src "$@"
}

# Servers to test: all, or the tags given on the command line.
servers=()
while read -r tag flavour; do
    [[ -z $tag || $tag == \#* ]] && continue
    if (($# == 0)) || [[ " $* " == *" $tag "* ]]; then
        servers+=("$tag $flavour")
    fi
done < e2e/servers
((${#servers[@]})) || { echo "no such server in e2e/servers: $*" >&2; exit 1; }

echo "==> Builder image"
"$engine" build -q -t "$builder_image" -f e2e/build.Containerfile e2e >/dev/null

echo "==> Unit tests and packages of every build, TLS certificates for Authelia"
# The builder deletes and opens up its own output: with rootful docker, its files belong to root.
builder "$builder_image" bash -euo pipefail -c '
    rm -rf e2e/.out
    trap "chmod -R a+rX /src/e2e/.out" EXIT
    for flavour in $(dotnet msbuild Authelia-Auth/Authelia-Auth.csproj -nologo -getProperty:JellyfinVersions | tr ";" " "); do
        echo "--> Jellyfin $flavour"
        dotnet test Authelia-Auth.sln -nologo -v q -c Release -p:JellyfinVersion=$flavour -p:RestoreLockedMode=true
    done
    python3 build_plugin.py --output e2e/.out/plugins
    # Unpacked as Jellyfin installs a plugin from its catalog: into a directory of its own.
    for zip in e2e/.out/plugins/*.zip; do
        version=$(basename "$zip" .zip) && version=${version#authelia-authentication_}
        mkdir -p "e2e/.out/unpacked/$version"
        unzip -q "$zip" -d "e2e/.out/unpacked/$version/Authelia-Auth_$version"
    done
    dotnet build Authelia-Auth.E2E -nologo -v q -c Release -p:RestoreLockedMode=true

    mkdir -p e2e/.out/tls && cd e2e/.out/tls
    openssl req -x509 -newkey rsa:2048 -nodes -days 2 -subj "/CN=Authelia E2E Root CA" \
        -addext basicConstraints=critical,CA:TRUE -addext keyUsage=critical,keyCertSign,cRLSign \
        -keyout ca.key -out ca.pem 2>/dev/null
    openssl req -newkey rsa:2048 -nodes -subj "/CN=auth.example.test" -keyout server.key -out server.csr 2>/dev/null
    printf "subjectAltName=DNS:auth.example.test\nextendedKeyUsage=serverAuth\n" > server.ext
    openssl x509 -req -in server.csr -CA ca.pem -CAkey ca.key -CAcreateserial -days 2 \
        -extfile server.ext -out server.pem 2>/dev/null
    chmod 644 server.key
'

results=()
failed=0
for server in "${servers[@]}"; do
    read -r tag flavour <<< "$server"
    zip=$(ls "$out"/plugins/authelia-authentication_*."$(awk -F. '{print $1 * 100 + $2}' <<< "$flavour")".zip)
    version=$(basename "$zip" .zip | sed 's/^authelia-authentication_//')
    echo "==> Jellyfin $tag with the $flavour build ($version)"

    network=$run_id-${tag//./-}
    authelia=$network-authelia
    jellyfin=$network-jellyfin
    "$engine" network create "$network" >/dev/null
    networks+=("$network")

    containers+=("$authelia")
    "$engine" run -d --name "$authelia" --network "$network" --network-alias auth.example.test \
        -v "$root/e2e/authelia:/config:ro,z" -v "$root/$out/tls:/tls:ro,z" "$authelia_image" >/dev/null

    containers+=("$jellyfin")
    "$engine" create --name "$jellyfin" --network "$network" --network-alias jellyfin.example.test \
        "docker.io/jellyfin/jellyfin:$tag" >/dev/null
    "$engine" cp "$out/unpacked/$version" "$jellyfin:/config/plugins"
    "$engine" start "$jellyfin" >/dev/null

    if builder --network "$network" \
        -e JELLYFIN_URL=http://jellyfin.example.test:8096 \
        -e JELLYFIN_PUBLIC_URL=https://jellyfin.example.test \
        -e AUTHELIA_URL=https://auth.example.test:9091 \
        -e AUTHELIA_ROOT_CA_FILE=/src/$out/tls/ca.pem \
        -e EXPECTED_PLUGIN_VERSION="$version" \
        "$builder_image" dotnet test Authelia-Auth.E2E -nologo -c Release --no-build \
            --logger "console;verbosity=normal"; then
        results+=("PASS  Jellyfin $tag  plugin $version")
    else
        failed=1
        results+=("FAIL  Jellyfin $tag  plugin $version")
        echo "--- Jellyfin log (tail)"
        "$engine" logs --tail 60 "$jellyfin" 2>&1 || true
        echo "--- Authelia log (tail)"
        "$engine" logs --tail 30 "$authelia" 2>&1 || true
    fi
    cleanup
done

echo
printf '%s\n' "${results[@]}"
exit "$failed"
