"""Check the prespecified crossover and the all-arm range contrast using a constructed causal effect."""
from collections import Counter
from itertools import permutations
import json
from math import isclose, log
from pathlib import Path
import runpy

HERE=Path(__file__).resolve().parent
s=runpy.run_path(str(HERE/"score.py"))
plan=json.loads((HERE/"schedule.json").read_bytes())
assert len(plan)==48 and [r["run"] for r in plan]==list(range(1,49))
for h in range(1,13):
    group=[r for r in plan if r["history"]==h]
    assert len(group)==4 and group[0]["mode"]==group[3]["mode"]!=group[1]["mode"]==group[2]["mode"]
    assert group[0]["arms"]==group[1]["arms"]==group[2]["arms"][::-1]==group[3]["arms"][::-1]
    assert len({str(r["cases"]) for r in group})==1
for mode in s["MODES"]:
    group=[r for r in plan if r["mode"]==mode]
    assert Counter(tuple(v["arms"]) for v in group)==Counter({p:4 for p in permutations(s["ARMS"])})
    assert {r["nativeRun"] for r in group}>={7,14,40,53}
    assert len({r["nativeRun"] for r in group})==24
for mode in s["MODES"]:
    first={v["history"] for v in plan[::4] if v["mode"]==mode}
    assert len(first)==6 and len(first & set(range(1,7)))==3
    assert Counter(tuple(v["arms"]) for v in plan if v["history"] in first and v["mode"]==mode)==Counter({p:2 for p in permutations(s["ARMS"])})
fake={}
for r in plan:
    for arm, value in zip(r["arms"], (10, 11, 12) if r["mode"]=="default" else (10,10,10)):
        cost={"processMs":value, "threadMs":{"tieredJit":0,"worker":value},"threadResidualMs":0,"sampledCategoryMs":{}}
        fake[r["mode"],r["history"],r["direction"],"case",arm]={s["CPU"]:cost}
result=s["primary"](fake,"case",s["CPU"])
assert result["all"]["lowerWithSingleTier"]==12 and result["heldOut"]["lowerWithSingleTier"]==8
assert isclose(result["all"]["medianReductionLogRange"],log(1.2))
named=json.loads((HERE/"named-schedule.json").read_bytes())
assert [r["nativeRun"] for r in named]==[7,14,40,53] and all(r["mode"]=="named" for r in named)
for r in named:
    original=next(v for v in plan if v["nativeRun"]==r["nativeRun"] and v["mode"]=="default")
    assert all(original[k]==r[k] for k in ("history","rotation","direction","arms","cases"))
span=runpy.run_path(str(HERE/"named.py"))["ThreadIntervals"]
outer={"begin":10,"end":40};inner={"begin":20,"end":30}
found=span([inner,outer])
assert found.current(9) is None and found.current(10)==outer and found.current(20)==inner and found.current(30)==outer and found.current(40) is None
assert span([outer,{"begin":35,"end":60}]).current(36) is None
print("Verified balanced policy crossover, all four original central native visits, held-out histories and signed dispersion.")
