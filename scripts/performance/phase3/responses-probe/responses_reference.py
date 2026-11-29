"""Track the original signed native p99 IDs through a later trace in addition to its own scored ranks."""
from bisect import bisect_left,bisect_right
from pathlib import Path
from zipfile import ZipFile
import gzip,json,sys
from responses_timing import dump

def original(archive):
    with ZipFile(archive) as z:
        def read(name):return json.loads(z.read("phase3-gateway/"+name))
        q=read("qualification-state.json");s=read("core-summary.json")
        assert q["interleavedControl"] and s["collectionValidated"] and s["allWorkloadsPassed"] and read("published-input-integrity.json")["passed"]
        assert all(f["financialInvariantsPassed"] and f["recordedSpendConservationPassed"] for f in q["financial"])
        entries={}
        for r in s["runs"]:
            if r["case"]!="responses-json":continue
            raw=read("core-measure/"+r["caseId"]+".stdout.log");qs=raw["measured"]["requests"]
            assert len(qs)==r["requests"]==r["validated"]==1000 and raw["passed"] and not r["failures"] and raw["configuration"]["concurrency"]==4
            assert all(x["validated"] and x["status"]==200 and x["id"]==x["provider"]["id"] and x["provider"]["completed"] for x in qs)
            ranked=sorted(qs,key=lambda x:x["fullyValidatedMilliseconds"]);score=ranked[989]["fullyValidatedMilliseconds"]
            assert abs(score-r["metrics"]["p99Milliseconds"])<.0001 and abs(score-raw["summary"]["fullyValidatedMilliseconds"]["p99"])<.0001
            entries[r["cohort"],r["run"]]={"id":ranked[989]["id"],"tiedIds":[v["id"] for v in qs if v["fullyValidatedMilliseconds"]==score],"p99Ms":score,"sourceSha":r["sourceSha"]}
        assert len(entries)==18
    return {"archive":archive.name,"base":q["baselineRevision"],"candidate":q["candidateRevision"],"architecture":q["architecture"]},entries

def compare(traced,archive):
    header,old=original(archive);result=[]
    for w in traced["windows"]:
        requests={q["id"]:q for q in w["requests"]};lat=sorted(q["fullyValidatedMilliseconds"] for q in requests.values());assert len(lat)==1000
        # A local two-copy smoke instruments a single physical arm. Retain each native arm's logical ID without treating it as the native request's elapsed time.
        roles=[w["role"]] if "role" in w else ["fixed","legacy","candidate"]
        for role in roles:
            native=old[role,w["history"]]
            for ident in native["tiedIds"]:
                r=requests[ident];v=r["fullyValidatedMilliseconds"]
                result.append({"nativeRole":role,"history":w["history"],"traceRole":w.get("role","local instrumented copy"),"logicalId":ident,
                   "nativeP99Ms":native["p99Ms"],"traceLatencyMs":v,"traceRankRange":[bisect_left(lat,v)+1,bisect_right(lat,v)],"sameTraceP99":v==w["frozenP99Milliseconds"],
                   "tracedAuditToClientMs":r["signedAuditToClientValidatedMs"],"tracedPhasesMs":r["phasesMs"]})
    return {"original":header,"lookup":"The same logical request ID across separate invocations. The original rank and actual new invocation rank are reported independently; no timing is transferred between hosts.","originalRankedIdsOnTrace":result}

if __name__=="__main__":
    source,archive,out=map(Path,sys.argv[1:])
    with (gzip.open if source.suffix==".gz" else open)(source,"rt",encoding="utf-8") as f:traced=json.load(f)
    dump(out,compare(traced,archive))
