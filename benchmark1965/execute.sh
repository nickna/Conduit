#!/usr/bin/env bash
set -euo pipefail
umask 077
tools=$(cd "$(dirname "$0")" && pwd)
export BENCH_OUT="$RUNNER_TEMP/results"
export SSL_CERT_FILE="$RUNNER_TEMP/b1965/certs/tls.crt"
export GATEWAY_CPUS CLIENT_CPU FIXTURE_CPU
GATEWAY_CPUS=$(jq -er .GATEWAY_CPUS "$BENCH_OUT/layout.json")
CLIENT_CPU=$(jq -er .CLIENT_CPU "$BENCH_OUT/layout.json")
FIXTURE_CPU=$(jq -er .FIXTURE_CPU "$BENCH_OUT/layout.json")
run_pwsh() {
    taskset -c "$FIXTURE_CPU" pwsh -NoLogo -NonInteractive -NoProfile -File "$tools/$1.ps1" "${@:2}"
}
echo '::group::Preflight and independent settlement'
run_pwsh preflight
echo '::endgroup::'
for session in 1 2; do
    echo "Control $session on fresh fixture"
    run_pwsh control -sessionNumber "$session"
done
if jq -es 'add | length == 8 and all(.[]; .pass == true)' "$BENCH_OUT"/warm[12]/summary*.json >/dev/null; then
    echo "All managed controls passed"
else
    echo "Control miss. Treat matched results as exploratory only."
    cat "$BENCH_OUT"/warm[12]/summary*.json
    # Preserve positional and chronological splits before any matched traffic.
    python3 "$tools/diagnose.py" "$BENCH_OUT" | tee "$BENCH_OUT/control-diagnostics.json"
fi
echo "Starting the discarded warm pair, then five matched pairs"
run_pwsh pair
[[ $(wc -l < "$BENCH_OUT/gateway-cpu.jsonl") == 30 ]]
[[ $(wc -l < "$BENCH_OUT/client-cpu.txt") == 60 ]]
[[ $(wc -l < "$BENCH_OUT/fixture-cpu.txt") == 16 ]]
jq -es 'all(.[]; .verified == true)' "$BENCH_OUT/gateway-cpu.jsonl" >/dev/null
