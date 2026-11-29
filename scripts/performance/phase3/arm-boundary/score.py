"""Verify cold true-candidate arms and comparable budgets; the two-history replay is diagnostic."""
from collections import Counter
from itertools import permutations
import gzip
import json
from pathlib import Path
import runpy
from statistics import median
import sys

HERE=Path(__file__).resolve().parent
B=runpy.run_path(str(HERE/"bind.py"))
R=B["read"]
TIER=HERE.parent/"tier-diagnostic"
T=runpy.run_path(str(TIER/"score.py"))
N=runpy.run_path(str(TIER/"named.py"))
CPU=T["CPU"]
FOCUS="pressure-standard-paced"
ROOT=B["ROOT"]
sys.path.insert(0,str(ROOT/"scripts/qualification"))
from summarize import compare_runs

def markers(report, w):
    q,=report["measured"]["requests"]
    p=q["provider"]
    assert report["passed"] and q["validated"] and p["completed"] and p["id"]==q["id"]
    assert report["stopwatchFrequency"]==w["start"]["stopwatchFrequency"]==w["end"]["stopwatchFrequency"]==10**9
    ticks={"observerStart":T["stamp"](w["start"]),"clientRequestStart":q["requestStartTicks"],
           "providerAccepted":p["requestAcceptedTicks"],"providerFirstContentWrite":p["firstContentWriteBeginTicks"],
           "providerLastFlush":p["lastFlushEndTicks"],"clientValidated":q["validatedEndTicks"],"observerEnd":T["stamp"](w["end"])}
    # A provider flush may schedule its continuation after the client sees the final SSE bytes.
    # For that genuine overlap keep independent clocks and sort those two endpoints before partitioning.
    names=list(ticks)
    assert all(ticks[a]<=ticks[b] for a,b in zip(names[:3],names[1:4]))
    assert ticks["providerFirstContentWrite"]<=min(ticks["clientValidated"],ticks["providerLastFlush"])
    assert max(ticks["clientValidated"],ticks["providerLastFlush"])<=ticks["observerEnd"]
    extra={k:q[k] for k in ("headersTicks","firstBodyReadTicks","firstContentReadTicks","lastBodyReadTicks")}
    extra.update({k:p[k] for k in ("roleWriteBeginTicks","firstContentFlushEndTicks","usageFlushEndTicks","doneWriteBeginTicks","handlerEndTicks")})
    return ticks,extra

def capture(prefix,pid,provider,masks):
    with gzip.open(str(prefix)+"-tier-threads.json.gz","rt") as f:
        trace=json.load(f)
    assert trace["pid"]==pid and trace["providerPid"]==provider
    assert trace["gatewayMode"]=="named" and trace["gatewayOverrides"]=={"DOTNET_PerfMapEnabled":"3"}
    assert set(trace["monitorCpus"])==set(map(int,masks["provider"].split(",")))
    assert set(trace["gatewayCpus"])==set(map(int,masks["gateway"].split(",")))
    bound,quality=T["thread"]["timelines"](trace)
    clip=T["samples"](Path(str(prefix)+"-tier-oncpu"),pid)
    joined,methods=N["joined"](prefix)
    raw=N["reader"]["chains"](Path(str(prefix)+"-tier-oncpu.perf.data"))
    cpu_mode={key:mode for key,mode,_,_ in raw}
    labeled=[]
    stream=T["perf"]["samples"](Path(str(prefix)+"-tier-oncpu.perf-script.txt").read_text("utf-8",errors="replace"))
    for sample in stream:
        key=tuple(sample[k] for k in ("pid","tid","stampNs","periodNs"))
        mode=cpu_mode.pop(key)
        assert mode in (1,2) and key[0]==pid
        label=T["thread"]["family"](sample["comm"])+("/kernel" if mode==1 else "/user")
        labeled.append((sample["stampNs"],label,sample["periodNs"]/1e6))
    assert not cpu_mode and len(labeled)==len(joined)
    def segment(lo,hi):
        a,b=bound(lo),bound(hi)
        sched=T["thread"]["deltas"](a,b)
        categories=clip(lo,hi)
        spans=N["span_window"](joined,methods,lo,hi)
        labels=Counter()
        for stamp,label,ms in labeled:
            if lo<=stamp<hi: labels[label]+=ms
        assert abs(sum(labels.values())-sum(categories.values()))<1e-4
        assert abs(sum(labels.values())-spans["counts"]["allSampledMs"])<1e-4
        return {"schedulerMs":sched,"schedulerBoundaryBracketMs":max(a["bracketMs"],b["bracketMs"]),
                "sampledMs":sum(labels.values()),"sampledByThreadAndModeMs":labels,"sampledCompilerStacksMs":categories,
                "namedCompilerCounts":spans["counts"],"namedMethodCpuMs":spans["methodCpuMs"],"managedCallerCpuMs":spans["observedCallerCpuMs"]}
    return segment,quality

