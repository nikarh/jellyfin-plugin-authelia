#!/usr/bin/env python3
"""Builds the plugin once for every supported Jellyfin version (see Directory.Build.props).

Each build is packaged as artifacts/authelia-authentication_<version>.zip with its meta.json. With
--manifest, the builds are also added to manifest.json, pointing at the GitHub release <version>.

Plugin versions are <release>.<flavour>, the flavour being the Jellyfin version the build targets
written as major * 100 + minor: release 1.0.19 is 1.0.19.1011 for Jellyfin 10.11, 1.0.19.1200 for
12.0 and 1.0.19.1204 for 12.4. Jellyfin offers every build whose targetAbi is not above the server's
version and installs the highest version among them, so each server gets the newest build it can load.
"""

import argparse
import datetime
import hashlib
import json
import os
import re
import shutil
import subprocess
import zipfile

import yaml

ROOT = os.path.dirname(os.path.abspath(__file__))
PROJECT = os.path.join('Authelia-Auth', 'Authelia-Auth.csproj')
MANIFEST = os.path.join(ROOT, 'manifest.json')
RELEASES_URL = 'https://github.com/nikarh/jellyfin-plugin-authelia/releases/download'


def msbuild_property(name, jellyfin=None):
    command = ['dotnet', 'msbuild', PROJECT, '-nologo', f'-getProperty:{name}']
    if jellyfin:
        command.append(f'-p:JellyfinVersion={jellyfin}')
    return subprocess.run(command, cwd=ROOT, check=True, capture_output=True, text=True).stdout.strip()


def flavour_code(jellyfin):
    major, minor = (int(part) for part in jellyfin.split('.'))
    return major * 100 + minor


def version_key(version):
    return tuple(int(part) for part in version.split('.'))


def build(config, release, jellyfin, output):
    version = f'{release}.{flavour_code(jellyfin)}'
    target_abi = msbuild_property('JellyfinTargetAbi', jellyfin)
    publish_dir = os.path.join(output, 'publish', jellyfin)

    shutil.rmtree(publish_dir, ignore_errors=True)
    subprocess.run(
        [
            'dotnet', 'publish', PROJECT, '-nologo',
            '--configuration', 'Release',
            '--output', publish_dir,
            f'-p:JellyfinVersion={jellyfin}',
            '-p:RestoreLockedMode=true',
            f'-p:Version={version}',
            f'-p:AssemblyVersion={version}',
            f'-p:FileVersion={version}',
        ],
        cwd=ROOT,
        check=True,
    )

    meta = {
        'category': config['category'],
        'changelog': config['changelog'],
        'description': config['description'],
        'guid': config['guid'],
        'imageUrl': config['imageUrl'],
        'name': config['name'],
        'overview': config['overview'],
        'owner': config['owner'],
        'targetAbi': target_abi,
        'timestamp': datetime.datetime.now(datetime.timezone.utc).strftime('%Y-%m-%dT%H:%M:%SZ'),
        'version': version,
    }

    zip_path = os.path.join(output, f'authelia-authentication_{version}.zip')
    with zipfile.ZipFile(zip_path, 'w', zipfile.ZIP_DEFLATED) as zf:
        for artifact in config['artifacts']:
            zf.write(os.path.join(publish_dir, artifact), artifact)
        # writestr would otherwise store the file as readable by its owner only.
        info = zipfile.ZipInfo('meta.json', date_time=datetime.datetime.now().timetuple()[:6])
        info.compress_type = zipfile.ZIP_DEFLATED
        info.external_attr = 0o644 << 16
        zf.writestr(info, json.dumps(meta, indent=4, sort_keys=True))

    print(f'Jellyfin {jellyfin}: {zip_path} (targetAbi {target_abi})')
    return zip_path, meta


def add_to_manifest(release, builds):
    with open(MANIFEST, encoding='utf-8') as fh:
        manifest = json.load(fh)

    plugin = next(p for p in manifest if p['guid'] == builds[0][1]['guid'])
    for key in ('name', 'description', 'overview', 'owner', 'category', 'imageUrl'):
        plugin[key] = builds[0][1][key]

    new_versions = {meta['version'] for _, meta in builds}
    versions = [v for v in plugin['versions'] if v['version'] not in new_versions]
    for zip_path, meta in builds:
        with open(zip_path, 'rb') as fh:
            checksum = hashlib.md5(fh.read()).hexdigest()
        versions.append({
            'version': meta['version'],
            'changelog': meta['changelog'],
            'targetAbi': meta['targetAbi'],
            'sourceUrl': f'{RELEASES_URL}/{release}/{os.path.basename(zip_path)}',
            'checksum': checksum,
            'timestamp': meta['timestamp'],
        })
    plugin['versions'] = sorted(versions, key=lambda v: version_key(v['version']), reverse=True)

    with open(MANIFEST, 'w', encoding='utf-8') as fh:
        json.dump(manifest, fh, indent=4, ensure_ascii=False)
        fh.write('\n')


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--version', help='release version, e.g. 1.0.19 (default: 1.0.<version in build.yaml>)')
    parser.add_argument('--jellyfin', action='append', help='only build for this Jellyfin version (repeatable)')
    parser.add_argument('--output', default=os.path.join(ROOT, 'artifacts'), help='where to put the zips')
    parser.add_argument('--manifest', action='store_true', help='add the builds to manifest.json')
    opts = parser.parse_args()

    with open(os.path.join(ROOT, 'build.yaml'), encoding='utf-8') as fh:
        config = yaml.safe_load(fh)

    release = opts.version or f'1.0.{config["version"]}'
    if not re.fullmatch(r'\d+\.\d+\.\d+', release):
        parser.error(f'release version must be <major>.<minor>.<patch>, got {release!r}')

    flavours = msbuild_property('JellyfinVersions').split(';')
    for jellyfin in opts.jellyfin or []:
        if jellyfin not in flavours:
            parser.error(f'unknown Jellyfin version {jellyfin!r}, expected one of {", ".join(flavours)}')

    os.makedirs(opts.output, exist_ok=True)
    builds = [build(config, release, jellyfin, opts.output) for jellyfin in opts.jellyfin or flavours]

    if opts.manifest:
        add_to_manifest(release, builds)


if __name__ == '__main__':
    main()
