"""Reconstruct the actual frozen nearest-rank Responses p99 after joining all 1,000 requests."""
from collections import Counter,defaultdict
from contextlib import nullcontext
from hashlib import sha256
from math import ceil
from pathlib import Path
from statistics import mean,median
from zipfile import ZipFile
import gzip,json,sys,runpy
from math import isclose,ulp

EPOCH_TICKS=621355968000000000
from financial import us,decode_audits

def parse(stream):
    head=next(stream).decode().strip().split("\t");assert len(head)==5 and head[0] in ("v1","v2")
    pid,hz,opened,errors=map(int,head[1:]);assert pid>0 and hz>0 and opened==errors==0
    requests={}; spans=defaultdict(lambda:defaultdict(list))
    for l in stream:
        v=l.decode().strip().split("\t");kind,ident=v[:2]
        if kind=="request":
            assert ident not in requests and len(v)==(13 if head[0]=="v2" else 11)
            start,sa,su,sb,end,ea,eu,eb=map(int,v[3:11])
            assert start<=sa<=sb<end<=ea<=eb
            requests[ident]={"auditKeyHash":v[2],"start":start,"startClock":[sa,su,sb],"end":end,"endClock":[ea,eu,eb]}
            if head[0]=="v2":
                req=requests[ident];req["authenticatedUtcTicks"],req["billedUtcTicks"]=map(int,v[11:13]);assert req["authenticatedUtcTicks"]>0 and req["billedUtcTicks"]>0
        else:
            assert len(v)==4 and kind in ("auth","upstream","usage")
            a,b=map(int,v[2:]);assert a<=b
            spans[ident][kind].append([a,b])
    assert len(requests)==1000 and set(requests)==set(spans)
    assert len({r["auditKeyHash"] for r in requests.values()})==1000
    for ident,r in requests.items():
        assert set(spans[ident])=={"auth","upstream","usage"}
        r["spans"]=dict(spans[ident])
    return {"version":head[0],"pid":pid,"frequency":hz,"requests":requests}

def read_request_logs(stream,financial):
    decoder=runpy.run_path(str(Path(__file__).with_name("billing-dump.py")))["read_timers"]
    rows=decoder(stream,financial)
    # The decoder already binds every ID and both UTC values to the frozen financial receipt.
    selected=defaultdict(list)
    for item in financial["requests"]:
        if not (item["requestType"]=="responses" and item["status"]==200 and item["inputTokens"]==10 and item["outputTokens"]==5 and float(item["cost"])>0):continue
        ident=item["id"];stamp,billed,elapsed=rows[ident]
        assert stamp==billed and elapsed>0
        selected[billed].append((ident,elapsed))
    return selected

def project_ticks(value,clock,hz):
    before,utc,after=clock
    delta=(value-utc)*hz//10_000_000
    return before+delta,after+delta

def late_log(request,stamp,usage_end,client_end,timers,multiplicity,hz):
    raw=request["billedUtcTicks"]
    billed=(raw-EPOCH_TICKS)//10
    candidates=timers.get(billed,[])
    result={"capturedBillingUtcTicks":raw,"storedBillingUtcMicrosKey":billed,"capturedRequestsAtKey":multiplicity,
            "candidateRowIds":[oid for oid,_ in candidates],"subMicrosecondTicks":raw-EPOCH_TICKS-billed*10}
    if not candidates:
        result["join"]="missing";return result
    if len(candidates)!=1 or multiplicity!=1:
        result["join"]="ambiguous";return result
    oid,duration=candidates[0]
    value=duration*10_000
    ticks=round(value);residual=abs(ticks-value)
    assert residual<=max(16*ulp(value),1e-7),("non-TimeSpan duration",duration,residual)
    late=request["authenticatedUtcTicks"]+ticks
    audit_us=us(stamp);audit_floor=EPOCH_TICKS+audit_us*10
    la,lb=project_ticks(late,request["startClock"],hz);lc,ld=project_ticks(late,request["endClock"],hz);lo,hi=min(la,lc),max(lb,ld)
    ms=lambda diff:1000*diff/hz
    result.update(join="unique",id=oid,storedTimestampUtcMicros=billed,storedBilledAtUtcMicros=billed,storedResponseTimeMs=duration,
           recoveredDurationTicks=ticks,recoveryResidualIn100nsTicks=residual,lateLogUtcTicks=late,lateLogMonotonicBounds=[lo,hi],
           auditToLateLogUtcMs=[(late-audit_floor-9)/10000,(late-audit_floor)/10000],
           lateLogToUsageStopMs=[ms(usage_end-hi),ms(usage_end-lo)],lateLogToHostStopMs=[ms(request["end"]-hi),ms(request["end"]-lo)],
           lateLogToClientValidatedMs=[ms(client_end-hi),ms(client_end-lo)],lateLogClockEnvelopeMs=ms(hi-lo))
    return result

