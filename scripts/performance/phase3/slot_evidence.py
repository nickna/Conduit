"""Check endpoint captures against the registered observer, container and SMT placement."""
import json
from pathlib import Path


def delta_tasks(start, end, expected, cpus):
    continuous = {tid for tid in start.keys() & end.keys() if start[tid]["start"] == end[tid]["start"]}
    out = {"continuous": len(continuous), "new": len(end) - len(continuous), "gone": len(start) - len(continuous)}
    for collection in (start, end):
        for row in collection.values():
            assert cpus(row["mask"]) <= expected and cpus(row["mask"])
    for key in ("user","system","voluntary","involuntary"):
        values = [end[t][key] - start[t][key] for t in continuous]
        assert all(v >= 0 for v in values)
        out[key] = sum(values)
    observed = [t for t in continuous if start[t]["sched"] is not None and end[t]["sched"] is not None]
    out["schedObserved"] = len(observed)
    for i, key in enumerate(("runNs","waitNs","slices")):
        values = [end[t]["sched"][i] - start[t]["sched"][i] for t in observed]
        # Kernel may restart per-task schedstat when runtime stats are enabled/disabled.
        out[key] = sum(values) if all(v >= 0 for v in values) else None
    return out


def validate(t, manifest, stem, gateway, fixture, containers, cpus):
    a,b = [t[k]["slot"] for k in ("start","end")]
    hz = t["frequency"]
    assert a["boot"] == b["boot"] and a["frequency"] == b["frequency"] == hz
    assert a["version"] == b["version"] == 1
    ends = [json.loads(Path(str(stem)+"-server-"+side+".json").read_bytes())["snapshot"] for side in ("begin","end")]
    for row in ends:
        assert row["processId"] == manifest["gatewayProcessId"] and row["stopwatchFrequency"] == hz
    assert a["before"] <= a["end"] < ends[0]["stopwatchTimestamp"] < ends[1]["captureCompletedTimestamp"] < b["before"] <= b["end"]
    for side in ("before","after"):
        assert Path(str(stem)+"-"+side+".prometheus").stat().st_size > 0
    result = {"boot":a["boot"],"begin":a["before"],"end":b["end"], "cpuTimeUnit":"USER_HZ ticks", "probeMs":[1000*(v["end"]-v["before"])/hz for v in (a,b)],
              "global":{}, "perCpu":{}, "roles":{}}
    for key in ("intr","softirq","ctxt","processes"):
        value = b["global"][key] - a["global"][key]
        assert value >= 0
        result["global"][key] = value
    for c in sorted(gateway | fixture):
        key = str(c)
        value = [y-x for x,y in zip(a["cpu"][key],b["cpu"][key])]
        assert len(value)==8 and all(v>=0 for v in value[:4]+value[5:])
        result["perCpu"][key] = dict(zip(("user","nice","system","idle","iowait","irq","softirq","steal"),value))
    for key in ("irqs","soft"):
        start,end = a[key],b[key]
        if not start or not end or start["names"] != end["names"] or start["vectorRows"] != end["vectorRows"]:
            result[key] = None
            continue
        result[key] = {name:(y-x if y>=x else None) for name,x,y in zip(start["names"],start["totals"],end["totals"])}
    assert set(a["roles"]) == set(b["roles"]) == {"gateway","provider","driver","postgres","redis"}
    infrastructure = {c["role"]:c for c in containers}
    for role in a["roles"]:
        x,y = a["roles"][role],b["roles"][role]
        mask = gateway if role == "gateway" else fixture
        assert x["pid"] == y["pid"] and x["main"]["start"] == y["main"]["start"]
        assert x["comm"] == y["comm"] and cpus(x["main"]["mask"]) == cpus(y["main"]["mask"]) == mask
        if role in ("gateway","provider"):
            assert x["pid"] == manifest[role+"ProcessId"]
        elif role in infrastructure:
            record = infrastructure[role]
            assert x["pid"] == record["hostPid"] and x["group"]["container"] == y["group"]["container"] == record["containerId"]
            assert record["containerId"] in x["group"]["path"] and x["group"]["leaders"] and y["group"]["leaders"]
        elif role=="driver":
            assert x["pid"]==manifest["slotDriverProcessId"]
        gx,gy = x["group"],y["group"]
        assert gx["path"]==gy["path"] and mask<=cpus(gx["effective"]) and mask<=cpus(gy["effective"])
        assert gx["max"]==gy["max"] and "usage_usec" in gx["stat"]
        ds = {k:gy["stat"][k]-v for k,v in gx["stat"].items() if k in gy["stat"]}
        assert ds["usage_usec"]>=0
        # Driver/Gateway/provider share the runner's host cgroup; its totals must not be counted per role.
        scope = "container-process-leaders" if role in infrastructure else "process-threads" if role in ("gateway","provider") else "driver-main-thread"
        xs,ys = ((gx["leaders"],gy["leaders"]) if role in infrastructure else (x["threads"],y["threads"]) if role in ("gateway","provider") else ({"main":x["main"]},{"main":y["main"]}))
        assert xs and ys
        result["roles"][role] = {"scope":scope, "pid":x["pid"],"start":x["main"]["start"],"cgroup":gx["path"],
            "cgroupDelta":ds,"taskTotals":delta_tasks(xs,ys,mask,cpus),"omittedStart":x["lost"]+gx["unavailable"],"omittedEnd":y["lost"]+gy["unavailable"]}
    return result
