import json
from pathlib import Path
import sys

root = Path(sys.argv[1])
read = lambda p: json.loads((root / p).read_bytes())
placement = read("configuration.json")["cpuPlacement"]
gateway, fixture, client = (set(placement[k].split(",")) for k in ("gateway", "fixture", "client"))
assert len(gateway) == 2 and len(fixture) == len(client) == 1
assert not (gateway & fixture or gateway & client or fixture & client)
assert fixture | client == set(placement["originalFixture"].split(","))
containers = read("pressure-container-placement.json")
assert len(containers) == 2 and all(r["effective"] == r["configured"] == placement["fixture"] for r in containers)
manifest = read("measure/manifest.json")
assert len(manifest) == 288
for row in manifest:
    assert row["requests"] == 1 and row["warmups"] == 0
    prefix = row["providerInstanceId"]
    masks = read("measure/" + prefix + "-cpu-affinity.json")
    assert masks["gateway"] == placement["gateway"] and masks["provider"] == placement["fixture"]
    assert (root / "measure" / (row["caseId"] + "-client-cpus.txt")).read_text().strip() == placement["client"]
print("Verified Gateway, provider, PostgreSQL, Redis and the measured client for all 288 original streams.", placement)
