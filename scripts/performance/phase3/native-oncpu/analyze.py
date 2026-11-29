"""Match sampled on-CPU time to the six genuine paired Gateway CPU observations."""
from collections import Counter
import json
from pathlib import Path
import runpy
import statistics
import sys

BASE = "96ffd94da1286becc60404858c948824235bea93"
HEAD = "10d9190d52d764a547841c696e4daa8edaca4b61"
TARGETS = ("enhanced-tools","standard-slow")
METRIC = "serverWindowCpuMillisecondsPerValidated"


def family(frame):
    sym = frame["symbol"].casefold()
    dso = frame["dso"].casefold()
    if "kernel" in dso or "vmlinux" in dso:
        return "kernel"
    if "libclrjit" in dso or "methoddesc::dojit" in sym:
        return "JIT"
    if any(s in sym for s in ("gc_heap", "gcgc", "gcinterface", "gcenv", "wks::gc","svr::gc")):
        return "GC"
    if "enhancedsseresponsewriter" in sym:
        return "Gateway SSE writer"
    if "streamingmetricscollector" in sym:
        return "Gateway streaming metrics"
    if "boundedstringaccumulator" in sym or "streamingaccumulatorstate" in sym:
        return "Gateway streaming accumulation"
    if "chatendpoints" in sym or "chatservice" in sym:
        return "Gateway chat"
    if "system.text.json" in sym or "utf8" in sym or "jsonserializer" in sym:
        return "JSON or UTF-8"
    if "kestrel" in sym or "system.io.pipelines" in sym:
        return "Kestrel or pipelines"
    if "npgsql" in sym or "entityframeworkcore" in sym or "wolverine" in sym:
        return "database or messaging"
    if frame["symbol"].strip() in ("","[unknown]","unknown") or sym.startswith("0x"):
        return "unresolved"
    if "conduitllm" in sym:
        return "other Conduit"
    if "libcoreclr" in dso:
        return "other CLR native"
    return "other resolved"


