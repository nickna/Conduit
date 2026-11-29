"""Charge every inter-window CPU millisecond to the preceding pressure case, including its JIT drain."""
import itertools
import json
import os
import statistics
import sys
from collections import Counter, defaultdict
from pathlib import Path

def verify(root,waited):
    read=lambda p:json.loads((root/p).read_bytes())
    config,state,summary=map(read,("configuration.json","qualification-state.json","summary.json"))
    runs=config["runs"]
    assert runs in (24,72) and config["crossPressureArmOrders"] and state["architecture"] in ("Arm64","X64")
    assert summary["collectionValidated"] and summary["allWorkloadsPassed"] and read("published-input-integrity.json")["passed"]
    assert all(x["fullyReconciled"] and x["financialInvariantsPassed"] and x["recordedSpendConservationPassed"] for x in state["financial"])
    manifest=read("measure/manifest.json")
    assert len(manifest)==len(summary["runs"])==12*runs
    if "PR1778_SETTLE_INPUTS" in os.environ:
        retained=Path(os.environ["PR1778_SETTLE_INPUTS"])
        reference=lambda name:json.loads((retained/name).read_bytes())
        frozen=read("../phase3-input-integrity.json")
        assert frozen==reference("frozen.json") and frozen["checkedFiles"]==21 and frozen["passed"]
        assert read("pressure-catalog.json")["cases"]==reference("pressure-catalog.json")["cases"]
        prior=reference("configuration.json")
        # Hosted runners can number sibling threads differently. Verify actual physical
        # role isolation and record the model and masks for both machines.
        if runs==72:
            def layout(c):
                placement=c["cpuPlacement"]
                pool=lambda name:set(placement[name].split(","))
                gateway,fixture=pool("gateway"),pool("fixture")
                siblings=[set(s.split(",")) for s in placement["siblingGroups"]]
                assert gateway and fixture and gateway.isdisjoint(fixture)
                assert set.union(*siblings)==gateway|fixture
                assert sum(map(len,siblings))==len(gateway|fixture)
                assert all(s<=gateway or s<=fixture for s in siblings)
                return tuple(tuple(sorted(len(s) for s in siblings if s<=role)) for role in (gateway,fixture))
            assert layout(config)==layout(prior)
            for prefix in {m["providerInstanceId"] for m in manifest}:
                actual=read("measure/"+prefix+"-cpu-affinity.json")
                assert actual=={"gateway":config["cpuPlacement"]["gateway"],"provider":config["cpuPlacement"]["fixture"]}
        else:
            assert config["cpuPlacement"]==prior["cpuPlacement"]
        for field in ("architecture","profile","requireStreamQuiescence","diagnosticBudgets"):
            assert config.get(field)==prior.get(field),field
        old_rows=reference("summary.json")["runs"]
        signatures={(r["case"],r["logicalCaseId"]):r["configurationSignature"] for r in old_rows}
        assert len(signatures)==48
        for arm in ("fixed","legacy","candidate"):
            visits=Counter()
            for r in summary["runs"]:
                if r["cohort"]==arm:
                    key=(r["case"],r["logicalCaseId"])
                    assert r["configurationSignature"]==signatures[key]
                    visits[key]+=1
            assert visits==Counter({key:runs//12 for key in signatures})
    rows={r["caseId"]:r for r in summary["runs"]}
    original=read("pressure-arm-order-results.json")["comparisons"]
    expected_cpu="serverWindowCpuMillisecondsPerValidated"
    by_process=defaultdict(list)
    last_snapshot={}
    by_case={}
    spans=[]
    active_drains=0
    observed_workers=0
    for v in manifest:
        name=v["caseId"];stem="measure/"+name
        r=rows[name]; assert r["validated"]==r["requests"]==1 and r["failures"]==r["externalWarmups"]==0
        w=read(stem+"-server-end.json")["window"]
        start,end=w["start"],w["end"]
        cpu=lambda sample:sample["totalCpuMilliseconds"]
        regular=cpu(end)-cpu(start)
        assert abs(regular-r["metrics"][expected_cpu])<1e-6
        settled=read(stem+"-settled-cpu.json")["snapshot"] if waited else read(stem+"-retained-gc.json")["snapshot"]
        assert start["processId"]==end["processId"]==settled["processId"]==v["gatewayProcessId"]
        assert settled["stopwatchTimestamp"]>=end["stopwatchTimestamp"] and cpu(settled)>=cpu(end)
        if waited:
            trace=read(stem+"-jit-quiet.json")
            assert trace["settled"] and trace["pid"]==start["processId"] and not settled["inducedFullGc"]
            assert trace["quietSeconds"]>=trace["quietRequiredSeconds"]==1.0 and trace["timeoutSeconds"]==120.0
            tail=[item for item in trace["samples"] if item["seconds"]+1e-8>=trace["seconds"]-trace["quietSeconds"]]
            assert len(tail)>1
            runtime=lambda row:{tid:cpu_state[0] for tid,cpu_state in row["threads"].items()}
            assert all(runtime(x)==runtime(tail[-1]) and all(t[1] in ("S","I") for t in x["threads"].values()) for x in tail)
            observed_workers+=int(any(x["threads"] for x in trace["samples"]))
            active_drains+=int(any(runtime(x)!=runtime(trace["samples"][0]) for x in trace["samples"][1:]))
            spans.append(trace["seconds"])
        key=(v["run"],v["cohort"])
        group=by_process[key]
        if key in last_snapshot:
            previous=last_snapshot[key]
            assert previous["processId"]==start["processId"] and previous["stopwatchTimestamp"]<=start["stopwatchTimestamp"]
        last_snapshot[key]=settled
        lo=group[-1][1] if group else cpu(start)
        assert cpu(start)>=lo
        inclusive=cpu(settled)-lo
        assert inclusive>=regular-1e-6
        group.append((lo,cpu(settled),inclusive))
        by_case[v["case"],v["run"],v["cohort"]]=inclusive
    assert len(by_process)==3*runs
    if waited: assert observed_workers>0
    for seq in by_process.values():
        assert len(seq)==4 and abs(sum(x[2] for x in seq)-(seq[-1][1]-seq[0][0]))<1e-6
    sides=list(itertools.permutations(("fixed","legacy","candidate"),2)) if state["sameRevisionControl"] else [("fixed","legacy"),("legacy","fixed"),("fixed","candidate"),("legacy","candidate")]
    labels={"combined":range(1,runs+1),"original":range(1,runs+1,2),"reversed":range(2,runs+1,2)}
    cases=sorted({k[0] for k in by_case}); assert len(cases)==4
    checks={}
    for case in cases:
        for label,ids in labels.items():
            for a,b in sides:
                row=next(x for x in original if (x["case"],x["group"],x["baseline"],x["candidate"])==(case,label,a,b))
                metric=row["metrics"][expected_cpu]; limit=metric["workingThreshold"]
                assert limit==1.05 and metric["pairs"]==len(ids)
                ratio=statistics.median(by_case[case,i,b]/by_case[case,i,a] for i in ids)
                checks["/".join([case,label,a+"->"+b])]={"pairs":len(ids),"inclusiveRatio":ratio,"outside":ratio>limit,
                    "originalWindowRatio":metric["medianPairedRatio"],"originalWindowStatus":metric["status"]}
    result={"mode":"post-workload JIT wait" if waited else "unchanged pressure history","architecture":state["architecture"],"candidate":state["candidateRevision"],
        "baseline":state["baselineRevision"],"windows":len(rows),"validatedProcesses":len(by_process),"waits":len(spans),
        "maxWaitSeconds":max(spans,default=0),"totalWaitSeconds":sum(spans),"windowsWithTierWorker":observed_workers,
        "windowsWithTierActivityDuringDrain":active_drains,"failed":[k for k,v in checks.items() if v["outside"]],"comparisons":checks}
    return result

if __name__=="__main__":
    root=Path(sys.argv[1]); assert sys.argv[2] in ("original","settled","candidate")
    result=verify(root,sys.argv[2]!="original")
    (root/"continuous-cpu-budgets.json").write_text(json.dumps(result,indent=2)+"\n")
    print("Contiguous CPU checks:",len(result["comparisons"]),"failures:",result["failed"])
    if result["failed"]:sys.exit(3)
