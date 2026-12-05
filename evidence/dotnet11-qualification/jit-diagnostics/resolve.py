"""Count exclusive native helpers at sampled instruction pointers."""
from bisect import bisect_right
from collections import Counter
import json
from pathlib import Path
import subprocess
import sys


def tool(*args):
    return subprocess.check_output(args, text=True, stderr=subprocess.DEVNULL).splitlines()


def build_id(path):
    return next(line.split()[-1] for line in tool("readelf", "-n", path) if "Build ID:" in line)


def resolve(directory, debug):
    ranges = []
    for row in (directory / "maps").read_text().splitlines():
        fields = row.split()
        if len(fields) < 6 or "x" not in fields[1]:
            continue
        start, end = (int(x, 16) for x in fields[0].split("-"))
        ranges.append((start, end, int(fields[2], 16), Path(fields[5])))
    runtime = next(path for _, _, _, path in ranges if path.name == "libcoreclr.so")
    if build_id(runtime) != build_id(debug):
        raise ValueError("Wrong runtime symbols")
    segments = []
    for line in tool("readelf", "-lW", runtime):
        fields = line.split()
        if fields and fields[0] == "LOAD":
            offset, address, _, length = map(lambda x: int(x, 16), fields[1:5])
            segments.append((offset, offset + length, address - offset))
    symbols = []
    for line in tool("nm", "-n", "-C", debug):
        fields = line.split(maxsplit=2)
        if len(fields) == 3 and fields[1].lower() == "t":
            symbols.append((int(fields[0], 16), fields[2]))
    addresses = [address for address, _ in symbols]
    counts = Counter()
    total = 0
    with (directory / "samples").open() as samples:
        for line in samples:
            total += 1
            ip = int(line.split(maxsplit=2)[1], 16)
            for start, end, offset, path in ranges:
                if start <= ip < end:
                    if path.name == "libclrjit.so":
                        counts["libclrjit"] += 1
                    elif path == runtime:
                        file_offset = offset + ip - start
                        address = file_offset + next(delta for a, b, delta in segments if a <= file_offset < b)
                        idx = bisect_right(addresses, address) - 1
                        if idx >= 0 and symbols[idx][1].startswith("JIT_") and "Profile32(" in symbols[idx][1]:
                            counts[symbols[idx][1].split("(")[0]] += 1
                    break
    return dict(buildId=build_id(runtime), total=total, exclusive=counts)


if __name__ == "__main__":
    print(json.dumps(resolve(Path(sys.argv[1]), Path(sys.argv[2])), indent=2))
