"""Interpolate actual kernel scheduler nanoseconds at signed monotonic observation boundaries."""
from collections import Counter
from bisect import bisect_left
GROUPS=("tieredJit","gc","worker","other")
def family(name):
    if name==".NET Tiered JIT":return "tieredJit"
    if name.startswith((".NET Server GC",".NET BGC")):return "gc"
    if name==".NET TP Worker":return "worker"
    return "other"

def timelines(trace):
    cpu=Counter();seen={};last_names={};timestamps=[];values=[];proc=[];names=Counter();renames=0
    hz=trace["hz"]
    for i,(lo,hi,birth,ticks,threads) in enumerate(trace["rows"]):
        assert birth==trace["birth"] and hi>=lo and threads
        stamp=(lo+hi)//2
        assert not timestamps or stamp>timestamps[-1]
        assert len({(t[0],t[1]) for t in threads})==len(threads)
        for tid,start,name,_,runtime in threads:
            key=(tid,start)
            last=seen.get(key,0)
            if i:
                assert runtime>=last
                diff=(runtime-last)/1e6
                cpu[family(name)]+=diff
                names[name]+=diff
                renames+=int(key in last_names and last_names[key]!=name)
            seen[key]=runtime;last_names[key]=name
        timestamps.append(stamp);values.append(dict(cpu));proc.append(ticks*1000/hz)
    def boundary(stamp):
        j=bisect_left(timestamps,stamp)
        assert 0<j<len(timestamps)
        a,b=timestamps[j-1:j+1]
        frac=(stamp-a)/(b-a)
        def lerp(x,y):return x+(y-x)*frac
        return {**{g:lerp(values[j-1].get(g,0),values[j].get(g,0)) for g in GROUPS},
                "kernelProcessMs":lerp(proc[j-1],proc[j]),"bracketMs":(b-a)/1e6}
    return boundary,{"samples":len(timestamps),"samplerCpuSeconds":trace["samplerCpuSeconds"],"uniqueThreads":len(seen),
                    "renamedSamples":renames,"maxReadSpanMs":max((v[1]-v[0])/1e6 for v in trace["rows"]),
                    "maxGapMs":max((b-a)/1e6 for a,b in zip(timestamps,timestamps[1:])),"wholeLifetimeThreadNamesMs":dict(names)}

def deltas(before,after):
    return {k:after[k]-before[k] for k in before if k!="bracketMs"}
