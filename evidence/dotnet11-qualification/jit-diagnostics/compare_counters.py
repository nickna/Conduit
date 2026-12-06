"""Replay the four native slowPair comparisons from original GitHub ZIPs.

Run from the repository root. No network, artifact extraction or third-party packages.
"""
import argparse
import hashlib
import json
import math
import statistics
import zipfile
from collections import defaultdict
from pathlib import Path

INDEX = Path("evidence/dotnet11-qualification/slow-pair.json")
ARMS = ("fixed", "copy", "candidate")
HTTP = '{method="POST",endpoint="/v1/chat/completions",status_code="200"}'
# Prometheus values are cumulative. Units below are before normalization.
METRICS = {
    "process": "process_cpu_seconds_total",
    "user": 'system_runtime_dotnet_process_cpu_time{cpu_mode="user"}',
    "system": 'system_runtime_dotnet_process_cpu_time{cpu_mode="system"}',
    "jit": "system_runtime_dotnet_jit_compilation_time",
    "methods": "system_runtime_dotnet_jit_compiled_methods",
    "il": "system_runtime_dotnet_jit_compiled_il_size",
    "pause": "system_runtime_dotnet_gc_pause_time",
    "http": "conduit_http_request_duration_seconds_sum" + HTTP,
    "requests": "conduit_http_request_duration_seconds_count" + HTTP,
    "ef": "conduit_db_query_executions_total",
}
BY_NAME = {value: key for key, value in METRICS.items()}


def require(ok, message):
    if not ok:
        raise ValueError(message)


def scrape(raw):
    selected = defaultdict(dict)
    for line in raw.decode().splitlines():
        if not line or line[0] == "#":
            continue
        # The archived exposition has no sample timestamps. Values may contain
        # spaces inside label strings, so split on the final space.
        series, value = line.rsplit(" ", 1)
        metric = BY_NAME.get(series, BY_NAME.get(series.partition("{")[0]))
        if metric is None:
            continue
        require(series not in selected[metric], f"Duplicate {metric} series")
        selected[metric][series] = float(value)
    require(selected.keys() == METRICS.keys(), f"Missing metrics {METRICS.keys() - selected.keys()}")
    require(all(len(rows) == 1 for k, rows in selected.items() if k != "ef"),
            "Ambiguous metric")
    return selected


def observation(z, row, block):
    arm = row["cohort"]
    revision = block["candidateRevision" if arm == "candidate" else "controlRevision"]
    require(row["sourceSha"] == revision and row["architecture"] == block["architecture"]
            and row["runtime"] == ("11.0.0" if arm == "candidate" else "10.0.15")
            and row["case"] == "standard-slow" and row["externalWarmups"] == 1
            and row["requests"] == row["validated"] == 10 and row["failures"] == 0,
            f"Wrong run identity or workload for {row['caseId']}")
    prefix = "measure/" + row["caseId"]
    before, after = [scrape(z.read(prefix + "-" + side + ".prometheus")) for side in ("before", "after")]
    result = {}
    for key in METRICS:
        require(before[key].keys() == after[key].keys(), f"Changed series for {key}")
        changes = [value - before[key][name] for name, value in after[key].items()]
        require(all(math.isfinite(v) and v >= 0 for v in changes), f"Invalid counter change for {key}")
        result[key] = sum(changes)
    require(result["requests"] == 10, "Unexpected completed HTTP request count")
    # Normalize process, compilation and GC times to ms per validated stream.
    # Keep counts, HTTP duration sum and wall time at their ten-request totals.
    for key in ("process", "user", "system", "jit", "pause"):
        result[key] *= 1000 / row["validated"]
    window = json.loads(z.read(prefix + "-server-end.json"))["window"]
    begin, end = window["start"], window["end"]
    require(begin["processId"] == end["processId"] and begin["stopwatchFrequency"] == end["stopwatchFrequency"],
            "Changed process or clock")
    result["wall"] = (end["stopwatchTimestamp"] - begin["stopwatchTimestamp"]) / begin["stopwatchFrequency"]
    result["official"] = (end["totalCpuMilliseconds"] - begin["totalCpuMilliseconds"]) / row["validated"]
    require(math.isclose(result["official"], row["metrics"][block["metric"]]), "Official CPU mismatch")
    return result


def compare(directory, block):
    path = directory / (block["artifact"] + ".zip")
    with path.open("rb") as raw:
        require("sha256:" + hashlib.file_digest(raw, "sha256").hexdigest() == block["digest"], f"Wrong digest {path}")
        with zipfile.ZipFile(raw) as z:
            require(len(z.namelist()) == len(set(z.namelist())), "Duplicate archive entry")
            summary = z.read("summary.json")
            require(hashlib.sha256(summary).hexdigest() == block["summarySha256"], "Wrong summary")
            runs = {}
            for row in json.loads(summary)["runs"]:
                key = (row["cohort"], row["run"])
                require(key not in runs, "Duplicate run")
                runs[key] = observation(z, row, block)
    repetitions = range(1, 7)
    require(set(runs) == {(a, i) for a in ARMS for i in repetitions}, "Incomplete comparison")
    keys = runs["fixed", 1].keys()
    medians = {a: {k: statistics.median(runs[a, i][k] for i in repetitions) for k in keys} for a in ARMS}
    pairs = {}
    for left, right in (("candidate", "fixed"), ("candidate", "copy"), ("fixed", "copy")):
        label = left + "/" + right
        diffs = [{k: runs[left, i][k] - runs[right, i][k] for k in keys} for i in repetitions]
        paired = {k: statistics.median(d[k] for d in diffs) for k in keys}
        require(abs(paired["official"] - block["medianPairedCpuMillisecondsDifference"][label]) <= 0.000051,
                "Disagreement with the published primary result")
        pairs[label] = dict(medians=paired, positive={k: sum(d[k] > 0 for d in diffs) for k in keys},
                            differences=diffs)
    return dict(artifact=block["artifact"], url=block["url"], cpu=block["cpu"], arms=medians, pairs=pairs,
                runs={a: [runs[a, i] for i in repetitions] for a in ARMS})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path, nargs="?", default=Path("artifacts/slow-pair"))
    parser.add_argument("--index", type=Path, default=INDEX)
    parser.add_argument("--json", action="store_true", help="Include all paired differences, counts and arm medians")
    args = parser.parse_args()
    blocks = [compare(args.directory, b) for b in json.loads(args.index.read_text())["nativeBlocks"]
              if b["profile"] == "stream-comparison"]
    require(len(blocks) == 4, "Expected four comparison archives")
    if args.json:
        print(json.dumps(blocks, indent=2))
        return
    print("Host and reference | Official CPU | Scraped CPU | User | System | JIT elapsed | Compilations | IL bytes")
    print("--- | ---: | ---: | ---: | ---: | ---: | ---: | ---:")
    for block in blocks:
        for arm in ("fixed", "copy"):
            values = block["pairs"]["candidate/" + arm]["medians"]
            host = block["cpu"].removeprefix("Model name: ").strip().replace("Intel(R) Xeon(R) ", "Xeon ")
            print(f"[{host}]({block['url']}) / {arm}", end="")
            for k in ("official", "process", "user", "system", "jit", "methods", "il"):
                print(f" | {values[k]:+.2f}", end="")
            print()


if __name__ == "__main__":
    main()