def project_utc(stamp,clock,hz):
    before,utc,after=clock
    delta=((us(stamp)*10+621355968000000000)-utc)*hz//10_000_000
    return before+delta-hz//1_000_000,after+delta+hz//1_000_000

def quantify(trace,raw,obs,audits,logical,score=None,timers=None):
    hz=trace["frequency"]; pid=trace["pid"];requests=trace["requests"]
    allq=raw["measured"]["requests"];client=raw["summary"]
    assert hz==raw["stopwatchFrequency"] and raw["passed"] and raw["configuration"]["concurrency"]==4
    assert client["measuredRequests"]==client["validated"]==len(allq)==1000 and not client["failures"]
    assert all(obs[k]["processId"]==pid and obs[k]["stopwatchFrequency"]==hz for k in ("start","end"))
    assert set(requests)=={r["id"] for r in allq}=={logical+f"-m{i:04d}" for i in range(1000)}
    keys={r["auditKeyHash"] for r in requests.values()};assert keys.issubset(audits)
    ms=lambda t:1000*t/hz
    byid={}
    v2=trace["version"]=="v2"
    if v2:assert timers is not None
    billing_keys=Counter((r["billedUtcTicks"]-EPOCH_TICKS)//10 for r in requests.values()) if v2 else {}
    for q in allq:
        ident=q["id"];r=requests[ident];p=q["provider"];s=r["spans"]
        assert q["validated"] and q["status"]==200 and p["completed"] and p["id"]==ident and not q["warmup"]
        assert obs["start"]["stopwatchTimestamp"]<=q["requestStartTicks"]<=r["start"]<r["end"]
        assert q["requestStartTicks"]<=q["validatedEndTicks"]<=obs["end"]["stopwatchTimestamp"]
        assert abs(q["fullyValidatedMilliseconds"]-ms(q["validatedEndTicks"]-q["requestStartTicks"]))<.0001
        auth,=s["auth"];usage,=s["usage"]
        accepted,flush=p["requestAcceptedTicks"],p["lastFlushEndTicks"]
        hits=[h for h in s["upstream"] if h[0]<=accepted<=h[1]]
        upstream,=hits
        assert all(r["start"]<=a<=b<=r["end"] for a,b in [auth,usage,*s["upstream"]])
        stamp=audits[r["auditKeyHash"]];a,b=project_utc(stamp,r["startClock"],hz);c,d=project_utc(stamp,r["endClock"],hz)
        lo,hi=min(a,c),max(b,d)
        assert hi>=r["start"] and lo<=r["end"]
        avg=(lo+hi)//2; minimum,maximum=ms(q["validatedEndTicks"]-hi),ms(q["validatedEndTicks"]-lo)
        phases={"clientToHost":ms(r["start"]-q["requestStartTicks"]),"hostToAuthenticationEnd":ms(auth[1]-r["start"]),
            "authenticationEndToProviderAccepted":ms(accepted-auth[1]),"providerAcceptedToLastFlush":ms(flush-accepted),
            "lastProviderFlushToAuditMidpoint":ms(avg-flush),"auditMidpointToHostStop":ms(r["end"]-avg),"hostStopToClientValidated":ms(q["validatedEndTicks"]-r["end"])}
        assert abs(sum(phases.values())-q["fullyValidatedMilliseconds"])<.0001
        byid[ident]={"id":ident,"fullyValidatedMilliseconds":q["fullyValidatedMilliseconds"],"requestStartTicks":q["requestStartTicks"],"headersTicks":q["headersTicks"],
              "firstBodyReadTicks":q["firstBodyReadTicks"],"firstContentReadTicks":q["firstContentReadTicks"],"bytesRead":q["bytesRead"],"positiveBodyReads":q["bodyReads"],
              "clientResponseIntervalsMs":{"headersToFirstBodyRead":ms(q["firstBodyReadTicks"]-q["headersTicks"]),
                 "firstBodyReadToValidation":ms(q["validatedEndTicks"]-q["firstBodyReadTicks"]),"headersToValidation":ms(q["validatedEndTicks"]-q["headersTicks"]),
                 "firstBodyReadToHostStop":ms(r["end"]-q["firstBodyReadTicks"]),"hostStopToValidation":ms(q["validatedEndTicks"]-r["end"])},
              "validatedEndTicks":q["validatedEndTicks"],"providerAcceptedTicks":accepted,"providerLastFlushTicks":flush,
              "upstreamForProvider":upstream,"host":r,"successAuditUtc":stamp,"auditTickBounds":[lo,hi],"clockEnvelopeMs":ms(hi-lo),"hostStopAfterObserverEnd":r["end"]>obs["end"]["stopwatchTimestamp"],
              "signedAuditToClientValidatedMs":[minimum,maximum],"signedUsageEndToClientValidatedMs":ms(q["validatedEndTicks"]-usage[1]),
              "activityIntervalsMs":{"hostStartToUsageStart":ms(usage[0]-r["start"]),"usageActivityDuration":ms(usage[1]-usage[0]),
                 "authenticationEndToOutboundHttpStart":ms(upstream[0]-auth[1]),"outboundHttpStartToProviderAccepted":ms(accepted-upstream[0]),
                 "lastProviderFlushToOutboundHttpStop":ms(upstream[1]-flush),"outboundHttpStopToAuditMidpoint":ms(avg-upstream[1]),
                 "auditMidpointToUsageStop":ms(usage[1]-avg),"usageStopToHostStop":ms(r["end"]-usage[1])},
              "phasesMs":phases}
        if v2:
            billing_key=(r["billedUtcTicks"]-EPOCH_TICKS)//10
            byid[ident]["requestLog"]=late_log(r,stamp,usage[1],q["validatedEndTicks"],timers,billing_keys[billing_key],hz)
    join_counts=Counter(rec["requestLog"]["join"] for rec in byid.values()) if v2 else {}
    if v2:
        unique=[rec["requestLog"]["id"] for rec in byid.values() if rec["requestLog"]["join"]=="unique"]
        assert len(unique)==len(set(unique))
    ordered=sorted(allq,key=lambda r:r["fullyValidatedMilliseconds"])
    rank=ceil(len(ordered)*.99);scored=ordered[rank-1];val=scored["fullyValidatedMilliseconds"]
    assert abs(val-client["fullyValidatedMilliseconds"]["p99"])<.0001 and (score is None or abs(val-score)<.0001)
    same=[r["id"] for r in ordered if r["fullyValidatedMilliseconds"]==val]
    metrics=Counter()
    for rec in byid.values():
        lo,hi=rec["signedAuditToClientValidatedMs"]
        metrics["auditAfterValidated" if hi<0 else "auditBeforeValidated" if lo>0 else "clockEnvelopesOverlap"]+=1
    return {"logicalCase":logical,"pid":pid,"n":len(byid),"frequency":hz,"nativeNearestRank":rank,"frozenP99Milliseconds":val,
            "p99RequestId":scored["id"],"allTiedP99RequestIds":same,"p99":byid[scored["id"]],"auditRelativeToValidation":dict(metrics),"requestLogJoinCounts":dict(join_counts),
            "maximumLocalClockEnvelopeMs":max(r["clockEnvelopeMs"] for r in byid.values()),"requests":list(byid.values())}

def dump(dest,payload):
    opener=gzip.open if dest.suffix==".gz" else open
    with opener(dest,"wt",encoding="utf-8") as f:json.dump(payload,f,separators=(",",":"));f.write("\n")

def analyze(source,out):
    with (nullcontext() if source.is_dir() else ZipFile(source)) as archive:
        def op(n):return (source/n).open("rb") if archive is None else archive.open("phase3-gateway/"+n)
        def get(n):
            with op(n) as f:return json.load(f)
        q=get("qualification-state.json");s=get("core-summary.json")
        assert q["interleavedControl"] and s["collectionValidated"] and s["allWorkloadsPassed"] and get("published-input-integrity.json")["passed"]
        assert all(a["financialInvariantsPassed"] and a["recordedSpendConservationPassed"] for a in q["financial"])
        selected=[r for r in s["runs"] if r["case"]=="responses-json"];assert len(selected)==18
        results=[]
        for role in ("fixed","legacy","candidate"):
            selected_role=[r for r in selected if r["cohort"]==role];assert {r["run"] for r in selected_role}==set(range(1,7))
            prepared=[];keys=[]
            for r in selected_role:
                assert r["validated"]==r["requests"]==1000 and not r["failures"]
                stem="core-measure/"+r["caseId"];root=r["caseId"].removesuffix("-responses-json");assert root!=r["caseId"]
                with op("core-measure/"+root+"-gateway-responses.tsv") as f:t=parse(f)
                prepared.append((r,t,get(stem+".stdout.log"),get(stem+"-server-end.json")["window"]))
                keys.extend(a["auditKeyHash"] for a in t["requests"].values())
            assert len(keys)==len(set(keys))==6000
            with op(role+"-database.sql") as f:audits=decode_audits(f,get("accounting/"+role+"/postgres.json"),set(keys),b"/v1/responses")
            versions={t["version"] for r,t,raw,obs in prepared};assert len(versions)==1
            timers=None
            if "v2" in versions:
                with op(role+"-database.sql") as f:timers=read_request_logs(f,get("accounting/"+role+"/postgres.json"))
            for r,t,raw,obs in prepared:
                result=quantify(t,raw,obs,audits,r["logicalCaseId"],r["metrics"]["p99Milliseconds"],timers)
                result.update(role=role,history=r["run"]);results.append(result)
        dump(out,{"windows":results,"totalValidatedAndJoined":sum(w["n"] for w in results)})

if __name__=="__main__":analyze(Path(sys.argv[1]),Path(sys.argv[2]))
