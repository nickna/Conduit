"""Check binary, process, storage, actual four-request accounting, and the frozen cold schedule."""
from collections import Counter,defaultdict
from datetime import datetime
from decimal import Decimal
from hashlib import sha256
import json
from pathlib import Path
import sys
from urllib.parse import urlsplit

HERE=Path(__file__).resolve().parent
read=lambda p:json.loads(p.read_bytes())
utc=lambda s:datetime.fromisoformat(s.replace("Z","+00:00"))
D=Decimal


def binding(b,stop,group,binary,store,slot,mode,sha):
    first=group[0]
    assert b["role"]==stop["cohort"]==first["cohort"]==binary["id"]
    assert b["resource"]==stop["resource"]==store["id"] and b["slot"]==slot and b["mode"]==mode
    assert b["run"]==stop["run"]==first["run"] and b["sourceSha"]==binary["sourceSha"] and b["binary"]==binary["gateway"]
    assert b["binarySha256"]==sha and b["gatewayStartTicks"]>0 and 0<b["providerPid"]!=b["gatewayPid"]>0
    assert utc(b["gatewayLaunchUtc"]) < utc(stop["gatewayStoppedUtc"])
    assert all((r["resourceId"],r["resourceSlot"],r["gatewayProcessId"],r["providerProcessId"],r["cohort"],r["sourceSha"])==
               (store["id"],slot,b["gatewayPid"],b["providerPid"],binary["id"],binary["sourceSha"]) for r in group)
    assert b["postgresDatabase"]==urlsplit(store["databaseUrl"]).path[1:] and b["redisDatabase"]==int(urlsplit(store["redisUrl"]).path[1:])
    assert b["environment"]=="phase2-1766-"+store["id"].ljust(16,"-") and b["messagingBackend"]=="Wolverine" and not b["runtimeOverrides"]


def charge(logs,finance,ids,expected,start,stop,prev,actual,db):
    assert len(ids)==len(set(ids))==len(expected)==4
    group=finance["redis"]["groups"][0]; hashes=group["hashes"]
    assert all(x in hashes["spend_reservations_settled"] and
               D(str(hashes["spend_reservations_settled"][x]))/D(str(finance["redis"]["unitScale"]))==v for x,v in zip(ids,expected))
    owned=[row for row in logs if start<=utc(row["timestamp"])<=stop]
    assert len(owned)==4 and len({r["id"] for r in owned})==4
    assert all(start<=utc(r["billedAtUtc"])<=stop and r["status"]==200 and r["inputTokens"]==10 and r["outputTokens"]==5 for r in owned)
    assert all(not r["billingRequestId"] or r["billingRequestId"] in ids for r in owned)
    total=sum(expected);assert sum(D(r["cost"]) for r in owned)==total
    assert actual["database"]==db and actual["readOnly"]=="on" and not actual["failures"]
    assert actual["logCount"]==prev["logCount"]+4 and all(D(actual[k])-D(prev[k])==total for k in ("logCost","ledgerDebit","spent"))
    assert D(prev["balance"])-D(actual["balance"])==total and D(prev["credits"])==D(actual["credits"])
    queues=actual["queues"]
    assert {j["schema"] for j in queues}>={"wolverine_conduit_gateway","wolverine_conduit_admin","wolverine_queues"}
    assert all(j["activeKnownSpendRows"]==0 for j in queues)
    return [r["id"] for r in owned],str(total)


