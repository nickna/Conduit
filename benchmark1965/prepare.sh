#!/usr/bin/env bash
set -euo pipefail
umask 077
tools=$(cd "$(dirname "$0")" && pwd)
out="$RUNNER_TEMP/results"
b="$RUNNER_TEMP/b1965"
mkdir "$out" "$b" "$b/src" "$b/certs"
chmod +x "$tools/pin-docker.sh" "$tools/client.sh"
[[ $(git rev-parse HEAD) == "$SOURCE_SHA" && -z $(git status --porcelain) ]]
git archive --format=tar HEAD | tar -xf - -C "$b/src"
lscpu | tee "$out/cpu.txt"
lscpu -p=CPU,CORE,SOCKET | tee "$out/topology.csv"
python3 - "$out" <<'PY'
import os,sys,json
from pathlib import Path
root=Path(sys.argv[1])
groups={}
for row in (root/'topology.csv').read_text().splitlines():
    if row.startswith('#'): continue
    cpu,core,socket=map(int,row.split(','))
    if cpu in os.sched_getaffinity(0): groups.setdefault((socket,core),[]).append(cpu)
if sum(map(len,groups.values()))!=4 or len(groups)<2: raise SystemExit('Unexpected CPU layout')
cores=list(groups.values())
gw=cores[-1] if len(cores)<4 else [2,3]
other=sorted(os.sched_getaffinity(0)-set(gw))
assert len(gw)==2 and len(other)==2
layout=dict(GATEWAY_CPUS=','.join(map(str,gw)),CLIENT_CPU=str(other[-1]),FIXTURE_CPU=str(other[0]))
(root/'layout.json').write_text(json.dumps(layout))
print(layout)
PY
dotnet --info > "$out/dotnet.txt"
docker version > "$out/docker.txt"
docker info --format '{{.NCPU}} {{.MemTotal}} {{.Driver}}'
# Do all assembly, provisioning and pulling before the timed windows.
start=$SECONDS
docker build --platform linux/amd64 --progress=plain --label "org.opencontainers.image.revision=$SOURCE_SHA" \
    --build-arg COMMIT_SHA="$SOURCE_SHA" --build-arg VERSION=0.0.0-ci --build-arg BUILD_TIMESTAMP=1970-01-01T00:00:00Z \
    -f "$b/src/Services/ConduitLLM.Gateway/Dockerfile" -t localhost:51966/b1965/jit:test "$b/src" \
    2>&1 | tee "$b/build.log" | tail -n 16
echo "$((SECONDS-start))" > "$out/build-seconds.txt"
grep -E 'RUN dotnet publish| DONE [0-9]+\.[0-9]+s|FROM mcr.microsoft.com/dotnet/' "$b/build.log" > "$out/build-steps.txt" || true
dotnet publish Tests/ConduitLLM.GatewayNativeAotTests -c Release -o "$b/probe" --nologo > "$b/probe.log" || { tail "$b/probe.log"; exit 1; }
dotnet publish tools/ConduitLLM.Migrator -c Release -o "$b/migrator" --nologo > "$b/migrator.log" || { tail "$b/migrator.log"; exit 1; }
dotnet build-server shutdown
# Disposable test binaries have to be readable by the fixture containers.
chmod -R a+rX "$b/probe" "$b/migrator"
for image in postgres:16.15 redis:7.4.11 node:22-alpine mcr.microsoft.com/dotnet/sdk:11.0.101 registry:2; do
    docker pull "$image" | tail -n 2
    docker image inspect -f '{{json .RepoDigests}}' "$image" >> "$out/fixture-digests.jsonl"
done
docker load --input "$RUNNER_TEMP/ci/gateway/packaging/image-save.tar"
native=sha256:b3133bd3af4a60a69a964ec4a954eb0de6dee6f55b97e955776f32477b24742a
docker image inspect "$native" -f '{{.Id}}'
docker tag "$native" localhost:51966/b1965/native:test
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj '/CN=localhost' \
   -addext 'subjectAltName=DNS:localhost,IP:127.0.0.1' \
   -keyout "$b/certs/tls.key" -out "$b/certs/tls.crt" 2>/dev/null
export SSL_CERT_FILE="$b/certs/tls.crt"
docker run -d --name local-registry --cpuset-cpus 0 --publish 127.0.0.1:51966:5000 \
   -v "$b/certs:/certs:ro" -e REGISTRY_HTTP_TLS_CERTIFICATE=/certs/tls.crt \
   -e REGISTRY_HTTP_TLS_KEY=/certs/tls.key registry:2
sleep 3
curl -fsS --cacert "$SSL_CERT_FILE" https://localhost:51966/v2/
for kind in jit native; do
    repo="localhost:51966/b1965/$kind"
    docker push "$repo:test" | tail -n 2
    ref=$(docker image inspect --format '{{index .RepoDigests 0}}' "$repo:test")
    [[ "$ref" == "$repo@sha256:"* ]]
    echo "$ref" | tee "$b/$kind.ref" "$out/$kind.ref"
    docker pull "$ref" | tail -n 2
    docker manifest inspect "$ref" > "$out/$kind-manifest.json"
done
[[ $(cat "$b/native.ref") == "localhost:51966/b1965/native@$native" ]]
pwsh -NoLogo -NoProfile -File scripts/aot/verify-native-image.ps1 -Service gateway \
    -Image "$(cat "$b/native.ref")" -ArtifactDirectory "$b/verify"
mkdir "$out/native"
cp "$b"/verify/packaging/*.json "$out/native/"
cp "$b"/verify/runtime/evidence.json "$out/native/"
cp "$b"/verify/packaging/extracted/conduit-evidence/*.json "$out/native/"
df -h "$RUNNER_TEMP"
