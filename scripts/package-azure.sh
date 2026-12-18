#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
test -f out/index.html
mkdir -p build
work="$(mktemp -d "$PWD/build/azure.XXXXXXXX")"
trap 'rm -rf "$work"' EXIT

# Use a fresh directory so removed assets and previous builds cannot leak into the zip.
dotnet publish azure/S1Studio -c Release -p:UseAppHost=false -o "$work/publish"
cp -R out "$work/publish/site"
(
  cd "$work/publish"
  test -f host.json
  test -f S1Studio.dll
  test ! -f local.settings.json
  # Flex mounts the zip under a different Linux user, even when built with umask 077.
  chmod -R a+rX .
  zip -q -r ../package.zip . -x '*.pdb' '*/.DS_Store'
)
mv "$work/package.zip" build/s1-studio.zip
