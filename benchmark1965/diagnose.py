"""Inspect managed variation by label, order, and time without discarding samples."""
import json
from pathlib import Path
from statistics import median
import sys

splits = {}
for n in (1, 2):
    records = (Path(sys.argv[1]) / f"warm{n}" / f"s{n}.jsonl").read_text().splitlines()
    rows = [json.loads(line) for line in records]
    if len(rows) != 8:
        raise ValueError("Unexpected control count")
    for label, group, first in (("label", "arm", {"A"}), ("order", "position", {1}), ("time", "pair", {1, 2})):
        parts = [[row for row in rows if (row[group] in first) == side] for side in (True, False)]
        for kind in ("sse", "nonstream"):
            for metric in ("throughputPerSecond", "p99Milliseconds"):
                a, b = [median(r[kind][metric] for r in section) for section in parts]
                splits[f"{n}-{label}-{kind}-{metric}"] = [a, b, 100 * (max(a/b, b/a) - 1)]
print(json.dumps(splits, indent=2))
