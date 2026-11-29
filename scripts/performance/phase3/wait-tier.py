"""Observe the owned Gateway's Linux tiered compilation threads between measured requests."""
import json
import sys
import time
from pathlib import Path

def task_stat(proc):
    raw=(proc/"stat").read_text()
    fields=raw[raw.rindex(")")+2:].split()
    return int(fields[19]),fields[0]

def sample(proc):
    threads={}
    for task in (proc/"task").iterdir():
        try:
            if (task/"comm").read_text().rstrip()!=".NET Tiered JIT":
                continue
            start,state=task_stat(task)
            runtime=int((task/"schedstat").read_text().split()[0])
            threads[f"{task.name}/{start}"]=(runtime,state)
        except (FileNotFoundError,ProcessLookupError):
            continue
    return threads

def observe(pid,dest,quiet=1.0,timeout=120.0):
    proc=Path("/proc")/str(pid)
    birth,_=task_stat(proc)
    start=time.monotonic()
    unchanged_since=None
    last=None
    samples=[]
    settled=False
    while True:
        assert task_stat(proc)[0]==birth
        threads=sample(proc)
        now=time.monotonic()
        activity={tid:v[0] for tid,v in threads.items()}
        if any(state not in ("S","I") for cpu,state in threads.values()):
            unchanged_since=None
        elif activity!=last or unchanged_since is None:
            unchanged_since=now
        samples.append({"seconds":now-start,"threads":threads})
        quiet_for=0.0 if unchanged_since is None else now-unchanged_since
        if quiet_for>=quiet:
            settled=True
            break
        if now-start>=timeout:break
        last=activity
        time.sleep(.05)
    dest.write_text(json.dumps({"pid":pid,"processStartTicks":birth,"settled":settled,"quietRequiredSeconds":quiet,
        "timeoutSeconds":timeout,"seconds":now-start,"quietSeconds":quiet_for,"samples":samples},separators=(",",":"))+"\n")
    if not settled:raise RuntimeError(f"Tiered JIT was still active after {timeout} seconds on PID {pid}")

if __name__=="__main__":
    observe(int(sys.argv[1]),Path(sys.argv[2]))
