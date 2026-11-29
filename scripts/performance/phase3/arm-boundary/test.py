"""Exercise the signed CPU and client/provider markers on all selected native observations."""
from pathlib import Path
import json
from hashlib import sha256
import runpy
import sys
from zipfile import ZipFile
from statistics import median
H=Path(__file__).resolve().parent
S=runpy.run_path(str(H/"score.py"));B=S["B"]
archive=Path(sys.argv[1]); schedule=B["plan"](archive)
assert schedule==B["read"](H/"schedule.json")
with ZipFile(archive) as z:
    read=lambda name:json.loads(z.read("phase3-gateway/"+name))
    m=read("measure/manifest.json");rows={v["caseId"]:v for v in read("summary.json")["runs"]}
    centers={};checked=0;all_rows={}
    for v in m:
        if v["case"]!=S["FOCUS"]:continue
        w=read("measure/"+v["caseId"]+"-server-end.json")["window"]
        obs=w["end"]["totalCpuMilliseconds"]-w["start"]["totalCpuMilliseconds"]
        assert abs(obs-rows[v["caseId"]]["metrics"][S["CPU"]])<1e-5
        all_rows[v["run"],v["cohort"]]=obs
        if v["run"] not in B["HIST"]:continue
        report=read("measure/"+v["result"]);ticks,extra=S["markers"](report,w)
        assert len(ticks)==7 and len(extra)==9
        checked+=1
        if v["run"] in (38,66): centers[v["run"],v["cohort"]]=obs
    assert checked==36
    for i,value in ((38,451.115),(66,359.822)):
        assert abs(centers[i,"candidate"]-centers[i,"fixed"]-value)<.01
    assert abs(100*(median(all_rows[i,"candidate"]/all_rows[i,"fixed"] for i in range(2,73,2))-1)-5.23998)<.0001
    report["measured"]["requests"][0]["provider"]["lastFlushEndTicks"]=ticks["observerEnd"]+1
    try:S["markers"](report,w)
    except AssertionError:pass
    else:raise AssertionError("Accepted a cross-window provider clock")
    if len(sys.argv)==3:
        pins=runpy.run_path(str(H.parent/"settle-inputs.py"))["fingerprints"](read("source-bindings.json"))
        encoded=json.dumps(pins,sort_keys=True,separators=(",",":")).encode()
        Path(sys.argv[2]).write_text(json.dumps({"priorSha256":B["LAST"],"publicationDigest":sha256(encoded).hexdigest()})+"\n")
print("Verified 36 native paced request timelines, both signed median observations, full reversed group CPU and rejected a clock mismatch.")
