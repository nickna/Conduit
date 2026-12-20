#!/usr/bin/env bash
# Runs only on a disposable native CI runner, after the normal packaged image checks.
set -euo pipefail
schema=scripts/ci/managed-qualification/schema.json
node scripts/ci/managed-qualification/check-schema.mjs
revision=$(jq -er .fallbackRevision "$schema")
previous=$(jq -er .previousRevision "$schema")
source_dir=$(mktemp -d "$RUNNER_TEMP/rollback.XXXXXXXX")
out=artifacts/managed-qualification/fallback
mkdir -p "$out"
git merge-base --is-ancestor "$revision" HEAD
git archive "$revision" | tar -x -C "$source_dir"

# Exercise the forward upgrade before swapping between schema-compatible images.
previous_dir=$(mktemp -d "$RUNNER_TEMP/previous.XXXXXXXX")
git merge-base --is-ancestor "$previous" "$revision"
git archive "$previous" | tar -x -C "$previous_dir"
dotnet publish "$previous_dir/tools/ConduitLLM.Migrator" -c Release -o "$PWD/artifacts/managed-previous"

# Preserve the current patched WebAdmin image across both API swaps.
registry=$(jq -er '.registry.origin | select(test("^http://127[.]0[.]0[.]1:[0-9]+$"))' artifacts/image-evidence/state.json)
for service in Admin Gateway; do
  role=${service,,}
  tag="${registry#http://}/rollback/$role:tested"
  recipe="$out/$role.Dockerfile"
  cp "$source_dir/Services/ConduitLLM.$service/Dockerfile" "$recipe"
  docker buildx build --load --provenance=false --build-arg "COMMIT_SHA=$revision" \
    --label "org.opencontainers.image.revision=$revision" -t "$tag" -f "$recipe" "$source_dir"
  image=$(docker image inspect "$tag" --format '{{.Id}}')
  echo "FALLBACK_${role^^}=$image" >> "$GITHUB_ENV"
  docker save -o "$out/$role.tar" "$image"
  sha256sum "$out/$role.tar" > "$out/$role.sha256"
  docker push "$tag"
  curl -fsS -H 'Accept: application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json' \
    "$registry/v2/rollback/$role/manifests/tested" > "$out/$role.manifest.json"
  digest="sha256:$(sha256sum "$out/$role.manifest.json" | cut -d' ' -f1)"
  ref="${tag%:tested}@$digest"
  config=$(jq -er '.config.digest' "$out/$role.manifest.json")
  archived=$(tar -xOf "$out/$role.tar" manifest.json | jq -er 'select(length==1) | .[0].Config')
  test "sha256:$(tar -xOf "$out/$role.tar" "$archived" | sha256sum | cut -d' ' -f1)" = "$config"
  TRIVY_CACHE_DIR="$PWD/.cache/trivy" trivy image --image-src remote --format json --output "$out/$role.scan.json" "$ref"
  jq -e --arg ref "$ref" --arg config "$config" \
    '.ArtifactName == $ref and .Metadata.ImageID == $config and (.Results | type == "array")' "$out/$role.scan.json"
done
# Compile the same test message producer against each source's actual contracts.
cp tools/WolverineSmokePublisher/Program.cs "$source_dir/tools/WolverineSmokePublisher/Program.cs"
dotnet publish "$source_dir/tools/WolverineSmokePublisher" -c Release -o "$PWD/artifacts/managed-publisher-fallback"
dotnet publish scripts/ci/managed-qualification/HostProbe -c Release -o artifacts/managed-probe
dotnet publish tools/WolverineSmokePublisher -c Release -o artifacts/managed-publisher
# A non-fixture connection must be rejected before opening a socket or sending a debit.
status=0
output=$(DATABASE_URL=postgresql://phase2:unused@postgres:5432/other_database \
  dotnet artifacts/managed-publisher/WolverineSmokePublisher.dll probe --rollback-spend 1 2>&1) || status=$?
test "$status" = 2
grep -F 'Rollback spend requires the isolated phase2_rollback fixture.' <<< "$output"
docker pull redis:7.4
docker pull postgres:17
