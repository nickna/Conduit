"""Compare /proc scheduler CPU by thread name to the existing Gateway process window."""
from pathlib import Path
from collections import Counter
import gzip,json,statistics,sys

root=Path(sys.argv[1])
read=lambda n:json.loads((root/n).read_bytes())
manifest=read("measure/manifest.json")
q=read("qualification-state.json")
assert not q["sameRevisionControl"] and q["architecture"]=="Arm64"
assert q["baselineRevision"]=="96ffd94da1286becc60404858c948824235bea93" and q["candidateRevision"]=="10d9190d52d764a547841c696e4daa8edaca4b61"
case=sys.argv[2]
assert case in ("pressure-standard-fast","pressure-standard-paced")
assert read("published-input-integrity.json")["passed"]
assert all(x["financialInvariantsPassed"] and x["fullyReconciled"] for x in q["financial"])
result={}
for v in manifest:
    if v["case"]!=case: continue
    stem="measure/"+v["caseId"]
    w=read(stem+"-server-end.json")["window"]
    with gzip.open(root/(stem+"-kernel-cpu.json.gz"),"rt") as f: trace=json.load(f)
    assert trace["pid"]==w["start"]["processId"]==w["end"]["processId"]==v["gatewayProcessId"]
    assert w["start"]["stopwatchFrequency"]==w["end"]["stopwatchFrequency"]==10**9
    start,end=w["start"]["stopwatchTimestamp"],w["end"]["stopwatchTimestamp"]
    rows=trace["rows"]; hz=trace["hz"]
    assert rows[0][1]<=start<end<=rows[-1][0] and len({r[2] for r in rows})==1
    groups=Counter();proc=0;max_gap=0;gaps=0
    for a,b in zip(rows,rows[1:]):
        lo,hi=(a[0]+a[1])/2,(b[0]+b[1])/2
        assert hi>lo
        overlap=min(end,hi)-max(start,lo)
        if overlap<=0: continue
        gaps+=1;frac=overlap/(hi-lo);max_gap=max(max_gap,(hi-lo)/1e6)
        proc+=frac*(b[3]-a[3])*1000/hz
        before={(t[0],t[1]):t[4] for t in a[4]}
        for tid,birth,name,ticks,runtime in b[4]:
            old=before.get((tid,birth),0)
            assert runtime>=old
            groups[name]+=frac*(runtime-old)/1e6
    assert gaps and len(groups)>0 and sum(groups.values())>0
    org=w["end"]["totalCpuMilliseconds"]-w["start"]["totalCpuMilliseconds"]
    result[v["run"],v["cohort"]]={"run":v["run"],"arm":v["cohort"],"observerCpuMs":org,
        "sampledProcessCpuMs":proc,"sampledThreadCpuMs":dict(groups),"maxSamplingGapMs":max_gap,
        "observerLessSummedThreadsMs":org-sum(groups.values())}
assert len(result)==36
pairs={}
for a,b in (("fixed","legacy"),("fixed","candidate"),("legacy","candidate")):
    xy=[(result[i,a],result[i,b]) for i in range(1,13)]
    ds=[y["observerCpuMs"]-x["observerCpuMs"] for x,y in xy]
    names=set().union(*(r["sampledThreadCpuMs"] for pair in xy for r in pair))
    rec={}
    for name in sorted(names):
        ts=[y["sampledThreadCpuMs"].get(name,0)-x["sampledThreadCpuMs"].get(name,0) for x,y in xy]
        rec[name]={"meanDifferenceMs":statistics.mean(ts),"medianAbsoluteDifferenceMs":statistics.median(map(abs,ts)),
            "correlationWithProcessDifference":statistics.correlation(ts,ds) if len(set(ts))>1 and len(set(ds))>1 else None}
    pairs[a+"->"+b]=rec
(root/(case+"-thread-cpu.json")).write_text(json.dumps({"scope":"Separate trace. Scheduler CPU is interpolated over boundary samples. Departed threads and interpolation error are retained as a residual against the unchanged process CPU counter.",
    "windows":list(result.values()),"pairedThreadDifferences":pairs},indent=2)+"\n")
print("Thread CPU coverage",len(result),"complete windows. Largest observer/process ms difference",
      round(max(abs(v["observerCpuMs"]-v["sampledProcessCpuMs"]) for v in result.values()),2))
