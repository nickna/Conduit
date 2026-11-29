"""Score the instrumented tier crossover as mechanism evidence from an identical binary."""
from bisect import bisect_left
from collections import Counter
import gzip
from hashlib import sha256
from itertools import permutations
import json
from math import log
from pathlib import Path
import runpy
from statistics import mean, median
import sys

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[3]
ARMS = ("fixed", "legacy", "candidate")
MODES = ("default", "single")
CPU = "serverWindowCpuMillisecondsPerValidated"
INCLUSIVE = "inclusiveCpuMillisecondsPerValidated"
SOURCE = "96ffd94da1286becc60404858c948824235bea93"
FOCUS = {"pressure-standard-fast": INCLUSIVE, "pressure-standard-paced": CPU}
DISCOVERY = {3, 4, 5, 7}
read = lambda path: json.loads(path.read_bytes())
thread = runpy.run_path(str(HERE / "thread-time.py"))
perf = runpy.run_path(str(HERE / "profile.py"))


def add(counter, source, mul=1):
    for k, v in source.items():
        counter[k] += mul * v


def samples(prefix, pid):
    file = lambda suffix: Path(str(prefix) + suffix)
    meta = read(file(".perf-meta.json"))
    assert meta["pid"] == pid
    for name, digest in meta["artifactSha256"].items():
        assert Path(name).name == name and sha256((prefix.parent / name).read_bytes()).hexdigest() == digest
    attr, counts = perf["raw_records"](file(".perf.data"))
    assert attr == meta["actualEvent"] and counts == meta["rawRecords"] and counts["samples"] == meta["decodedSamples"]
    assert not any(v for k, v in counts.items() if k != "samples")
    vals = []
    for row in perf["samples"](file(".perf-script.txt").read_text("utf-8", errors="replace")):
        assert row["pid"] == pid and row["periodNs"] > 0
        frames = row["frames"]
        assert frames
        tier = row["comm"] == ".NET Tiered JIT"
        comp = [Path(f["dso"]).name == "libclrjit.so" for f in frames]
        category = ("tierThread" if tier else "otherThread") + ("CompilerLeaf" if comp[0] else "CompilerCaller" if any(comp)
                                                              else "WithoutResolvedCompilerFrame")
        vals.append((row["stampNs"], category, row["periodNs"] / 1e6))
    assert len(vals) == counts["samples"] and abs(sum(x[2] for x in vals) - meta["sampledPeriodNs"] / 1e6) < .001
    vals.sort()
    times = [x[0] for x in vals]
    def clip(start, end):
        assert meta["enableAckNs"] <= start <= end <= meta["disableRequestedNs"]
        numbers = Counter()
        for _, category, cpu in vals[bisect_left(times, start):bisect_left(times, end)]:
            numbers[category] += cpu
        return numbers
    return clip


def stamp(obs):
    return obs["stopwatchTimestamp"] * 10**9 // obs["stopwatchFrequency"]


def observation(start, end, bound, clip):
    a, b = map(stamp, (start, end))
    assert start["processId"] == end["processId"]
    actual = end["totalCpuMilliseconds"] - start["totalCpuMilliseconds"]
    lo, hi = bound(a), bound(b)
    delta = thread["deltas"](lo, hi)
    costs = {g: delta[g] for g in thread["GROUPS"]}
    sampled = clip(a, b)
    return {"processMs": actual, "threadMs": costs, "threadResidualMs": actual - sum(costs.values()),
            "sampledMs": sum(sampled.values()), "sampledCategoryMs": sampled,
            "boundaryBracketMs": max(lo["bracketMs"], hi["bracketMs"])}


