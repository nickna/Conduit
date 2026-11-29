"""Extract request-owned native RequestLogs batches and retain ambiguous UTC identity joins explicitly."""
from collections import Counter
from pathlib import Path
import gzip,json,sys
from flush_events import rows

def analyze(timings,evidence,dest):
    with gzip.open(timings,"rt") as f:result=json.load(f)
    out=[]
    assert result["totalValidatedAndJoined"]==18000 and len(result["windows"])==18
    manifest=json.loads((evidence/"core-measure/manifest.json").read_bytes())
    for w in result["windows"]:
        role,h=w["role"],w["history"]
        m,=[m for m in manifest if m["case"]=="responses-json" and m["cohort"]==role and m["run"]==h]
        stem=m["providerInstanceId"]+"-gateway-requestlog-flush.tsv"
        receipt,saves=rows(evidence/"core-measure"/stem,w["pid"],w["frequency"])
        by_id={q["id"]:q for q in w["requests"]};assert len(by_id)==1000
        ms=lambda n:1000*n/w["frequency"];owned={};background=[]
        for s in saves:
            if s["owner"]=="-":
                background.append(s);continue
            ident=s["owner"];q=by_id[ident]
            assert ident not in owned and s["active"] and s["endActive"] and s["owner"]==s["endOwner"]
            assert q["host"]["start"]<=s["start"]<s["end"]<=q["host"]["end"] and s["rows"]==s["insertStatements"]
            row=dict(rows=s["rows"],start=s["start"],end=s["end"],sqlCommands=s["commands"],backendPids=s["backends"],
                  saveMs=ms(s["end"]-s["start"]),saveToFirstInsertMs=ms(s["saveStartToFirstInsertTicks"]),
                  insertCommandMs=ms(s["insertDurationTicks"]),lastInsertEndToSaveEndMs=ms(s["lastInsertEndToSaveEndTicks"]),
                  saveEndToUsageStopMs=ms(q["host"]["spans"]["usage"][0][1]-s["end"]),paidRowJoin=q["requestLog"]["join"])
            if q["requestLog"]["join"]=="unique":
                lo,hi=q["requestLog"]["lateLogMonotonicBounds"]
                row.update(sqlRequestLogId=q["requestLog"]["id"],dtoToSaveStartMs=[ms(s["start"]-hi),ms(s["start"]-lo)])
            owned[ident]=row
        assert all(s["rows"]>0 and s["rows"]<=100 for s in saves)
        ranked=w["p99RequestId"];late=[q["id"] for q in by_id.values() if q["activityIntervalsMs"]["auditMidpointToUsageStop"]>5]
        post=[q["id"] for q in by_id.values() if q["clientResponseIntervalsMs"]["firstBodyReadToValidation"]>20]
        out.append(dict(role=role,history=h,receipt=receipt,nearestRankP99=ranked,p99Ms=w["frozenP99Milliseconds"],p99DirectSave=owned.get(ranked),
                        p99DirectTrue=ranked in owned,paidTimerJoins=w["requestLogJoinCounts"],direct=owned,background=background,
                        postAuditAbove5Ids=late,postAuditAbove5Direct=sum(k in owned for k in late),
                        completeReadToValidationAbove20Ids=post,completeReadToValidationAbove20Direct=sum(k in owned for k in post if by_id[k]["positiveBodyReads"]==1)))
    with gzip.open(dest,"wt") as f:json.dump(dict(measuredRequests=18000,windows=out),f,separators=(",",":"))
    print([(r["role"],r["history"],r["p99Ms"],r["p99DirectTrue"],len(r["direct"])) for r in out])

if __name__=="__main__":analyze(*map(Path,sys.argv[1:]))
