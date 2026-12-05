import unittest
from decimal import Decimal
from itertools import permutations

from qualification import EvidenceError
from stream_control import CPU, FIXED, allocation_delta, check_order, cpu_checks, verify_copies


def binding(name):
    return dict(id=name, sourceSha=FIXED, sourceSdk="10.0.404", archiveSha256="archive",
                files=[dict(path=f"{name}-{path}", sha256="same", bytes=12)
                       for path in ("gateway/ConduitLLM.Gateway.dll", "migrator/tool.dll")])


def pair(left, right, ratio="1"):
    value = Decimal(ratio)
    metric = dict(pairs=6, workingThreshold=Decimal("1.05"), thresholdDirection="maximum",
                  medianPairedRatio=value, status=("within-working-threshold" if value <= Decimal("1.05")
                                                  else "outside-working-threshold"))
    return dict(baseline=left, candidate=right, pairedRuns=list(range(1, 7)), metrics={CPU: metric})


class StreamControls(unittest.TestCase):
    def test_retiring_heaps_do_not_change_independent_count(self):
        window = self.window()
        window["end"]["totalAllocatedBytes"] = 0
        self.assertEqual(allocation_delta(window, False), 1000)
        with self.assertRaises(EvidenceError):
            allocation_delta(window, True)

    @staticmethod
    def window():
        return {key: dict(isServerGc=True, totalAllocatedBytes=value,
                          profiledAllocation=dict(bytes=value, calibrationBytes=123, calibrationThreadBytes=123))
                for key, value in (("start", 1000), ("end", 2000))}

    def test_reliable_runtime_cross_check_and_calibration(self):
        window = self.window()
        probe = window["end"]["profiledAllocation"]
        probe["bytes"] += 10
        self.assertEqual(allocation_delta(window, True), 1010)
        probe["bytes"] += 1
        with self.assertRaises(EvidenceError):
            allocation_delta(window, True)
        probe["calibrationThreadBytes"] = 0
        with self.assertRaises(EvidenceError):
            allocation_delta(window, False)

    def test_identical_copy_includes_migrator(self):
        a, b = binding("fixed"), binding("copy")
        self.assertEqual(verify_copies([a, b]), 2)
        b["files"][1]["sha256"] = "changed"
        with self.assertRaises(EvidenceError):
            verify_copies([a, b])

    def test_missing_or_duplicated_files_rejected(self):
        for count in (0, 2):
            b = binding("copy")
            b["files"] *= count
            with self.assertRaises(EvidenceError):
                verify_copies([binding("fixed"), b])

    def test_all_slots_and_pair_orders_balanced(self):
        for arms in ({"fixed", "copy"}, {"fixed", "copy", "candidate"}):
            orders = list(permutations(arms)) * (3 if len(arms) == 2 else 1)
            rows = [dict(run=i, cohort=arm) for i, order in enumerate(orders, 1) for arm in order]
            check_order(rows, arms)
            rows[0]["cohort"] = rows[1]["cohort"]
            with self.assertRaises(EvidenceError):
                check_order(rows, arms)

    def test_reverse_failure_is_visible(self):
        ratios = cpu_checks([pair("fixed", "copy", ".92"), pair("copy", "fixed", "1.09")], False)
        self.assertGreater(ratios["fixed/copy"], Decimal("1.05"))

    def test_candidate_requires_both_references_and_both_control_directions(self):
        rows = [pair("fixed", "copy"), pair("copy", "fixed"),
                pair("fixed", "candidate", "1.05"), pair("copy", "candidate", "1.06")]
        self.assertEqual(len(cpu_checks(rows, True)), 4)
        for i in range(4):
            with self.assertRaises(EvidenceError):
                cpu_checks(rows[:i] + rows[i+1:], True)

    def test_looser_limit_or_missing_repetition_rejected(self):
        for change in ({"workingThreshold": Decimal("1.06")}, {"pairs": 5}):
            rows = [pair("fixed", "copy"), pair("copy", "fixed")]
            rows[0]["metrics"][CPU].update(change)
            with self.assertRaises(EvidenceError):
                cpu_checks(rows, False)