def collect(download, named=False):
    stage = download / ("named-gateway" if named else "phase3-gateway")
    out = stage / "measure"
    config = read(stage / "configuration.json")
    state = read(stage / "qualification-state.json")
    source = read(download / "tier-sources.json")
    n=4 if named else 48
    assert config["tracePressureTierMethods" if named else "crossPressureTierPolicy"] and config["runs"]==n and config["architecture"]=="X64"
    assert state["qualificationCheckout"] == source["checkout"] and state["sameRevisionControl"]
    assert state["baselineRevision"] == state["candidateRevision"] == SOURCE
    assert len(state["financial"]) == 3 and all(x["financialInvariantsPassed"] and x["fullyReconciled"] and
                                               x["recordedSpendConservationPassed"] for x in state["financial"])
    assert read(download / "phase3-input-integrity.json") == read(download / "retained/frozen.json")
    assert read(stage / "published-input-integrity.json")["passed"]
    runpy.run_path(str(HERE.parent / "settle-inputs.py"))["verify"](download / "retained", stage, True)
    assert read(stage / "pressure-catalog.json")["cases"] == read(download / "retained/pressure-catalog.json")["cases"]
    assert read(stage / "phase3-method.json")["driverSha256"] == source["sources"]["scripts/performance/phase3/run-paired-gateway.ps1"]
    assert sha256((out / "run-matched.source.ps1").read_bytes()).hexdigest() == source["sources"]["scripts/qualification/run-matched.ps1"]
    schedule="named-schedule.json" if named else "schedule.json"
    assert sha256((HERE/schedule).read_bytes().replace(b"\r\n", b"\n")).hexdigest()==source["sources"]["scripts/performance/phase3/tier-diagnostic/"+schedule]
    summary = read(stage / "summary.json")
    manifest = read(out / "manifest.json")
    assert summary["collectionValidated"] and summary["allWorkloadsPassed"] and len(manifest) == len(summary["runs"]) == n*12
    rows = {r["caseId"]: r for r in summary["runs"]}
    signatures = {(r["case"], r["logicalCaseId"]): r["configurationSignature"] for r in read(download / "retained/summary.json")["runs"]}
    plan = read(HERE / schedule)
    costs, startup, trace_quality = {}, {}, {}
    for visit in plan:
        subset = [m for m in manifest if m["run"] == visit["run"]]
        assert list(dict.fromkeys(m["cohort"] for m in subset)) == visit["arms"]
        for arm in visit["arms"]:
            group = [m for m in subset if m["cohort"] == arm]
            assert [m["case"] for m in group] == visit["cases"] and len({m["gatewayProcessId"] for m in group}) == 1
            pid = group[0]["gatewayProcessId"]
            prefix = out / group[0]["providerInstanceId"]
            with gzip.open(str(prefix) + "-tier-threads.json.gz", "rt") as f:
                trace = json.load(f)
            assert trace["pid"] == pid and trace["gatewayMode"] == visit["mode"] and trace["providerPid"] == group[0]["providerProcessId"]
            expected_env = {"DOTNET_TieredCompilation":"0"} if visit["mode"] == "single" else {"DOTNET_PerfMapEnabled":"3"} if named else {}
            assert trace["gatewayOverrides"] == expected_env
            masks = read(Path(str(prefix) + "-cpu-affinity.json"))
            assert set(trace["monitorCpus"]) == set(map(int, masks["provider"].split(",")))
            assert set(trace["gatewayCpus"]) == set(map(int, masks["gateway"].split(",")))
            assert masks == {"gateway": config["cpuPlacement"]["gateway"], "provider": config["cpuPlacement"]["fixture"]}
            bound, quality = thread["timelines"](trace)
            clip = samples(Path(str(prefix) + "-tier-oncpu"), pid)
            trace_quality[prefix.name] = quality
            previous = None
            for m in group:
                r = rows[m["caseId"]]
                case = r["case"]
                assert r["validated"] == r["requests"] == 1 and r["failures"] == r["externalWarmups"] == 0 and r["sourceSha"] == SOURCE
                assert r["logicalCaseId"] == m["logicalCaseId"] == f'pressure64-r{visit["history"]}-{case}'
                assert r["configurationSignature"] == signatures[case, r["logicalCaseId"]]
                w = read(out / (r["caseId"] + "-server-end.json"))["window"]
                end = read(out / (r["caseId"] + "-retained-gc.json"))["snapshot"]
                assert end["processId"] == w["start"]["processId"] == w["end"]["processId"] == pid
                regular = observation(w["start"], w["end"], bound, clip)
                inclusive = observation(previous or w["start"], end, bound, clip)
                assert abs(regular["processMs"] - r["metrics"][CPU]) < 1e-5 and inclusive["processMs"] >= regular["processMs"]
                k = (visit["mode"], visit["history"], visit["direction"], case, arm)
                assert k not in costs
                costs[k] = {CPU: regular, INCLUSIVE: inclusive, "summary": r}
                previous = end
            identity = read(Path(str(prefix) + "-identity.json"))["snapshot"]
            startup[prefix.name] = {"mode":visit["mode"], "history":visit["history"], "direction":visit["direction"], "arm":arm,
                                    "readyMs":group[0]["readyMilliseconds"], "cpuAtReadinessMs":identity["totalCpuMilliseconds"],
                                    "cpuFromProcessStartThroughLastRetainedMs":previous["totalCpuMilliseconds"]}
    assert len(costs) == n*12 and len(startup) == len(trace_quality) == n*3
    return config, costs, startup, trace_quality


