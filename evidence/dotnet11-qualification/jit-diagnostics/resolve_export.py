"""Resolve one exported arm against its exact CoreCLR symbols, retaining unknown samples."""
from bisect import bisect_right
from collections import Counter
from functools import cache
import hashlib
import json
from pathlib import Path
import sys

from resolve import build_id, tool


def summarize(root, arm, debug):
    receipt = json.loads((root / "collection.json").read_text())
    data = receipt["arms"][arm]
    image = data["images"]["libcoreclr.so"]
    if not receipt["completed"] or build_id(debug) != image["buildId"]:
        raise ValueError("Incomplete collection or mismatched debug image")
    symbols = []
    for line in tool("nm", "-n", "-S", "-C", debug):
        parts = line.split(maxsplit=3)
        if len(parts) == 4 and parts[2].lower() == "t":
            start, size = (int(x, 16) for x in parts[:2])
            if size:
                symbols.append((start, start + size, parts[3].split("(")[0]))
    symbols.sort()
    starts = [s[0] for s in symbols]
    frames = json.loads((root / arm / "frames.json").read_text())

    @cache
    def resolve(ip):
        frame = frames[ip]
        if "method" in frame:
            return "managed", frame["method"]
        module = frame["module"]
        if module == "libcoreclr.so":
            offset = frame["fileOffset"]
            for base, address, size in image["loadOffsetAddressSize"]:
                if base <= offset < base + size:
                    pointer = address + offset - base
                    index = bisect_right(starts, pointer) - 1
                    if index >= 0 and pointer < symbols[index][1]:
                        return module, symbols[index][2]
        return module, module + " (unresolved)"

    thread = data["before"]["threads"]
    if len(thread) != 1 or len(data["after"]["threads"]) != 1 or any(
            thread[0][k] != data["after"]["threads"][0][k] for k in ("id", "born", "name")):
        raise ValueError("No stable tiered compiler thread")
    tiered = str(thread[0]["id"])
    groups = {name: (Counter(), Counter(), Counter()) for name in ("tieredThread", "otherThreads")}
    seen = 0
    for line in (root / arm / "samples").read_text().splitlines():
        tid, ip, *stack = line.split()
        modules, leaves, callers = groups["tieredThread" if tid == tiered else "otherThreads"]
        module, name = resolve(ip)
        modules[module] += 1
        leaves[name] += 1
        callers[next((resolve(p)[1] for p in [ip, *stack] if resolve(p)[0] == "managed"), "unresolved")] += 1
        seen += 1
    if seen != data["samples"]:
        raise ValueError("Incomplete stack inventory")
    result = dict(arm=arm, samples=seen, buildId=image["buildId"],
                  debugSha256=hashlib.sha256(debug.read_bytes()).hexdigest())
    for name, (modules, leaves, callers) in groups.items():
        result[name] = dict(samples=sum(modules.values()), modules=modules.most_common(),
                            topExclusive=leaves.most_common(15), firstMappedManagedFrame=callers.most_common(10))
    return result


if __name__ == "__main__":
    print(json.dumps(summarize(Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3])), indent=2))
