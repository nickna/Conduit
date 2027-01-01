#!/usr/bin/env bash
set -euo pipefail
taskset -pc "$CLIENT_CPU" "$$" >/dev/null
effective=$(awk '/^Cpus_allowed_list:/ {print $2}' /proc/$$/status)
[[ "$effective" == "$CLIENT_CPU" ]]
printf '%s %s %s\n' "$(date -u +%FT%TZ)" "$$" "$effective" >> "$BENCH_OUT/client-cpu.txt"
exec dotnet "$@"
