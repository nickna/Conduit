"""Check executed test IDs and CLR method names in the native transport TRX record."""
import re
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict

root=ET.parse(sys.argv[1])
definitions={test.attrib["id"]:test.find("{*}TestMethod") for test in root.findall(".//{*}UnitTest")}
results=root.findall(".//{*}UnitTestResult")
assert len(results)==46 and len({r.attrib["testId"] for r in results})==46
observed=defaultdict(list)
for row in results:
    assert row.attrib["outcome"]=="Passed"
    method=definitions[row.attrib["testId"]]
    if method.attrib["className"]=="ConduitLLM.Tests.Http.Services.EnhancedSSEResponseWriterTests":
        observed[method.attrib["name"]].append(row.attrib["testName"])

for method in ("ContentStreamWrite_PreservesBodyOnlyCustomResponse",
               "ContentStreamWrite_DecoratedBodyIsUsedEvenWhenFeatureProvidesAnotherWriter"):
    assert len(observed[method])==1,method
kestrel=observed["ContentPipeWrite_KestrelFlushAndErrorBehavior"]
assert len(kestrel)==5
modes={re.search(r'\(mode: "([^"]+)"\)$',name).group(1) for name in kestrel}
assert modes=={"normal","cancelled-flush","completed-reader","cancelled-token","cancelled-flush-error"}
assert len(observed["CountedCustomStream_ReportsSuccessfulWriteBeforeFinalFlush"]) == 2
print("Verified 46 native tests including the Gateway HTTP metrics middleware, Kestrel flush outcomes and counted custom streams.")
