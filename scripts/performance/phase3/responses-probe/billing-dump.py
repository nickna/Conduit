"""Read only the request timer columns from the qualification fixture's existing pg_dump text."""
from datetime import datetime, timezone
import math
import re

EPOCH = datetime(1970, 1, 1, tzinfo=timezone.utc)
COPY = b'COPY public."RequestLogs" ('


def micros(value):
    dt = datetime.fromisoformat(value) - EPOCH
    return (dt.days * 86400 + dt.seconds) * 1_000_000 + dt.microseconds


def read_timers(stream, financial):
    keys = {v["id"] for v in financial["keys"]}
    expected = {r["id"]: r for r in financial["requests"]}
    assert len(keys) == 1 and len(expected) == len(financial["requests"]) == financial["requestTotals"]["count"]
    result = {}
    blocks = 0
    for line in stream:
        if not line.startswith(COPY):
            continue
        blocks += 1
        assert blocks == 1 and line.rstrip().endswith(b") FROM stdin;")
        columns = re.findall(rb'"([^"]+)"', line[len(COPY):])
        assert len(columns) == len(set(columns))
        ident, vk, timestamp, billed, duration = (columns.index(field) for field in
                    (b"Id", b"VirtualKeyId", b"Timestamp", b"BilledAtUtc", b"ResponseTimeMs"))
        for line in stream:
            row = line.rstrip(b"\r\n")
            if row == b"\\.":
                break
            fields = row.split(b"\t")
            assert len(fields) == len(columns)
            if int(fields[vk]) not in keys:
                continue
            oid = int(fields[ident])
            frozen = expected[oid]
            assert int(fields[vk]) == frozen["virtualKeyId"] and oid not in result
            t = micros(fields[timestamp].decode("ascii"))
            b = micros(fields[billed].decode("ascii"))
            assert t == micros(frozen["timestamp"]) and b == micros(frozen["billedAtUtc"])
            ms = float(fields[duration])
            assert math.isfinite(ms) and ms >= 0
            result[oid] = (t, b, ms)
        else:
            raise ValueError("Truncated request-log COPY block")
    assert blocks == 1 and result.keys() == expected.keys()
    return result