def primary(costs, case, metric):
    by_history = []
    for history in range(1, 13):
        by_mode = {}
        for mode in MODES:
            mirrors = []
            for direction in ("original", "reversed"):
                obs = [costs[mode, history, direction, case, arm][metric] for arm in ARMS]
                lo, hi = min(obs, key=lambda r:r["processMs"]), max(obs, key=lambda r:r["processMs"])
                delta = Counter()
                add(delta, hi["sampledCategoryMs"])
                add(delta, lo["sampledCategoryMs"], -1)
                mirrors.append({"signedArmSpanMs":hi["processMs"]-lo["processMs"], "logArmRange":log(hi["processMs"]/lo["processMs"]),
                                "tierThreadSpanMs":hi["threadMs"]["tieredJit"]-lo["threadMs"]["tieredJit"],
                                "workerThreadSpanMs":hi["threadMs"]["worker"]-lo["threadMs"]["worker"],
                                "threadResidualSpanMs":hi["threadResidualMs"]-lo["threadResidualMs"],
                                "sampledCategorySpanMs":delta})
            by_mode[mode] = {"meanMirrorLogArmRange":mean(r["logArmRange"] for r in mirrors), "mirrors":mirrors}
        diff = by_mode["default"]["meanMirrorLogArmRange"] - by_mode["single"]["meanMirrorLogArmRange"]
        by_history.append({"history":history, "heldOut":history not in DISCOVERY, "reductionLogRange":diff, "modes":by_mode})
    def stats(group):
        return {"histories":len(group), "lowerWithSingleTier":sum(x["reductionLogRange"] > 0 for x in group),
                "medianReductionLogRange":median(x["reductionLogRange"] for x in group)}
    return {"metric":metric, "all":stats(by_history), "heldOut":stats([x for x in by_history if x["heldOut"]]), "byHistory":by_history}


def central_replays(costs):
    result = {}
    plan = read(HERE / "schedule.json")
    for prior in read(HERE / "prior.json")["observations"]:
        key = prior["nativeRun"]
        case, metric = prior["case"], prior["metric"]
        matches = [r for r in plan if r["nativeRun"] == key]
        assert len(matches) == 2 and {r["mode"] for r in matches} == set(MODES)
        measured = {}
        for visit in matches:
            a,b = [costs[visit["mode"],visit["history"],visit["direction"],case,prior[side]][metric] for side in ("left","right")]
            sampled = Counter()
            add(sampled, b["sampledCategoryMs"])
            add(sampled, a["sampledCategoryMs"], -1)
            charged = b["processMs"] - a["processMs"]
            group = {g: b["threadMs"][g] - a["threadMs"][g] for g in thread["GROUPS"]}
            residual = b["threadResidualMs"] - a["threadResidualMs"]
            assert abs(charged - sum(group.values()) - residual) < 1e-5
            measured[visit["mode"]] = {"signedProcessMs":charged, "signedPercent":100 * charged / a["processMs"],
                                       "signedThreadMs":group,"signedThreadResidualMs":residual,
                                       "signedPerfSampleMs":sampled,"signedSampleTotalMs":b["sampledMs"]-a["sampledMs"]}
        result[key] = {**prior,"observations":measured}
    return result


def report(download):
    config, costs, startup, quality = collect(download)
    sys.path.insert(0, str(ROOT / "scripts/qualification"))
    from summarize import compare_runs
    cases = sorted({k[3] for k in costs})
    comparisons = {}
    for mode in MODES:
        for group in ("combined", "original", "reversed"):
            directions = ("original","reversed") if group == "combined" else (group,)
            for case in cases:
                for a, b in permutations(ARMS, 2):
                    pairs = [(costs[mode,i,d,case,a], costs[mode,i,d,case,b]) for i in range(1,13) for d in directions]
                    metric = compare_runs([x["summary"] for x,y in pairs], [y["summary"] for x,y in pairs], config.get("diagnosticBudgets", {}))["metrics"]
                    inc = median(y[INCLUSIVE]["processMs"]/x[INCLUSIVE]["processMs"] for x,y in pairs)
                    key="/".join((mode,group,case,a+"->"+b))
                    comparisons[key]={"metrics":metric, "inclusiveCpuMedianRatio":inc,
                                      "inclusiveCpuWithin":inc <= metric[CPU]["workingThreshold"]}
    return {"mechanismOnly":True, "primary":{k:primary(costs,k,v) for k,v in FOCUS.items()},
            "nativeCentralReplays":central_replays(costs),
            "allComparisons":comparisons,"startupAndLifetime":startup,"rawTraceQuality":quality,
            "allWindows":{"/".join(map(str,k)):{CPU:v[CPU], INCLUSIVE:v[INCLUSIVE]} for k,v in costs.items()}}


if __name__ == "__main__":
    download, output = map(Path, sys.argv[1:])
    output.write_text(json.dumps(report(download), indent=2) + "\n")
