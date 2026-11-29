"""Join completed CLR compiler spans to actual on-CPU samples and separately resolve managed callers."""
from bisect import bisect_right
from collections import Counter, defaultdict
from functools import lru_cache
from pathlib import Path
import json
import os
import runpy
import stat
import sys

HERE = Path(__file__).resolve().parent
reader = runpy.run_path(str(HERE / "raw-chain.py"))
score = runpy.run_path(str(HERE / "score.py"))
read = score["read"]


def save_map(pid, assembly, dest):
    proc = Path("/proc") / str(pid)
    assert pid > 1 and proc.stat().st_uid == os.getuid() and (proc / "exe").resolve().name == "dotnet"
    assert os.fsencode(str(assembly.resolve(strict=True))) in (proc / "cmdline").read_bytes().split(b"\0")
    fd = os.open(f"/tmp/perf-{pid}.map", os.O_RDONLY | os.O_NOFOLLOW | os.O_CLOEXEC)
    with os.fdopen(fd, "rb") as f:
        st = os.fstat(f.fileno())
        assert stat.S_ISREG(st.st_mode) and st.st_uid == os.getuid() and st.st_size > 0
        data = f.read(st.st_size)
        assert len(data) == st.st_size
    with dest.open("xb") as f:
        f.write(data)
    reader["ManagedMap"](dest)


def method_name(r, modules):
    module = modules.get(str(r["moduleId"])) or f"[unresolved module {r['moduleId']:x}]"
    return f'{Path(module).name} | {r["declaringType"]}.{r["method"]} {r["signature"]} [{r["tier"]}]'


class ThreadIntervals:
    def __init__(self, rows):
        self.rows = sorted(rows, key=lambda r:(r["begin"], -r["end"]))
        self.starts = [r["begin"] for r in self.rows]
        self.ends = []
        maximum = 0
        for r in self.rows:
            maximum = max(maximum, r["end"])
            self.ends.append(maximum)

    def current(self, clock):
        i = bisect_right(self.starts, clock) - 1
        hits = []
        while i >= 0 and self.ends[i] > clock:
            r = self.rows[i]
            if clock < r["end"]:
                hits.append(r)
            i -= 1
        if not hits:
            return None
        inner = min(hits, key=lambda r:r["end"]-r["begin"])
        if any(inner["begin"] < r["begin"] or inner["end"] > r["end"] for r in hits):
            return None
        return inner


def joined(prefix):
    filename = lambda ext: Path(str(prefix) + ext)
    methods = read(filename("-tier-methods.json"))
    clock = methods["clock"]
    assert methods["EventsLost"] == 0 and clock["frequency"] == 10**9 and methods["maxClockErrorMs"] <= 5
    tid_groups = defaultdict(list)
    for r in methods["records"]:
        assert r["begin"] <= r["end"] and r["tid"] > 0
        r["display"] = method_name(r, methods["modules"])
        tid_groups[r["tid"]].append(r)
    tids = {k:ThreadIntervals(v) for k,v in tid_groups.items()}
    mapped = reader["ManagedMap"](filename("-tier-methods.perf.map"))
    @lru_cache(None)
    def managed_frame(address, exact):
        m, uncertain = mapped.lookup(address)
        if not m or uncertain:
            return None
        if not exact:
            prev, ambiguous = mapped.lookup(address - 1)
            if ambiguous or not prev or prev["symbol"] != m["symbol"]:
                return None
        return m["symbol"]
    raw = {}
    for key, mode, ip, frames in reader["chains"](filename("-tier-oncpu.perf.data")):
        assert key not in raw and key[0] == clock["pid"]
        raw[key] = mode, ip, frames
    rows = []
    for row in score["perf"]["samples"](filename("-tier-oncpu.perf-script.txt").read_text("utf-8", errors="replace")):
        key = tuple(row[k] for k in ("pid", "tid", "stampNs", "periodNs"))
        mode, ip, frames = raw.pop(key)
        assert row["pid"] == clock["pid"]
        flags = [Path(f["dso"]).name == "libclrjit.so" for f in row["frames"]]
        compiler = "leaf" if flags[0] else "callerOnly" if any(flags) else None
        tid = tids.get(row["tid"])
        active = tid.current(row["stampNs"]) if compiler and tid else None
        caller = []
        if active:
            for i, (frame_mode, addr) in enumerate(frames):
                if frame_mode == 2 and (label := managed_frame(addr, i == 0 and mode == 2 and addr == ip)):
                    if not caller or label != caller[-1]:
                        caller.append(label)
        rows.append((row["stampNs"], row["periodNs"]/1e6, compiler, active["display"] if active else None, tuple(caller)))
    assert not raw
    return rows, methods


