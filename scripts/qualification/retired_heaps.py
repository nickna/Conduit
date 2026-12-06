"""Separate replay of pinned .NET 10 Server GC evidence. Never qualify historical raw counters."""
import sys
from qualification import integer, read, require

HASHES = {
    "X64": "c2a641051bb6c968fa7beacaa396c6f3ff8c0e578f6bc375678464f060c8d9cc",
    "Arm64": "4e15e86e5478de62779a7ccd9546665230aaa1d41ce91cfcbd4ab026df1fa754",
}


def retired_bytes(evidence, architecture, raw):
    require(evidence["runtimeSha256"] == HASHES[architecture], "Unreviewed runtime layout")
    before, after = evidence["before"], evidence["after"]
    for key in ("active", "maximum", "changes", "retiredBytes"):
        require(integer(before[key]) == integer(after[key]), "Heap transition during precise sample")
    require(1 <= before["active"] <= before["maximum"] <= 1024 and before["changes"] >= 0 and
            0 <= integer(before["activeBytes"]) <= integer(after["activeBytes"]) and
            0 <= raw <= after["activeBytes"] and before["retiredBytes"] >= 0 and
            (before["active"] < before["maximum"] or before["retiredBytes"] == 0),
            "Inconsistent heap inventory or allocation total")
    return integer(before["retiredBytes"])


def check_history(start, end):
    require(start["maximum"] == end["maximum"] and start["changes"] <= end["changes"] and
            (start["changes"] != end["changes"] or
             (start["active"], start["retiredBytes"]) == (end["active"], end["retiredBytes"])),
            "Inconsistent heap transition history")


def validate_calibration(path, architecture):
    report = read(path)
    require(report["runtime"] == "10.0.15" and report["architecture"] == architecture and
            report["passed"] is True and 1 <= len(report["attempts"]) <= 12, "Missing native calibration")
    for index, row in enumerate(report["attempts"]):
        require(row["round"] == index, "Missing or reordered calibration attempt")
        start, end = integer(row["startRaw"]), integer(row["endRaw"])
        delta = retired_bytes(row["end"], architecture, end) - retired_bytes(row["start"], architecture, start)
        raw = end - start
        expected = integer(row["threadTotal"])
        check_history(row["start"]["after"], row["end"]["after"])
        require(expected > 0 and row["agrees"] is True and raw == row["raw"] and delta == row["restored"] and
                raw + delta == row["corrected"] and abs(raw + delta - expected) * 100 <= expected,
                "Restored bytes disagree with independent thread totals")
        exercised = abs(raw - expected) * 100 > expected and delta != 0
        require(row["exercised"] is exercised and exercised == (index == len(report["attempts"]) - 1),
                "Calibration must stop at the first demonstrated raw omission")
    return report


def precise_delta(window, architecture, candidate):
    snapshots = (window["start"], window["end"])
    totals = []
    for snapshot in snapshots:
        require(snapshot["isServerGc"] is True and snapshot["architecture"] == architecture and
                snapshot["runtimeVersion"] == ("11.0.0" if candidate else "10.0.15"),
                "Unexpected GC mode, architecture or runtime")
        raw = integer(snapshot["totalAllocatedBytes"])
        require(raw >= 0, "Negative lifetime allocation total")
        if candidate:
            require("retiredHeapEvidence" not in snapshot, "Never add retired bytes on the fixed runtime")
            totals.append(raw)
        else:
            totals.append(raw + retired_bytes(snapshot["retiredHeapEvidence"], architecture, raw))
    if not candidate:
        start, end = (s["retiredHeapEvidence"]["after"] for s in snapshots)
        check_history(start, end)
    require(totals[1] > totals[0], "Nonpositive allocation window")
    return totals[1] - totals[0]


if __name__ == "__main__":
    validate_calibration(sys.argv[1], sys.argv[2])
