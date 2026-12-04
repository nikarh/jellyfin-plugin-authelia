# Authelia plugin for Jellyfin

[![License](https://img.shields.io/github/license/nikarh/jellyfin-plugin-authelia.svg)](https://github.com/nikarh/jellyfin-plugin-authelia)
[![GitHub Actions Build Status](https://github.com/nikarh/jellyfin-plugin-authelia/actions/workflows/release.yml/badge.svg)](https://github.com/nikarh/jellyfin-plugin-authelia/actions/workflows/release.yml)
[![Current Release](https://img.shields.io/github/release/nikarh/jellyfin-plugin-authelia.svg)](https://github.com/nikarh/jellyfin-plugin-authelia/releases)
[![Release RSS Feed](https://img.shields.io/badge/rss-releases-ffa500?logo=rss)](https://github.com/nikarh/jellyfin-plugin-authelia/releases.atom)
[![Main Commits RSS Feed](https://img.shields.io/badge/rss-commits-ffa500?logo=rss)](https://github.com/nikarh/jellyfin-plugin-authelia/commits/main.atom)


A plugin for Jellyfin that allows the use of [Authelia](https://www.authelia.com/) as an authentication and authorization backend.

## Description

Unlike the [SSO plugin](https://github.com/9p4/jellyfin-plugin-sso), this plugin uses [Authelia HTTP API](https://github.com/authelia/authelia/blob/master/api/openapi.yml).
The benefit of that approach is a native Jellyfin form and API for authentication. This means that any existing Jellyfin client should work with this plugin.
The main drawback of this approach is that only username+password authentication is supported (no 2FA).

The plugin will automatically create a new Jellyfin user upon successful authentication. Any valid Authelia user can log in to Jellyfin.

## Jellyfin versions

Every release is built once per range of Jellyfin versions, and Jellyfin installs the right build from the plugin repository by itself:

| Jellyfin      | Plugin version of release 1.0.N |
|---------------|---------------------------------|
| 10.11         | 1.0.N.1011                      |
| 12.0 – 12.3   | 1.0.N.1200                      |
| 12.4 and up   | 1.0.N.1204                      |

A plugin can't load on a Jellyfin older than the one it was compiled against, so each build is compiled against the oldest Jellyfin of its range (see [Directory.Build.props](./Directory.Build.props)).

## Username case sensitivity

Jellyfin treats usernames as **case-insensitive**: `Alice` and `alice` are the same Jellyfin account, and two users that differ only by capitalization cannot exist.

Authelia treats usernames as **case-sensitive**. Jellyfin stores each user under the casing they were created with, so the plugin authenticates using that stored username rather than whatever was typed:

1. The first login must use the exact casing Authelia expects. It creates the Jellyfin user (when enabled) under that same casing.
2. Every later login reuses it. Once Jellyfin holds `test`, signing in as `TEST`, `Test` or `test` all authenticate against Authelia as `test`.

A Jellyfin user's name is therefore the Authelia identity it logs in as, and renaming one in Jellyfin re-points it at the Authelia user of that name.

Two Authelia users whose names differ only by case cannot have separate Jellyfin accounts, since Jellyfin itself cannot store both.

## Usage

1. Add `https://raw.githubusercontent.com/nikarh/jellyfin-plugin-authelia/main/manifest.json` as a new Jellyfin plugin repository
2. Install the `Authelia Authentication` plugin from the catalog
3. Configure the plugin by entering the URL of your Authelia server (can be either private or public), and a URL of your Jellyfin installation used in the Authelia `configuration.yml` rule.

## Authelia configuration

This plugin uses `/api/authz/auth-request` [endpoint](https://www.authelia.com/configuration/miscellaneous/server-endpoints-authz) for authentication.
If your Authelia `configuration.yml` file contains `server.endpoints.authz` section it [overrides](https://github.com/authelia/authelia/blob/eefd06e81b61a113269de3e38ae6ed7d096665ee/internal/configuration/validator/server.go#L122) the [defaults](https://github.com/authelia/authelia/blob/eefd06e81b61a113269de3e38ae6ed7d096665ee/internal/configuration/schema/server.go#L67), so you must explicitly enable `auth-request` endpoints:

```yaml
server:
    endpoints:
        authz:
            auth-request:
                implementation: 'AuthRequest'
```

## Development

`dotnet build` and `dotnet test` build for the newest Jellyfin; `-p:JellyfinVersion=10.11` (or `12.0`) picks another one. `python build_plugin.py` packages every build into `artifacts/`.

Each Jellyfin version has its own NuGet lock files (`packages.<version>.lock.json`), and releases and tests restore in locked mode. After changing a package reference, run `scripts/update-lock-files.sh`. On Dependabot's pull requests, the [Dependabot lock files](./.github/workflows/dependabot-lock-files.yml) workflow does it and pushes the result as nikarh-release-bot.

The plugin code is the same for every version. Where a Jellyfin API differs, `#if JELLYFIN_10_11` (`JELLYFIN_12_0`, `JELLYFIN_12_4`) tells them apart.

### Tests

```sh
e2e/run.sh            # every server in e2e/servers
e2e/run.sh 10.11 12.4 # only these jellyfin/jellyfin image tags
```

This needs only rootless podman, or docker with `CONTAINER_ENGINE=docker`; everything else runs in containers. It does three things:

1. Runs the unit tests of every build.
2. Packages each build as a release would.
3. For every server in [e2e/servers](./e2e/servers) (the oldest and newest Jellyfin of each build's range), installs that build in a fresh Jellyfin next to a real Authelia ([e2e/authelia](./e2e/authelia), over TLS with a throwaway root CA). It then runs [Authelia-Auth.E2E](./Authelia-Auth.E2E) against them: the plugin loads, users log in and get created with admin rights from their Authelia group, and wrong credentials and users without access are refused.

CI runs the same script.

## License

All files in this repository excluding the [Authelia logo](./logo.png) are licensed under an [MIT](./LICENSE) license.

The [Authelia logo](./logo.png) in this repository is a modified version of the [Authelia title logo](https://www.authelia.com/images/branding/title.svg) with added paddings and a background, rasterized as a PNG, and is licensed under the [Apache 2.0](https://github.com/authelia/authelia/blob/master/LICENSE) license (see [Authelia branding guide](https://www.authelia.com/reference/guides/branding/)).

