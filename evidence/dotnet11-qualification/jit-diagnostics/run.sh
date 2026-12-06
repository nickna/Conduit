#!/usr/bin/env bash
# Repeat one diagnostic sequence using published qualification inputs.
set -euo pipefail
umask 077
here=$(cd "$(dirname "$0")" && pwd)
repo=$(cd "$here/../../.." && pwd)
work=$(realpath "$1")
case "$2" in
  fixed|candidate) gateway="$work/$2-gateway"; migrator="$work/$2-migrator" ;;
  parse) gateway="$work/parse"; migrator="$work/candidate-migrator" ;;
  *) exit 2 ;;
esac
windows=$3
[[ $windows =~ ^[1-9][0-9]?$ && ($4 == plain || $4 == sample || $4 == paced) ]] || exit 2
mode=$4
chunks=10000 gap=0 requests=16
if [[ $mode == paced ]]; then chunks=1000 gap=2 requests=12; fi
warmups=8
catalog=${6:-}
if [[ -n $catalog ]]; then
  [[ $mode == plain || ($mode == sample && $windows == 1) ]] || exit 2
  read -r warmups requests < <(python3 -c 'import json,sys; c=json.load(open(sys.argv[1]))["cases"][0]; print(c["warmupRequests"],c["requests"])' "$catalog")
fi
mkdir "$5"
out=$(realpath "$5")
export ASPNETCORE_ENVIRONMENT=Production ASPNETCORE_URLS=http://127.0.0.1:28770
export CONDUIT_NATIVE_PROVIDER_URL=http://127.0.0.1:28771
export CONDUIT_MASTER_KEY=phase2-fixture-master-key-32-bytes-only
export CONDUIT_API_TO_API_BACKEND_AUTH_KEY=phase2-fixture-backend-key-32-bytes-only
export CONDUIT_MIGRATION_MODE=Wait ConduitLLM__Messaging__Backend=Wolverine
export ConduitLLM__Messaging__Wolverine__AutoProvision=false
export CONDUIT_MEDIA_STORAGE_TYPE=InMemory MediaLifecycle__Enabled=false
export CONDUIT_CORE_RATE_LIMIT_MAX_REQUESTS=1000000 CONDUIT_CORE_RATE_LIMIT_WINDOW_SECONDS=60
export Logging__LogLevel__Default=Warning Logging__LogLevel__Microsoft=Warning Logging__LogLevel__ConduitLLM=Warning
export OTEL_SDK_DISABLED=true CONDUIT_EXT_BENCHMARK_API_KEY=condt_native_aot_parity CONDUIT_ENVIRONMENT=phase2-trace
export DATABASE_URL=postgresql://phase2:profile-lab-only@127.0.0.1:28768/phase2_trace REDIS_URL=redis://127.0.0.1:28769/0
unset CONDUIT_NATIVE_DIRECT_DATABASE_CONNECTION_STRING CONDUIT_NATIVE_DIRECT_REDIS_CONNECTION_STRING CONDUIT_REDIS_CONNECTION_STRING
cleanup() {
  set +e
  for pid in ${owner:-} ${provider:-}; do
    if kill -0 "$pid" 2>/dev/null; then kill -TERM "$pid"; wait "$pid"; fi
  done
  for id in ${pg:-} ${redis:-}; do docker stop "$id" >/dev/null; done
}
trap cleanup EXIT
pg=$(docker run --rm -d -p 127.0.0.1:28768:5432 -e POSTGRES_USER=phase2 -e POSTGRES_PASSWORD=profile-lab-only -e POSTGRES_DB=phase2_trace postgres:16.15@sha256:f9a7b9ebf6f56201f949db745e47bc423c0f0f8294bafe991cc10bf74b029657)
redis=$(docker run --rm -d -p 127.0.0.1:28769:6379 redis:7.4.2-alpine@sha256:02419de7eddf55aa5bcf49efb74e88fa8d931b4d77c07eff8a6b2144472b6952)
for i in {1..60}; do
  if docker exec "$pg" pg_isready -h 127.0.0.1 -U phase2 -d phase2_trace >/dev/null; then break; fi
  sleep 1
