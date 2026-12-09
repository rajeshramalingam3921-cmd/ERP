#!/usr/bin/env bash
# Builds the three images for one version: rajex-api, rajex-web and rajex-backup, tagged <tag> (and labelled with the
# git commit). With RAJEX_REGISTRY set (e.g. registry.example.com/rajex/), the images are named with that prefix and
# pushed only when --push is given.
# Usage: scripts/build-images.sh <tag> [--push]
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"
tag="${1:?usage: build-images.sh <tag> [--push]}"
[[ "$tag" =~ ^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$ ]] || { echo "Invalid tag: $tag" >&2; exit 2; }
push="${2:-}"
reg="${RAJEX_REGISTRY:-}"
rev="$(git -C "$root" rev-parse --short HEAD 2>/dev/null || echo unknown)"
[[ -z "$(git -C "$root" status --porcelain 2>/dev/null)" ]] || echo "Warning: building from a working tree with uncommitted changes." >&2
args=(--label "org.opencontainers.image.revision=$rev" --label "org.opencontainers.image.version=$tag")
# Builds behind an outbound proxy: RAJEX_BUILD_CA=<CA bundle file> is mounted as a build secret for the download steps,
# and the host's proxy variables are passed through on the host network. Nothing of either ends up in the images.
if [[ -n "${RAJEX_BUILD_CA:-}" ]]; then
  [[ -f "$RAJEX_BUILD_CA" ]] || { echo "RAJEX_BUILD_CA is not a file: $RAJEX_BUILD_CA" >&2; exit 2; }
  args+=(--secret "id=build_ca,src=$RAJEX_BUILD_CA" --network host)
  for v in https_proxy HTTPS_PROXY http_proxy HTTP_PROXY no_proxy NO_PROXY; do [[ -n "${!v:-}" ]] && args+=(--build-arg "$v"); done
fi
docker build "${args[@]}" -t "${reg}rajex-api:$tag" "$root/backend"
docker build "${args[@]}" -t "${reg}rajex-web:$tag" "$root/frontend"
docker build "${args[@]}" -t "${reg}rajex-backup:$tag" -f "$root/deploy/backup/Dockerfile" "$root"
if [[ "$push" == "--push" ]]; then
  [[ -n "$reg" ]] || { echo "--push needs RAJEX_REGISTRY" >&2; exit 2; }
  for i in api web backup; do docker push "${reg}rajex-$i:$tag"; done
fi
echo "Built ${reg}rajex-{api,web,backup}:$tag from $rev"
