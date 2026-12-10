#!/usr/bin/env bash
# Starts one DevWeave version on this server from images that were built elsewhere (docs/ops/deploy.md).
# CI runs it after every merge to main. Run it by hand, from the repository's folder, to go back to an earlier version:
#   bash scripts/ops/deploy-version.sh 1.4.85
# Nothing is compiled here. Building on the server once starved the running site of memory and took it down.
set -euo pipefail

version="${1:?usage: deploy-version.sh <version, for example 1.4.85>}"
registry="${DEVWEAVE_REGISTRY:-ghcr.io/obaidulkabir/devweave}"
services="api workers studio"
compose="docker compose -f docker-compose.yml --profile app"

echo "Disk before:"
df -h /

# Fetch everything first. If a download fails, the running version has not been touched.
# CI stores the images under these names (.github/workflows/ci.yml, Publish). Change both together.
for service in $services; do
  docker pull "$registry:$service-$version"
done

# The names docker compose gives these services, so a plain "docker compose up -d" later starts this version too.
for service in $services; do
  docker tag "$registry:$service-$version" "devweave-$service:latest"
done
$compose up -d --no-build

# Ask over the compose network: the host's API port may not be published. Studio (nginx) ships wget; the API applies
# its migrations before it listens.
for _ in $(seq 1 36); do
  if $compose exec -T studio wget -qO- http://api:8080/health/ready >/dev/null 2>&1; then
    echo "DevWeave $version is ready."
    # Only now is the previous version not needed. Volumes are never pruned: the database and stored files live there.
    docker image prune -af || true
    docker builder prune -af || true
    df -h /
    exit 0
  fi
  sleep 5
done

echo "DevWeave $version did not become ready. To go back: bash scripts/ops/deploy-version.sh <previous version>" >&2
$compose ps >&2 || true
$compose logs --tail=160 api object-storage >&2 || true
exit 1
