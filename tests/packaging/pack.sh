#!/usr/bin/env bash
# Makes every package, exactly as they are published: ./tests/packaging/pack.sh 11.0.0
# They end up in the folder "packages" of the repository, which must not exist yet.
set -euo pipefail
version=$1
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]] || { echo "'$version' is not a version." >&2; exit 1; }
cd "$(dirname "$0")/../.."
mkdir packages

# Release: optimized. ContinuousIntegrationBuild: the same source gives the same files, without the paths of this machine.
dotnet pack src -c Release \
  -p:ContinuousIntegrationBuild=true \
  "-p:Version=$version" \
  "-p:PackageReleaseNotes=See https://github.com/chrisfactory/SignalR.Proximity/releases/tag/$version"
cp src/*/bin/Release/*."$version".symbols.nupkg packages

# In a copy: package.json gets the version.
copy=$(mktemp -d)
trap 'rm -rf "$copy"' EXIT
cp -r src/SignalR.Proximity.TS/{src,package.json,package-lock.json,tsconfig.json,README.md,LICENSE} "$copy"
target=$PWD/packages
cd "$copy"
npm ci --ignore-scripts
npm version "$version" --no-git-tag-version --allow-same-version
npm run build
npm pack --pack-destination "$target"
ls -l "$target"
