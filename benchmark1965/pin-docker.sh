#!/usr/bin/env bash
set -euo pipefail

if [[ ${1-} != run || ( ${2-} != --detach && ${2-} != -d ) ]]; then
    exec docker "$@"
fi
shift
: "${GATEWAY_CPUS:?Set GATEWAY_CPUS}" "${BENCH_OUT:?Set BENCH_OUT}"
[[ $GATEWAY_CPUS =~ ^[0-9]+(-[0-9]+)?(,[0-9]+(-[0-9]+)?)*$ ]] || exit 64
exec 3>>"$BENCH_OUT/gateway-cpu.jsonl"

status=0
cid=$(docker run --cpuset-cpus "$GATEWAY_CPUS" "$@") || status=$?
if [[ -n $cid ]]; then printf '%s\n' "$cid"; fi
if (( status != 0 )); then exit "$status"; fi
[[ $cid =~ ^[0-9a-f]{64}$ ]] || { echo 'Invalid Gateway container ID' >&2; exit 1; }

# Only inspect CPU placement and process identity. Never capture the container environment.
python3 -IS - "$cid" "$GATEWAY_CPUS" >&3 <<'PY'
import json, re, subprocess, sys, time

def cpus(value):
    if not re.fullmatch(r"[0-9]+(-[0-9]+)?(,[0-9]+(-[0-9]+)?)*", value):
        raise ValueError
    result = set()
    for part in value.split(","):
        first, _, last = part.partition("-")
        start, end = int(first), int(last or first)
        if end < start:
            raise ValueError
        result.update(range(start, end + 1))
    return result

cid, requested = sys.argv[1:]
row = dict(containerId=cid, requested=requested, verified=False,
           utc=time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()))
try:
    fmt = "{{.State.Pid}} {{.HostConfig.CpusetCpus}} {{.State.Running}}"
    pid, configured, running = subprocess.check_output(
        ["docker", "container", "inspect", "--format", fmt, cid],
        timeout=8, text=True, stderr=subprocess.DEVNULL).split()
    pid = int(pid)
    if pid <= 0 or running != "true":
        raise ValueError
    with open(f"/proc/{pid}/status", "rb") as f:
        allowed = next(line.split()[1].decode("ascii") for line in f if line.startswith(b"Cpus_allowed_list:"))
    row["verified"] = cpus(requested) == cpus(configured) == cpus(allowed)
    row.update(hostPid=pid, configured=configured, allowed=allowed)
except (OSError, ValueError, StopIteration, IndexError, subprocess.SubprocessError):
    row["error"] = "affinity-inspection-failed"
print(json.dumps(row, separators=(",", ":")))
if not row["verified"]:
    sys.exit("Gateway CPU affinity could not be verified")
PY