def span_window(rows, methods, lo, hi):
    assert methods["clock"]["ready"]["hi"] <= lo <= hi <= methods["clock"]["stop"]["lo"]
    by_method, callers, elapsed, volume = Counter(), Counter(), Counter(), Counter()
    count = Counter()
    for stamp, ms, compiler, name, caller in rows:
        if not lo <= stamp < hi:
            continue
        count["allSampledMs"] += ms
        if compiler:
            count["actualCompilerStackMs"] += ms
            count["actualCompilerLeafMs"] += ms if compiler == "leaf" else 0
            if name:
                count["namedCompilerStackMs"] += ms
                by_method[name] += ms
                if caller:
                    count["namedCompilerMsWithManagedCaller"] += ms
                    callers[name + " <- " + " <- ".join(caller[:12])] += ms
    for r in methods["records"]:
        ns = min(hi, r["end"]) - max(lo, r["begin"])
        if ns > 0:
            elapsed[r["display"]] += ns / 1e6
        if lo <= r["end"] < hi:
            volume[r["display"]] += r["ilBytes"]
            count["completedSpans"] += 1
    return {"counts":count,"methodCpuMs":by_method,"observedCallerCpuMs":callers,"summedSpanElapsedMs":elapsed,"completedIlBytes":volume}


def report(download):
    _, measured, _, _ = score["collect"](download, named=True)
    stage = download / "named-gateway/measure"
    manifest, plan = read(stage / "manifest.json"), read(HERE / "named-schedule.json")
    targets = {r["nativeRun"]:r for r in read(HERE / "prior.json")["observations"]}
    all_windows, central = {}, {}
    for visit in plan:
        ref = targets[visit["nativeRun"]]
        scopes = {}
        for arm in visit["arms"]:
            group = [v for v in manifest if v["run"] == visit["run"] and v["cohort"] == arm]
            assert len(group) == 4
            rows, methods = joined(stage / group[0]["providerInstanceId"])
            previous = None
            for v in group:
                stem = stage / v["caseId"]
                w = read(Path(str(stem)+"-server-end.json"))["window"]
                end = read(Path(str(stem)+"-retained-gc.json"))["snapshot"]
                start, finish, post = map(score["stamp"], (w["start"], w["end"],end))
                spans = {score["CPU"]:span_window(rows, methods, start, finish),
                         score["INCLUSIVE"]:span_window(rows, methods, previous or start, post)}
                previous = post
                k = ("named",visit["history"],visit["direction"],v["case"],arm)
                for metric, metrics in spans.items():
                    assert abs(metrics["counts"]["allSampledMs"] - measured[k][metric]["sampledMs"]) < 1e-5
                all_windows[v["caseId"]] = {m:r["counts"] for m,r in spans.items()}
                if v["case"] == ref["case"]:
                    scopes[arm] = spans[ref["metric"]]
        x,y = scopes[ref["left"]],scopes[ref["right"]]
        signed={}
        for tag in ("counts","methodCpuMs","observedCallerCpuMs","summedSpanElapsedMs","completedIlBytes"):
            values={k:y[tag].get(k,0)-x[tag].get(k,0) for k in set(x[tag])|set(y[tag])}
            signed[tag]=dict(sorted(values.items(),key=lambda item:-abs(item[1]))[:100 if tag!="counts" else None])
        central[visit["nativeRun"]]={**ref,"signedNamedPhase":signed,
            "leftCounts":x["counts"],"rightCounts":y["counts"],
            "signedChargedProcessMs":measured["named",visit["history"],visit["direction"],ref["case"],ref["right"]][ref["metric"]]["processMs"]-
                measured["named",visit["history"],visit["direction"],ref["case"],ref["left"]][ref["metric"]]["processMs"]}
    return {"defaultModeOnly":True,"measuredWindows":len(all_windows),"windows":all_windows,"central":central}


if __name__ == "__main__":
    if sys.argv[1] == "map":
        save_map(int(sys.argv[2]),Path(sys.argv[3]),Path(sys.argv[4]))
    elif sys.argv[1] == "score":
        Path(sys.argv[3]).write_text(json.dumps(report(Path(sys.argv[2])),indent=2)+"\n")
    else:
        raise ValueError("Expected map or score")
