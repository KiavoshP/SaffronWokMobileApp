#!/usr/bin/env bash
set -euo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"
target="${1:-/tmp/saffronwok-api.tar.gz}"
stage="$(mktemp -d)"
trap 'rm -rf -- "$stage"' EXIT

dotnet publish src/SaffronWok.Api/SaffronWok.Api.csproj --configuration Release \
    --no-self-contained -p:UseAppHost=false --output "$stage/app"
mkdir -p "$stage/deploy"
cp deploy/saffronwok-api.service deploy/saffronwok-api.env.example deploy/nginx.conf deploy/README.md "$stage/deploy/"
cp src/SaffronWok.Api/Verification/schema.sql "$stage/deploy/schema.sql"
find "$stage/app" "$stage/deploy" -type d -exec chmod 0755 {} +
find "$stage/app" "$stage/deploy" -type f -exec chmod 0644 {} +
tar -C "$stage" -czf "$target" app deploy
printf 'API package: %s\n' "$target"
