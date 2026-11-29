from collections import Counter
from datetime import datetime,timezone
from hashlib import sha256
import re

def us(stamp):
    d=datetime.fromisoformat(stamp)-datetime(1970,1,1,tzinfo=timezone.utc)
    return (d.days*86400+d.seconds)*1_000_000+d.microseconds

def decode_audits(stream, financial, keys, expected_path=b"/v1/chat/completions"):
    """Verify the ordinary per-arm full dump's financial counts; retain only selected successful request IDs."""
    vks={r["id"] for r in financial["keys"]}
    counts=Counter()
    expected={(r["eventType"],r["status"]):r["count"] for r in financial["billingAuditEventCounts"]}
    result={}
    for line in stream:
        if not line.startswith(b'COPY public."BillingAuditEvents" ('):continue
        fields=re.findall(rb'"([^"]+)"',line)[1:]
        pos=[fields.index(x) for x in (b"RequestId",b"Timestamp",b"VirtualKeyId",b"EventType",b"HttpStatusCode",b"RequestPath",b"CalculatedCost")]
        for line in stream:
            row=line.rstrip(b"\r\n")
            if row==b"\\.":break
            parts=row.split(b"\t")
            ident,stamp,vk,kind,status,path,cost=(parts[i] for i in pos)
            if vk==b"\\N" or int(vk) not in vks:continue
            counts[int(kind),int(status)]+=1
            if kind!=b'1' or status!=b'200':continue
            key=sha256(ident).hexdigest().upper()
            if key in keys:
                assert key not in result and float(cost)>0 and path==expected_path
                result[key]=stamp.decode()
        else:raise ValueError("unclosed audit COPY")
        break
    assert counts==expected and len(vks)==1 and keys==set(result)
    return result
