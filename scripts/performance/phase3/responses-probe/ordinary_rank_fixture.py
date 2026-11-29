"""Package only the ordinary files consumed by the shared scored-request crosswalk."""
from pathlib import Path
from zipfile import ZipFile,ZIP_DEFLATED
import json,sys
root,dest=map(Path,sys.argv[1:])
s=json.loads((root/"core-summary.json").read_bytes())
cases=[r for r in s["runs"] if r["case"]=="responses-json"];assert len(cases)==18
files=["qualification-state.json","core-summary.json","published-input-integrity.json",*["core-measure/"+r["caseId"]+".stdout.log" for r in cases]]
with ZipFile(dest,"x",compression=ZIP_DEFLATED,compresslevel=1) as out:
    for p in files:out.write(root/p,"phase3-gateway/"+p)