def report(download,mode):
    src=R(download/"arm-boundary-sources.json")
    stage=download/(mode+"-gateway"); out=stage/"measure"
    config=R(stage/"configuration.json");state=R(stage/"qualification-state.json");summary=R(stage/"summary.json");m=R(out/"manifest.json")
    assert config["armBoundaryMode"]==mode and config["runs"]==12 and config["architecture"]=="Arm64"
    assert state["qualificationCheckout"]==src["checkout"] and not state["sameRevisionControl"]
    assert state["baselineRevision"]==B["BASE"] and state["candidateRevision"]==B["PR"]
    assert state["primaryCollectionValidated"] and len(state["financial"])==3
    assert all(x["financialInvariantsPassed"] and x["fullyReconciled"] and x["recordedSpendConservationPassed"] for x in state["financial"])
    assert R(download/"phase3-input-integrity.json")==R(download/"retained/frozen.json")
    assert R(stage/"published-input-integrity.json")["passed"]
    runpy.run_path(str(HERE.parent/"settle-inputs.py"))["verify"](download/"retained",stage,False)
    assert R(stage/"pressure-catalog.json")["cases"]==R(download/"retained/pressure-catalog.json")["cases"]
    assert R(stage/"phase3-method.json")["driverSha256"]==src["sources"]["scripts/performance/phase3/run-paired-gateway.ps1"]
    from hashlib import sha256
    prior=R(download/"prior-publications.json")
    pins=runpy.run_path(str(HERE.parent/"settle-inputs.py"))["fingerprints"](R(stage/"source-bindings.json"))
    assert prior["priorSha256"]==B["LAST"] and sha256(json.dumps(pins,sort_keys=True,separators=(",",":")).encode()).hexdigest()==prior["publicationDigest"]
    assert sha256((out/"run-matched.source.ps1").read_bytes()).hexdigest()==src["sources"]["scripts/qualification/run-matched.ps1"]
    assert sha256((HERE/"schedule.json").read_bytes().replace(b"\r\n",b"\n")).hexdigest()==src["sources"]["scripts/performance/phase3/arm-boundary/schedule.json"]
    assert summary["allWorkloadsPassed"] and summary["collectionValidated"] and len(m)==len(summary["runs"])==144
    rows={v["caseId"]:v for v in summary["runs"]}
    sigs={(r["case"],r["logicalCaseId"]):r["configurationSignature"] for r in R(download/"retained/summary.json")["runs"]}
    plan=R(HERE/"schedule.json")
    observations={}; costs={}; trace_quality={}; seen=set()
    for visit in plan:
        n=visit["nativeRun"]; subgroup=[v for v in m if v["run"]==visit["run"]]
        assert list(dict.fromkeys(v["cohort"] for v in subgroup))==visit["arms"]
        for arm in visit["arms"]:
            g=[v for v in subgroup if v["cohort"]==arm];p=out/g[0]["providerInstanceId"]
            assert [v["case"] for v in g]==visit["cases"] and len({v["gatewayProcessId"] for v in g})==1
            pid=g[0]["gatewayProcessId"]; assert pid not in seen;seen.add(pid)
            ready=R(Path(str(p)+"-readiness-clock.json")); ident=R(Path(str(p)+"-identity.json"))["snapshot"]
            expected=B["PR"] if arm=="candidate" else B["BASE"]
            assert ready["gatewayPid"]==pid==ident["processId"] and ready["sourceSha"]==expected
            assert ready["stopwatchFrequency"]==10**9 and ready["readyObservedTicks"]<=T["stamp"](ident)
            masks=R(Path(str(p)+"-cpu-affinity.json"))
            assert masks=={"gateway":config["cpuPlacement"]["gateway"],"provider":config["cpuPlacement"]["fixture"]}
            if mode=="trace":
                segment,quality=capture(p,pid,g[0]["providerProcessId"],masks)
                trace_quality[p.name]=quality
            else:
                assert not list(out.glob(p.name+"-tier-*"))
            previous=None
            for v in g:
                r=rows[v["caseId"]];case=r["case"]
                assert r["validated"]==r["requests"]==1 and r["failures"]==r["externalWarmups"]==0 and r["sourceSha"]==v["sourceSha"]==expected
                assert r["logicalCaseId"]==v["logicalCaseId"]==f'pressure64-r{visit["history"]}-{case}' and sigs[case,r["logicalCaseId"]]==r["configurationSignature"]
                stem=str(out/v["caseId"]);w=R(Path(stem+"-server-end.json"))["window"];post=R(Path(stem+"-retained-gc.json"))["snapshot"]
                a,b=w["start"],w["end"];prev=previous or a
                assert all(x["processId"]==pid for x in (a,b,prev,post))
                ms=lambda s,e:e["totalCpuMilliseconds"]-s["totalCpuMilliseconds"]
                cpu,inc=ms(a,b),ms(prev,post)
                assert abs(cpu-r["metrics"][CPU])<1e-5 and inc>=cpu
                costs[n,case,arm]=(r,inc)
                if case==FOCUS:
                    ticks,extra=markers(R(out/v["result"]),w)
                    ordered=sorted(ticks.items(),key=lambda item:item[1])
                    info={"pid":pid,"history":visit["history"],"order":visit["arms"],"readiness":ready,"identityTimestamp":T["stamp"](ident),
                          "identityCpuMs":ident["totalCpuMilliseconds"],"startCpuMs":a["totalCpuMilliseconds"],"endCpuMs":b["totalCpuMilliseconds"],
                          "markersNs":ticks,"additionalMarkersNs":extra,"priorRetainedOrStartNs":T["stamp"](prev),"retainedNs":T["stamp"](post),
                          "precedingCpuMs":ms(prev,a),"measuredCpuMs":cpu,"followingCpuMs":ms(b,post),"inclusiveCpuMs":inc}
                    if mode=="trace":
                        info["stages"]={left+"_"+right:segment(lo,hi) for (left,lo),(right,hi) in zip(ordered,ordered[1:])}
                        info["ordinaryWindow"]=segment(ticks["observerStart"],ticks["observerEnd"])
                        info["contiguousWindow"]=segment(T["stamp"](prev),T["stamp"](post))
                        assert abs(sum(x["sampledMs"] for x in info["stages"].values())-info["ordinaryWindow"]["sampledMs"])<1e-4
                    observations[str(n)+"/"+arm]=info
                previous=post
    assert len(seen)==36 and len(costs)==144 and len(observations)==36
    comparisons={}
    for group in ("combined","original","reversed"):
        ns=[v["nativeRun"] for v in plan if group=="combined" or v["direction"]==group]
        for case in sorted({k[1] for k in costs}):
            for a,b in (("fixed","legacy"),("legacy","fixed"),("fixed","candidate"),("legacy","candidate")):
                pairs=[(costs[n,case,a],costs[n,case,b]) for n in ns]
                result=compare_runs([x[0] for x,y in pairs],[y[0] for x,y in pairs],config.get("diagnosticBudgets",{}))
                inc=median(y[1]/x[1] for x,y in pairs);assert result["metrics"][CPU]["workingThreshold"]==1.05
                comparisons["/".join((group,case,a+"->"+b))]={"metrics":result["metrics"],"inclusiveCpuMedianRatio":inc,"inclusiveCpuWithin":inc<=1.05}
    return {"diagnosticOnly":True,"mode":mode,"centralNativeRuns":[38,66],"allComparisons":comparisons,"pacedObservations":observations,"rawTraceQuality":trace_quality}

if __name__=="__main__":
    folder,mode,dest=sys.argv[1:]
    assert mode in ("plain","trace")
    Path(dest).write_text(json.dumps(report(Path(folder),mode),indent=2)+"\n")
