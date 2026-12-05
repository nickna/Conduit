"""Linux host-side attribution diagnostic outside the unchanged process CPU window."""
import os
import sys
import time
from pathlib import Path

from qualification import read, require, write


def stat(text):
    # comm can contain spaces and parentheses. Remaining columns begin at field 3.
    identity, fields = text.rsplit(")", 1)
    tid, name = identity.split(" (", 1)
    fields = fields.split()
    return dict(id=int(tid), name=name, user=int(fields[11]), system=int(fields[12]), born=int(fields[19]))


def capture(pid):
    root = Path("/proc") / str(pid)
    start = time.monotonic_ns()
    process = stat((root / "stat").read_text())
    threads = []
    for path in (root / "task").glob("*/stat"):
        try:
            row = stat(path.read_text())
        except (FileNotFoundError, ProcessLookupError):
            continue  # Unrelated worker threads can exit during enumeration.
        if row["name"] in (".NET Tiered Com", ".NET Tiered JIT"):
            threads.append(row)
    return dict(start=start, end=time.monotonic_ns(), hz=os.sysconf("SC_CLK_TCK"), process=process, threads=threads)


def delta(before, after, window):
    first, last = window["start"], window["end"]
    require(before["hz"] == after["hz"] > 0 and
            first["stopwatchFrequency"] == last["stopwatchFrequency"] == 1_000_000_000 and
            before["start"] <= before["end"] <= first["stopwatchTimestamp"] <
            last["captureCompletedTimestamp"] <= after["start"] <= after["end"] and
            before["process"]["id"] == first["processId"] == last["processId"],
            "Thread samples do not bracket this Gateway window")

    def milliseconds(a, b):
        require(all(a[k] == b[k] for k in ("id", "name", "born")) and
                all(0 <= a[k] <= b[k] for k in ("user", "system")), "Changed task identity or CPU history")
        return 1000 * sum(b[k] - a[k] for k in ("user", "system")) / before["hz"]

    process = milliseconds(before["process"], after["process"])
    require(len(before["threads"]) == len(after["threads"]) == 1, "Expected one persistent tiered compiler thread")
    thread = before["threads"][0]
    require(thread["name"] in (".NET Tiered Com", ".NET Tiered JIT"), "Unknown tiered compiler thread")
    tiered = milliseconds(thread, after["threads"][0])
    return dict(processMilliseconds=process, tieredThreadMilliseconds=tiered,
                leadingMilliseconds=(first["stopwatchTimestamp"] - before["start"]) / 1e6,
                trailingMilliseconds=(after["end"] - last["captureCompletedTimestamp"]) / 1e6)


def analyze(directory, manifest):
    output = {}
    for row in manifest:
        prefix = row["caseId"]
        before = read(directory / f"{prefix}-threads-before.json")
        after = read(directory / f"{prefix}-threads-after.json")
        window = read(directory / f"{prefix}-server-end.json")["window"]
        output.setdefault(row["cohort"], {})[str(row["run"])] = delta(before, after, window)
    return output


if __name__ == "__main__":
    write(sys.argv[2], capture(int(sys.argv[1])))