done
dotnet "$migrator/ConduitLLM.Migrator.dll" > "$out/migrate.log"
dotnet "$work/seed/ConduitLLM.GatewayNativeAotTests.dll" --seed > "$out/seed.log"
docker exec -i "$pg" psql -X -v ON_ERROR_STOP=1 -U phase2 -d phase2_trace < "$repo/scripts/qualification/fixture-controls.sql" > "$out/fixture.log"
dotnet "$work/provider/Conduit.Qualification.ProviderV2.dll" --provider 28771 > "$out/provider.log" 2>&1 &
provider=$!
wait_file() {
  for i in {1..600}; do
    kill -0 "$owner"
    if [[ -e $out/$1 ]]; then return; fi
    sleep .1
  done
  return 1
}
if [[ $mode == sample ]]; then
  python3 "$here/sample.py" "$gateway" "$out" > "$out/sample.log" 2>&1 &
  owner=$!
  wait_file pid
  server=$(cat "$out/pid")
else
  (cd "$gateway" && exec dotnet ConduitLLM.Gateway.dll) > "$out/gateway.log" 2>&1 &
  owner=$!
  server=$owner
fi
for i in {1..120}; do
  kill -0 "$owner" "$provider"
  if curl -sf "$ASPNETCORE_URLS/health/ready" >/dev/null; then break; fi
  sleep 1
done
curl -sf "$ASPNETCORE_URLS/health/ready" >/dev/null
load() {
  if [[ -n $catalog ]]; then
    python3 - "$catalog" "$1" "$2" "$windows" > "$out/$1.json" <<'PY'
import json, os, sys
source = json.load(open(sys.argv[1]))
case = source["cases"][0]
window = "r1" if sys.argv[4] == "1" else sys.argv[2]
name = source["profile"] + "-" + window + "-" + case.pop("id")
case.update(caseId=name + ("-warm" if sys.argv[2] == "warm" else ""), requests=int(sys.argv[3]),
            warmupRequests=0, baseUrl=os.environ["ASPNETCORE_URLS"], providerUrl=os.environ["CONDUIT_NATIVE_PROVIDER_URL"])
case["concurrency"] = min(case["concurrency"], case["requests"])
print(json.dumps(case))
PY
  else
  cat > "$out/$1.json" <<EOF
{"caseId":"trace-$1","baseUrl":"$ASPNETCORE_URLS","providerUrl":"$CONDUIT_NATIVE_PROVIDER_URL","endpoint":"standard-sse","requests":$2,"warmupRequests":0,"concurrency":4,"chunks":$chunks,"chunkCharacters":32,"gapMilliseconds":$gap}
EOF
  fi
  dotnet "$work/client/Conduit.Phase0.Workload.dll" --run "$out/$1.json" > "$out/$1.log"
}
load warm "$warmups"
if [[ $mode == sample ]]; then touch "$out/begin"; wait_file sampling; fi
for ((i=1; i<=windows; i++)); do
  cat "/proc/$server/stat" > "$out/before$i"
  if [[ $mode == paced || -n $catalog ]]; then python3 "$repo/scripts/qualification/thread_cpu.py" "$server" "$out/thread-before$i.json"; fi
  load "measure$i" "$requests"
  if [[ $mode == paced || -n $catalog ]]; then python3 "$repo/scripts/qualification/thread_cpu.py" "$server" "$out/thread-after$i.json"; fi
  cat "/proc/$server/stat" > "$out/after$i"
  awk '{print $14,$15}' "$out/before$i" "$out/after$i" | xargs echo "Window $i, user/system ticks before and after"
done
if [[ $mode == sample ]]; then touch "$out/done"; wait_file recorded; fi
dotnet "$work/drain/DrainProbe.dll" --expected-logs "$((warmups + requests * windows))" --output "$out/drain.json"
if [[ $mode == sample ]]; then touch "$out/stop"; else kill -TERM "$owner"; fi
wait "$owner"
unset owner