def summarize_window(events, meta, snapshot, count):
    start = snapshot["start"]
    end = snapshot["end"]
    pid = start["processId"]
    assert pid == end["processId"] == meta["pid"]
    hz = start["stopwatchFrequency"]
    assert hz == end["stopwatchFrequency"] and hz > 0
    lo,hi = [s["stopwatchTimestamp"]*1_000_000_000//hz for s in (start,end)]
    assert meta["enableAckNs"] <= lo < hi <= meta["disableRequestedNs"]
    assert len(events) == meta["decodedSamples"] == meta["rawRecords"]["samples"]
    assert all(meta["rawRecords"][k] == 0 for k in ("lostEvents","lostSamples","throttle","unthrottle"))
    assert all(s["pid"]==pid and s["periodNs"]>0 for s in events)
    kept = [s for s in events if lo <= s["stampNs"] <= hi]
    assert kept
    self_ms = Counter()
    inclusive_ms = Counter()
    methods = Counter()
    threads = Counter()
    for s in kept:
        weight = s["periodNs"]/1e6/count
        frames = s["frames"]
        assert frames
        f = frames[0]
        if s.get("managedLeaf"):
            f = dict(f,symbol=s["managedLeaf"]["symbol"],dso="managed perf map")
            frames = [f,*frames[1:]]
        self_ms[family(f)] += weight
        methods[f["symbol"]+" ("+f["dso"]+")"] += weight
        threads[s["comm"]] += weight
        for group in {family(frame) for frame in frames}:
            inclusive_ms[group] += weight
    observed = (end["totalCpuMilliseconds"]-start["totalCpuMilliseconds"])/count
    sampled = sum(self_ms.values())
    assert observed > 0 and abs(sampled-sum(methods.values())) < .00001
    return {"pid":pid,"requests":count,"samples":len(kept),"observerCpuMsPerRequest":observed,
            "sampledCpuMsPerRequest":sampled,"coverageFraction":sampled/observed,"exclusiveMsPerRequest":self_ms,
            "stackInclusiveMsPerRequest":inclusive_ms,"leafMsPerRequest":methods,"threadMsPerRequest":threads}


def analyze(root):
    tools = Path(__file__).resolve().parents[3]/"qualification"
    parse = runpy.run_path(str(tools/"profile.py"))["samples"]
    resolve = runpy.run_path(str(tools/"perf-managed.py"))["resolved_samples"]
    def read(name):
        return json.loads((root/name).read_bytes())
    q = read("qualification-state.json")
    assert (q["profile"],q["architecture"],q["baselineRevision"],q["candidateRevision"]) == ("main","Arm64",BASE,HEAD)
    assert len(q["financial"])==3 and all(x["financialInvariantsPassed"] and x["recordedSpendConservationPassed"] for x in q["financial"])
    assert read("published-input-integrity.json")["passed"]
    pubs = {x["id"]:{f["path"][len(x["id"]):]:f["sha256"] for f in x["files"]}
            for x in read("source-bindings.json") if x["id"] in ("fixed","legacy","candidate")}
    assert len(pubs["fixed"])==179 and pubs["fixed"]==pubs["legacy"]!=pubs["candidate"]
    summary = read("summary.json")
    core = read("core-summary.json")
    assert all(s["collectionValidated"] and s["allWorkloadsPassed"] for s in (summary,core))
    assert len(summary["runs"])==414 and len(core["runs"])==126
    assert sum(r["validated"] for r in summary["runs"])==72360 and sum(r["validated"] for r in core["runs"])==126000
    assert len(list((root/"measure").glob("*-oncpu.perf-meta.json")))==36
    manifest = {r["caseId"]:r for r in read("measure/manifest.json")}
    groups = {}
    for case in TARGETS:
        rows = {}
        for r in summary["runs"]:
            if r["case"]!=case:
                continue
            stem = "measure/"+r["caseId"]
            snapshot = read(stem+"-server-end.json")["window"]
            n = r["requests"]
            assert n==r["validated"] and r["failures"]==0
            meta = read(stem+"-oncpu.perf-meta.json")
            assert manifest[r["caseId"]]["gatewayProcessId"]==meta["pid"]
            decoded = parse((root/(stem+"-oncpu.perf-script.txt")).read_text())
            events = list(resolve(root/(stem+"-oncpu.perf.data"),root/(stem+"-oncpu.perf.map"),decoded))
            result = summarize_window(events,meta,snapshot,n)
            assert abs(result["observerCpuMsPerRequest"]-r["metrics"][METRIC])<.00001
            rows[r["run"],r["cohort"]] = result
        assert len(rows)==18
        sides = {}
        for c in summary["comparisons"]:
            if c["case"]!=case:
                continue
            a,b = c["baseline"],c["candidate"]
            cpu = lambda i,role:rows[i,role]["observerCpuMsPerRequest"]
            ratio = lambda i:cpu(i,b)/cpu(i,a)
            mid = sorted(range(1,7),key=ratio)[2:4]
            m = c["metrics"][METRIC]
            assert abs(statistics.mean(map(ratio,mid))-m["medianPairedRatio"])<1e-8
            deltas = {}
            for key in ("exclusiveMsPerRequest","stackInclusiveMsPerRequest","leafMsPerRequest","threadMsPerRequest"):
                names = set.union(*(set(rows[i,role][key]) for i in mid for role in (a,b)))
                values = {name:statistics.mean(rows[i,b][key].get(name,0)-rows[i,a][key].get(name,0) for i in mid) for name in names}
                deltas[key] = dict(sorted(values.items(),key=lambda p:-abs(p[1]))[:80])
            sides[a+"->"+b] = {"observerPercent":100*(m["medianPairedRatio"]-1),"stageCpuGate":m["status"],
                "allMetricMisses":[k for k,v in c["metrics"].items() if v["status"]=="outside-working-threshold"],
                "middleRepetitions":mid,"observerDeltaMsPerRequest":statistics.mean(cpu(i,b)-cpu(i,a) for i in mid),
                "sampledDeltaMsPerRequest":statistics.mean(rows[i,b]["sampledCpuMsPerRequest"]-rows[i,a]["sampledCpuMsPerRequest"] for i in mid),
                "signedDifferences":deltas}
        assert len(sides)==4
        for r in rows.values():
            r["leafMsPerRequest"] = dict(r["leafMsPerRequest"].most_common(50))
        groups[case] = {"windows":{f"{i}-{arm}":r for (i,arm),r in rows.items()},"comparisons":sides}
    return {"scope":"Separate diagnostic run with perf maps enabled. Inclusive stack families can overlap. Scorer uses the exact observer CPU, not the samples.",
            "baseline":BASE,"candidate":HEAD,"cases":groups}

if __name__=="__main__":
    root,destination=map(Path,sys.argv[1:])
    result = analyze(root)
    destination.write_text(json.dumps(result,indent=2)+"\n")
    for case,group in result["cases"].items():
        print(case, {k:(v["middleRepetitions"],v["observerPercent"],v["stageCpuGate"]) for k,v in group["comparisons"].items()})
