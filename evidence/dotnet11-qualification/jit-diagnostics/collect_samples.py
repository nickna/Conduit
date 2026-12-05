"""One exploratory pair. Export numeric user stacks and sampled code identities only."""
from bisect import bisect_right
from collections import Counter
from decimal import Decimal
from functools import cache
import hashlib
import json
import os
from pathlib import Path
import platform
import re
import subprocess
import sys

from resolve import build_id, tool


class CollectionError(RuntimeError):
    pass


def require(condition, message):
    if not condition:
        raise CollectionError(message)


def lookup(rows):
    rows.sort()
    starts = [row[0] for row in rows]

    def find(ip):
        index = bisect_right(starts, ip) - 1
        if index >= 0 and ip < rows[index][1]:
            return rows[index]
    return find


def export(directory, destination):
    methods = []
    for line in (directory / "perf.map").read_text(errors="replace").splitlines():
        fields = line.split(maxsplit=2)
        if len(fields) != 3:
            continue
        start, length = (int(value, 16) for value in fields[:2])
        # Keep method identity, excluding argument lists, paths and arbitrary text.
        name = re.sub(r"[^a-zA-Z0-9_.+:<>\[\] `-]", "_", fields[2].split("(")[0])[:300]
        methods.append((start, start + length, name))
    require(methods, "Empty managed perf map")
    managed = lookup(methods)
    modules, images = [], {}
    for line in (directory / "maps").read_text().splitlines():
        fields = line.split()
        if len(fields) < 6 or "x" not in fields[1]:
            continue
        start, end = (int(x, 16) for x in fields[0].split("-"))
        path = Path(fields[5])
        if not re.fullmatch(r"[\w.+-]+\.(?:dll|so(?:\.\d+)*)", path.name):
            continue
        modules.append((start, end, int(fields[2], 16), path.name))
        if path.name in ("libcoreclr.so", "libclrjit.so") and path.name not in images:
            segments = []
            for row in tool("readelf", "-lW", path):
                parts = row.split()
                if parts and parts[0] == "LOAD":
                    segments.append([int(parts[i], 16) for i in (1, 2, 4)])
            images[path.name] = dict(buildId=build_id(path), sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                                     loadOffsetAddressSize=segments)
    require(len(images) == 2, "Missing native runtime identity")
    native = lookup(modules)
    frames = {}

    @cache
    def label(ip):
        method, module = managed(ip), native(ip)
        if method:
            item = dict(method=method[2])
        elif module:
            item = dict(module=module[3], fileOffset=ip - module[0] + module[2])
        else:
            item = dict(module="unresolved")
        frames[hex(ip)] = item
        return hex(ip)

    leaves = Counter()
    with (directory / "samples").open() as source, (destination / "samples").open("w") as output:
        for line in source:
            tid, ip, *stack = line.split()
            addresses = [label(int(value, 16)) for value in [ip, *stack]]
            print(int(tid), *addresses, file=output)
            leaf = frames[addresses[0]]
            leaves[leaf.get("method") or leaf["module"]] += 1
    require(leaves and any("method" in frame for frame in frames.values()), "No usable managed samples")
    (destination / "frames.json").write_text(json.dumps(frames))
    return dict(samples=sum(leaves.values()), images=images, exclusive=leaves.most_common())


def collect(work, catalog, output):
    case = json.loads(catalog.read_text())["cases"][0]
    status = dict(completed=False, kernel=platform.release(), machine=platform.machine(),
                  paranoid=Path("/proc/sys/kernel/perf_event_paranoid").read_text().strip(),
                  host=next((v.split(":", 1)[1].strip() for v in tool("lscpu") if v.startswith("Model name:")), None),
                  ticksPerSecond=os.sysconf("SC_CLK_TCK"), case=case, arms={})
    try:
        for arm in ("fixed", "candidate"):
            status["stage"] = arm
            directory = work / ("sample-" + arm)
            destination = output / arm
            destination.mkdir()
            result = subprocess.run(["bash", Path(__file__).with_name("run.sh"), work, arm, "1", "sample",
                                     directory, catalog])
            if result.returncode:
                log = directory / "sample.log"
                denied = log.is_file() and re.search(r"PermissionError|Operation not permitted", log.read_text())
                raise CollectionError("Unprivileged CPU sampling denied" if denied else "Sampler or workload failed")
            for name, count in (("warm", case["warmupRequests"]), ("measure1", case["requests"])):
                client = json.loads((directory / (name + ".log")).read_text())
                require(client["passed"] and client["summary"]["validated"] == count, "Incomplete client validation")
            drain = json.loads((directory / "drain.json").read_text())
            final = drain["finalState"]
            count = case["requests"] + case["warmupRequests"]
            cost = count * Decimal("0.000075")
            require(drain["passed"] and not drain["errors"] and not final["failures"] and final["logCount"] == count
                    and all(Decimal(final[k]) == cost for k in ("logCost", "ledgerDebit", "spent"))
                    and Decimal(final["balance"]) == 100 - cost, "Drain or accounting mismatch")
            data = export(directory, destination)
            data.update(validatedIncludingWarmups=count, ledgerDebit=str(cost), drainPassed=True)
            for key in ("before", "after"):
                data[key] = json.loads((directory / f"thread-{key}1.json").read_text())
            status["arms"][arm] = data
        status.update(completed=True, stage="finished")
    except Exception as error:
        status["failure"] = str(error) if isinstance(error, CollectionError) else type(error).__name__
        raise
    finally:
        (output / "collection.json").write_text(json.dumps(status, indent=2))


if __name__ == "__main__":
    collect(*(Path(value).resolve() for value in sys.argv[1:]))