def check(root,prior):
    ref=read(HERE/"reference.json");cfg=read(root/"configuration.json");out=root/"measure"
    assert cfg["architecture"]=="X64" and cfg["profile"]=="pressure64" and cfg["sameRevisionControl"] and cfg["crossPressureArmOrders"]
    mode,n=cfg["fixtureResourceMode"],cfg["runs"]; assert (mode,n) in (("slot",72),("role",24))
    state=read(root/"qualification-state.json"); summary=read(root/"summary.json"); mf=read(out/"manifest.json")
    assert state["sameRevisionControl"] and state["baselineRevision"]==state["candidateRevision"]==ref["baseline"] and state["architecture"]=="X64"
    assert summary["collectionValidated"] and summary["allWorkloadsPassed"] and len(mf)==len(summary["runs"])==n*12
    assert cfg.get("diagnosticBudgets",{})==ref["criteria"] and read(root/"pressure-catalog.json")["cases"]==ref["catalog"]
    assert read(root.parent/"phase3-input-integrity.json")==read(prior/"frozen.json")
    assert read(prior/"frozen.json")["manifestSha256"]==ref["frozen"] and read(root/"published-input-integrity.json")["passed"]
    assert len(state["financial"])==3 and all(v["fullyReconciled"] and v["recordedSpendConservationPassed"] and v["financialInvariantsPassed"] for v in state["financial"])
    defs=cfg["cohorts"]; roles=[c["id"] for c in defs]; assert roles==["fixed","legacy","candidate"]
    comp={r["caseId"]:r for r in summary["runs"]};account={}; expected={}; settled={};prev={}; db_rows=defaultdict(set); used=defaultdict(set)
    sources={r["id"]:r for r in read(root/"source-bindings.json")}; table={}
    for c in defs:
        a=c["id"]; assert c["sourceSha"]==ref["baseline"]==sources[a]["sourceSha"]
        table[a]={f["path"][len(a):]:(f["bytes"],f["sha256"]) for f in sources[a]["files"]};assert len(table[a])==179
        account[a]=read(root/"accounting"/a/"snapshot.json"); expected[a]=read(root/(a+"-financial-expectation.json"))
        receipt=read(root/(a+"-financial.json")); settled[a]={s["caseId"]:D(s["cost"]) for s in receipt["clientStates"] if s["state"]=="completed-provider-usage-settled"}
        assert receipt["fullyReconciled"] and len(settled[a])==n*4
        prev[a]=dict(logCount=0,logCost="0",ledgerDebit="0",spent=expected[a]["seedSpent"],balance=expected[a]["seedBalance"],credits=expected[a]["seedCredits"])
    assert table["fixed"]==table["legacy"]==table["candidate"] and len({c["databaseUrl"] for c in defs})==len({c["redisUrl"] for c in defs})==3
    assert len({a["postgres"]["database"] for a in account.values()})==len({a["redis"]["database"] for a in account.values()})==3
    visits=[]; used_pids=set(); global_ids=set(); last_end=None; previous_resource={}; last_retained={}; resource_gaps=Counter()
    for rep in range(1,n+1):
        target=ref["originalSchedule"][rep-1];assert target["run"]==rep
        rows=[r for r in mf if r["run"]==rep]; assert list(dict.fromkeys(r["cohort"] for r in rows))==target["arms"]
        for slot,a in enumerate(target["arms"],1):
            group=[r for r in rows if r["cohort"]==a];assert [r["case"] for r in group]==target["cases"]
            c=next(d for d in defs if d["id"]==a); physical=defs[slot-1] if mode=="slot" else c; res=physical["id"]
            prefix=group[0]["providerInstanceId"]; b=read(out/(prefix+"-resource.json")); stop=read(out/(prefix+"-resource-stop.json"))
            binding(b,stop,group,c,physical,slot,mode,table[a]["-gateway/ConduitLLM.Gateway.dll"][1])
            start=utc(b["gatewayLaunchUtc"]); end=utc(stop["gatewayStoppedUtc"]);assert last_end is None or last_end<start
            last_end=end; pid_key=(b["gatewayPid"],b["gatewayStartTicks"]);assert pid_key not in used_pids;used_pids.add(pid_key)
            if res in previous_resource:
                gap=len(visits)-previous_resource[res]-1;resource_gaps[gap]+=1
                if mode=="slot":assert gap==2
            previous_resource[res]=len(visits)
            ids=[];amounts=[];identity=read(out/(prefix+"-identity.json"))["snapshot"]
            assert identity["processId"]==b["gatewayPid"] and start<=utc(identity["utc"])<=end
            identity_clock=identity["stopwatchTimestamp"]/identity["stopwatchFrequency"]
            rest_seconds=identity_clock-last_retained[res] if res in last_retained else None
            assert rest_seconds is None or rest_seconds > 0
            first_start=None;prior_cpu=None;inclusive_sum=0.0;measured_sum=0.0
            for r in group:
                k=r["caseId"];s=comp[k]; logical=f'pressure64-r{target["history"]}-{r["case"]}'
                assert s["logicalCaseId"]==r["logicalCaseId"]==logical and s["configurationSignature"]==ref["signatures"][logical]
                assert s["requests"]==s["validated"]==1 and s["externalWarmups"]==s["failures"]==0 and r["sourceSha"]==b["sourceSha"]
                report=read(out/r["result"]); request,=report["measured"]["requests"]
                assert report["passed"] and request["validated"] and request["provider"]["completed"]
                correlation=request["requestBillingId"];assert correlation and correlation not in global_ids; global_ids.add(correlation);ids.append(correlation);amounts.append(settled[res][k])
                window=read(out/(k+"-server-end.json"))["window"]; retained=read(out/(k+"-retained-gc.json"))["snapshot"]
                assert all(point["processId"]==b["gatewayPid"] and start<=utc(point["utc"])<=end for point in (window["start"],window["end"],retained))
                lo,hi,post=(pt["totalCpuMilliseconds"] for pt in (window["start"],window["end"],retained))
                if first_start is None:first_start=prior_cpu=lo
                assert prior_cpu<=lo<=hi<=post and abs(hi-lo-s["metrics"]["serverWindowCpuMillisecondsPerValidated"])<1e-5
                inclusive_sum+=post-prior_cpu;measured_sum+=hi-lo;prior_cpu=post
            drain=read(out/(prefix+"-financial-drain.json")); assert drain["passed"] and not drain["errors"]
            last_retained[res]=retained["stopwatchTimestamp"]/retained["stopwatchFrequency"]
            end_cpu=retained["totalCpuMilliseconds"];hz=b["clockTicksPerSecond"]
            post_drain_cpu=(b["processUserTicksAfterDrain"]+b["processSystemTicksAfterDrain"])*1000/hz
            assert abs(first_start+inclusive_sum-end_cpu)<1e-5 and post_drain_cpu+2000/hz>=end_cpu and measured_sum<=inclusive_sum+1e-5
            rows_owned,cost=charge(account[res]["postgres"]["requests"],account[res],ids,amounts,start,end,prev[res],drain["finalState"],b["postgresDatabase"])
            assert not db_rows[res].intersection(rows_owned);db_rows[res].update(rows_owned);used[res].update(ids);prev[res]=drain["finalState"]
            visits.append({"run":rep,"slot":slot,"role":a,"resource":res,"pid":b["gatewayPid"],"sourceSha":b["sourceSha"],"sqlRequestLogIds":rows_owned,
                           "wireReservationIds":ids,"chargedAmount":cost,"cumulativeSqlLogs":prev[res]["logCount"],"secondsFromPriorResourceRetainedToIdentity":rest_seconds,
                           "cpuMs":{"atIdentity":identity["totalCpuMilliseconds"],"atFirstObserver":first_start,"fourMeasured":measured_sum,
                                    "fourContiguous":inclusive_sum,"throughLastRetained":end_cpu,"kernelThroughPostDrainBinding":post_drain_cpu}})
    for res,acct in account.items():
        assert db_rows[res]=={r["id"] for r in acct["postgres"]["requests"]} and used[res]==set(acct["redis"]["groups"][0]["hashes"]["spend_reservations_settled"])
    assert len(global_ids)==len(mf) and len(visits)==3*n
    return {"mode":mode,"repetitions":n,"validatedRequests":len(mf),"gatewayProcesses":len(visits),"allPerProcessLedgerDeltasExact":True,
            "originalReference":ref["artifact"],"interveningGatewaysBeforeStorageReuse":dict(resource_gaps),"visits":visits}


if __name__=="__main__":
    root,prior,output=map(Path,sys.argv[1:]); output.write_text(json.dumps(check(root,prior),indent=2)+"\n")
