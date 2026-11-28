"""Sample kernel CPU accounting for an owned Gateway in a separate diagnostic job."""
from pathlib import Path
import gzip
import json
import os
import sys
import time

pid = int(sys.argv[1])
stem = Path(sys.argv[2])
proc = Path("/proc") / str(pid)

def stat(path):
    value = path.read_text()
    right = value.rindex(")")
    fields = value[right+2:].split()
    return value[value.index("(")+1:right], int(fields[19]), int(fields[11])+int(fields[12])

def sample():
    before = time.monotonic_ns()
    _, identity, ticks = stat(proc/"stat")
    threads = []
    for task in (proc/"task").iterdir():
        try:
            name, start, used = stat(task/"stat")
            runtime = int((task/"schedstat").read_text().split()[0])
        except (FileNotFoundError, ProcessLookupError):
            continue
        threads.append((int(task.name),start,name,used,runtime))
    return (before,time.monotonic_ns(),identity,ticks,threads)

rows = [sample()]
Path(str(stem)+".ready").touch()
deadline = time.monotonic()+240
stop = Path(str(stem)+".stop")
while not stop.exists():
    if time.monotonic() > deadline:
        raise RuntimeError("Diagnostic stop marker timed out")
    time.sleep(.05)
    rows.append(sample())
rows.append(sample())
assert len({r[2] for r in rows})==1 and all(r[4] for r in rows)
with gzip.open(str(stem)+".json.gz","wt",compresslevel=1) as f:
    json.dump({"pid":pid,"hz":os.sysconf("SC_CLK_TCK"),"columns":["beginNs","endNs","processStartTicks","processCpuTicks","threads"],
               "threadColumns":["tid","startTicks","comm","cpuTicks","schedulerRuntimeNs"],"rows":rows},f,separators=(",",":"))
