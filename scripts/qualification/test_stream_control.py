import unittest
from decimal import Decimal
from itertools import permutations
from pathlib import Path
from unittest.mock import patch

from qualification import EvidenceError, read
from replay_stream import stream_review
from retired_heaps import HASHES, precise_delta, validate_calibration
from stream_control import (CPU, FIXED, LATENCY, PEAK, PEAK_LIMIT, RATE, READY, allocation_delta, check_order,
                            case_metrics, checked_case, checked_debit, core_checks, cpu_checks, decision, mixed_cases,
                            resource_checks, verify_copies)
from summarize import pressure_contrasts
from thread_cpu import delta, stat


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
    def test_mixed_preserves_history_within_each_process(self):
        source = read(Path(__file__).with_name("phase0-catalog.json"))
        cases = [dict(c, requests=1000, warmupRequests=100) for c in source["cases"][:7]]
        catalog = dict(schemaVersion=1, profile="mixed", cases=cases)
        rows = [dict(cohort=arm, run=i+1, case=case["id"], gatewayProcessId=i,
                     providerInstanceId=arm+str(i), providerProcessId=i)
                for i in range(6) for arm in (("fixed", "copy") if i%2 == 0 else ("copy", "fixed"))
                for case in cases[i:] + cases[:i]]
        arms = {"fixed", "copy"}
        self.assertEqual(mixed_cases(catalog, rows, arms), cases)
        for change in (dict(case="responses-json"), dict(gatewayProcessId=77), dict(cohort="copy")):
            with self.assertRaises(EvidenceError):
                mixed_cases(catalog, [rows[0], dict(rows[1], **change), *rows[2:]], arms)
        with self.assertRaises(EvidenceError):
            mixed_cases(catalog, rows[:-1], arms)
        extended = [dict(row, run=row["run"] + 6 * cycle,
                         cohort=({"fixed": "copy", "copy": "fixed"}[row["cohort"]]
                                 if cycle == 1 else row["cohort"]))
                    for cycle in range(2) for row in rows]
        self.assertEqual(mixed_cases(catalog, extended, arms, 12), cases)
        with self.assertRaises(EvidenceError):
            mixed_cases(catalog, rows + [dict(row, run=row["run"]+6) for row in rows], arms, 12)
        # A continuous seven-case rotation would change prior traffic in run seven.
        start = len(rows)
        extended[start:start+7] = extended[start+6:start+7] + extended[start:start+6]
        with self.assertRaises(EvidenceError):
            mixed_cases(catalog, extended, arms, 12)

    def test_review_keeps_control_failures_separate_and_decides_before_rounding(self):
        block = dict(metric=CPU, medianPairedRatios=dict.fromkeys(
            ("fixed/copy", "copy/fixed", "candidate/fixed", "candidate/copy")))
        rows = []
        for arm, cpu, rate, ready, latency in (
                ("fixed", 100, 100, 100, 10), ("copy", 110, 100, 100, 10),
                ("candidate", 105, 94.99999999, 150, 12)):
            rows.append(dict(cohort=arm, run=1, readyMilliseconds=ready, metrics={
                CPU: cpu, RATE: rate, PEAK: 100, "p50Milliseconds": latency}))
        review = stream_review(dict(runs=rows, lifecycle=list(reversed(rows))), block)
        self.assertFalse(review["cpu"]["controlsPassed"])
        self.assertTrue(review["cpu"]["passed"]["candidate/fixed"])
        self.assertEqual(review["rate"]["ratios"]["candidate/copy"], 0.95)
        self.assertFalse(review["rate"]["passed"]["candidate/copy"])
        for key in ("p50", "ready"):
            self.assertTrue(review[key]["passed"]["candidate/fixed"])
            self.assertEqual(review[key]["medianPairedBudgetRatio"]["candidate/fixed"], 1)

    def test_review_uses_only_calibrated_bytes_in_instrumented_blocks(self):
        block = dict(metric="preciseManagedBytesPerValidated",
                     medianPairedRatios={"fixed/copy": "1.05", "copy/fixed": "0.96"})
        review = stream_review({}, block)
        self.assertEqual(set(review), {"allocation"})
        self.assertTrue(review["allocation"]["controlsPassed"])

    def test_isolated_pair_keeps_original_slow_reader_inputs(self):
        original = read(Path(__file__).with_name("phase0-catalog.json"))
        slow = next(case for case in original["cases"] if case["id"] == "standard-slow")
        self.assertEqual(read(Path(__file__).with_name("slowPair.json")),
                         dict(schemaVersion=1, profile="slowPair", cases=[slow]))

    def test_core_profiles_keep_expanded_counts_and_original_inputs(self):
        catalog = read(Path(__file__).with_name("phase0-catalog.json"))
        for profile, name in (("resp", "responses-json"), ("tool", "standard-tools")):
            original = next(c for c in catalog["cases"] if c["id"] == name)
            case = dict(original, requests=1000, warmupRequests=100)
            focused = dict(schemaVersion=1, profile=profile, cases=[case])
            self.assertEqual(checked_case(focused, None, profile, "rate"), case)
            with self.assertRaises(EvidenceError):
                checked_case(focused, None, profile, "cpu")
            focused["cases"] = [original]
            with self.assertRaises(EvidenceError):
                checked_case(focused, None, profile, "rate")

    def test_core_secondary_control_failure_does_not_mask_a_rate_miss(self):
        arms = {"fixed", "copy", "candidate"}
        rows = []
        for arm in arms:
            for run in range(6, 0, -1):
                values = {key: 100 for key in (RATE, CPU, PEAK, *LATENCY)}
                values[RATE] = 94 if arm == "candidate" else 100
                rows.append(dict(cohort=arm, run=run, validated=1000, externalWarmups=100,
                                 metrics=values, readyMilliseconds=120 if arm == "copy" else 100))
        summary = dict(runs=rows, lifecycle=rows)
        result = core_checks(summary, arms)
        self.assertTrue(result["controlsPassed"])
        self.assertFalse(any(result["metrics"][RATE]["candidateWithinBudgetInThisBlock"].values()))
        self.assertIsNone(result["metrics"][READY]["candidateWithinBudgetInThisBlock"])
        rows[0]["validated"] = 999
        with self.assertRaises(EvidenceError):
            core_checks(summary, arms)

    def test_pressure_profiles_keep_the_exact_case_and_metric(self):
        catalog = read(Path(__file__).with_name("pressure-native-catalog.json"))
        for profile, selected, name in (("standard64", "cpu", "pressure-standard-paced"),
                                       ("enhanced64", "peak", "pressure-enhanced-paced")):
            case = next(c for c in catalog["cases"] if c["id"] == name)
            focused = dict(schemaVersion=1, profile=profile, cases=[case])
            self.assertEqual(checked_case(focused, None, profile, selected), case)
            with self.assertRaises(EvidenceError):
                checked_case(focused, None, profile, "cpu" if selected == "peak" else "peak")
            focused["cases"] = [dict(case, receiveBufferBytes=8192)]
            with self.assertRaises(EvidenceError):
                checked_case(focused, None, profile, selected)

    def test_original_cases_keep_counts_transport_and_exact_charges_including_warmups(self):
        for profile, name, count, warm, debit in (
                ("chat100", "chat-json", 100, 20, "0.162"),
                ("audio1", "audio-1MiB-c1", 20, 2, "0.495"),
                ("audio1c4", "audio-1MiB-c4", 20, 2, "0.495"),
                ("audio8", "audio-8MiB-c4", 10, 1, "0.2475"),
                ("fast64", "pressure-standard-fast", 1, 0, "0.00135")):
            filename = "pressure-native-catalog.json" if profile == "fast64" else "phase0-catalog.json"
            case = next(c for c in read(Path(__file__).with_name(filename))["cases"] if c["id"] == name)
            catalog = dict(schemaVersion=1, profile=profile, cases=[case])
            self.assertEqual(checked_case(catalog, None, profile, "cpu"), case)
            self.assertEqual((case["requests"], case["warmupRequests"]), (count, warm))
            with self.assertRaises(EvidenceError):
                checked_case(catalog, None, profile, "rate")
            for change in (dict(requests=count+1), dict(warmupRequests=warm+1), dict(concurrency=42)):
                with self.assertRaises(EvidenceError):
                    checked_case(dict(catalog, cases=[dict(case, **change)]), None, profile, "cpu")
            receipt = dict(cohort="fixed", financialInvariantsPassed=True, fullyReconciled=True,
                           clientsIncludingWarmups=18*(count+warm), loggedCost=debit, ledgerDebit=debit)
            self.assertEqual(checked_debit(receipt, "fixed", 18, [case]), debit)
            with self.assertRaises(EvidenceError):
                checked_debit(dict(receipt, loggedCost="0", ledgerDebit="0"), "fixed", 18, [case])

    def test_audio1c4_requires_four_clients_and_the_original_one_mib_upload(self):
        cases = read(Path(__file__).with_name("phase0-catalog.json"))["cases"]
        case = next(c for c in cases if c["id"] == "audio-1MiB-c4")
        self.assertEqual((case["concurrency"], case["inputBytes"]), (4, 1048576))
        for changed in (dict(case, concurrency=1), dict(case, inputBytes=8388608)):
            catalog = dict(schemaVersion=1, profile="audio1c4", cases=[changed])
            with self.assertRaises(EvidenceError):
                checked_case(catalog, None, "audio1c4", "cpu")

    def test_short_repeated_windows_do_not_pool_tail_counts_or_require_first_content_quantiles(self):
        arms = {"fixed", "copy", "candidate"}
        for count in (1, 10, 20, 100):
            rows = [dict(cohort=arm, run=i, validated=count, externalWarmups=0, readyMilliseconds=100,
                         metrics={RATE: 94 if arm == "candidate" else 100, CPU: 100, PEAK: 100,
                                  "p50Milliseconds": 106 if arm == "copy" else 100, "p95Milliseconds": 100,
                                  "firstContentP50Milliseconds": None})
                    for arm in arms for i in range(1, 19)]
            summary = dict(runs=rows, lifecycle=rows)
            metrics = case_metrics(summary, arms, 18, count, 0)
            self.assertEqual(set(metrics), {CPU, RATE, PEAK, READY, "p50Milliseconds"} |
                             ({"p95Milliseconds"} if count == 100 else set()))
            self.assertTrue(metrics[CPU]["controlsPassed"])
            self.assertFalse(metrics["p50Milliseconds"]["controlsPassed"])
            self.assertIsNone(metrics["p50Milliseconds"]["candidateWithinBudgetInThisBlock"])
            self.assertFalse(metrics[RATE]["candidateWithinBudgetInThisBlock"]["candidate/fixed"])
            with self.assertRaises(EvidenceError):
                case_metrics(summary, arms, 18, count, 1)

    def test_only_focused_pressure_can_omit_one_reader_speed(self):
        row = dict(case="pressure-standard-paced", cohort="fixed", run=1,
                   pressureTransport=dict(actualReceiveBufferBytes=[131072]))
        self.assertEqual(pressure_contrasts([row], "standard64"), [])
        fast = dict(row, case="pressure-standard-fast")
        self.assertEqual(pressure_contrasts([fast], "fast64"), [])
        with self.assertRaises(EvidenceError):
            pressure_contrasts([row], "fast64")
        with self.assertRaises(EvidenceError):
            pressure_contrasts([fast], "pressure64")
        for profile in ("pressure64", "enhanced64"):
            with self.assertRaises(EvidenceError):
                pressure_contrasts([row], profile)
        other = dict(row, pressureTransport=dict(actualReceiveBufferBytes=[65536]))
        with self.assertRaises(EvidenceError):
            pressure_contrasts([row, other], "standard64")

    def test_peak_keeps_stricter_identical_copy_limit(self):
        rows = [pair("fixed", "copy"), pair("copy", "fixed"),
                pair("fixed", "candidate"), pair("copy", "candidate")]
        for row in rows:
            row["metrics"][PEAK] = dict(row["metrics"][CPU], workingThreshold=Decimal("1.10"))
        ratios = resource_checks(rows, True, PEAK)
        ratios["candidate/fixed"] = ratios["candidate/copy"] = Decimal("1.10")
        self.assertFalse(decision(ratios, True, PEAK_LIMIT)["candidateExceededBothInThisBlock"])
        ratios["candidate/fixed"] = ratios["candidate/copy"] = Decimal("1.11")
        self.assertTrue(decision(ratios, True, PEAK_LIMIT)["candidateExceededBothInThisBlock"])
        ratios["fixed/copy"] = Decimal("1.06")
        result = decision(ratios, True, PEAK_LIMIT)
        self.assertFalse(result["controlsPassed"])
        self.assertIsNone(result["candidateExceededBothInThisBlock"])

    def test_thread_diagnostic_requires_matching_tasks_and_outer_window(self):
        process = stat("43 (dotnet) S " + "0 " * 10 + "20 30 " + "0 " * 6 + "901")
        self.assertEqual(process, dict(id=43, name="dotnet", user=20, system=30, born=901))
        thread = dict(process, id=44, name=".NET Tiered JIT")
        before = dict(start=1, end=2, hz=100, process=process, threads=[thread])
        after = dict(start=6, end=7, hz=100, process=dict(process, user=32), threads=[dict(thread, user=25)])
        window = dict(start=dict(processId=43, stopwatchFrequency=10**9, stopwatchTimestamp=3),
                      end=dict(processId=43, stopwatchFrequency=10**9, captureCompletedTimestamp=5))
        result = delta(before, after, window)
        self.assertEqual(result["processMilliseconds"], 120)
        self.assertEqual(result["tieredThreadMilliseconds"], 50)
        mixed = dict(after, process=dict(after["process"], system=36), threads=[dict(thread, user=25, system=32)])
        self.assertEqual(delta(before, mixed, window, components=True),
                         dict(hz=100, processUser=120, processSystem=60, tieredUser=50, tieredSystem=20,
                              otherUser=70, otherSystem=40))
        for invalid in (dict(start=4), dict(hz=50), dict(threads=[]), dict(threads=[thread, thread]),
                        dict(threads=[dict(thread, born=902)]), dict(threads=[dict(thread, system=29)])):
            with self.assertRaises(EvidenceError):
                delta(before, dict(after, **invalid), window)

    @staticmethod
    def precise_snapshot(raw, active, changes, retired):
        bracket = dict(active=active, maximum=2, changes=changes, activeBytes=raw+100, retiredBytes=retired)
        return dict(isServerGc=True, architecture="X64", runtimeVersion="10.0.15", totalAllocatedBytes=raw,
                    retiredHeapEvidence=dict(runtimeSha256=HASHES["X64"], before=bracket, after=bracket.copy()))

    def test_retirement_and_reactivation_restore_only_frozen_history(self):
        start = self.precise_snapshot(1000, 2, 1, 0)
        end = self.precise_snapshot(700, 1, 2, 500)
        self.assertEqual(precise_delta(dict(start=start, end=end), "X64", False), 200)
        resumed = self.precise_snapshot(1500, 2, 3, 0)
        self.assertEqual(precise_delta(dict(start=end, end=resumed), "X64", False), 300)

    def test_calibration_must_demonstrate_omission_and_keep_every_attempt(self):
        start = self.precise_snapshot(1000, 2, 1, 0)["retiredHeapEvidence"]
        end = self.precise_snapshot(700, 1, 2, 500)["retiredHeapEvidence"]
        success = dict(round=0, start=start, end=end, startRaw=1000, endRaw=700, threadTotal=200,
                       raw=-300, restored=500, corrected=200, agrees=True, exercised=True)
        quiet = dict(success, endRaw=1100, end=self.precise_snapshot(1100, 2, 1, 0)["retiredHeapEvidence"],
                     raw=100, corrected=100, restored=0, threadTotal=100, exercised=False)
        report = dict(runtime="10.0.15", architecture="X64", passed=True, attempts=[quiet, dict(success, round=1)])
        with patch("retired_heaps.read", return_value=report):
            validate_calibration("fixture", "X64")
            for attempts in ([quiet], [dict(success, round=1)], [success, dict(success, round=1)],
                             [dict(quiet, threadTotal=102), dict(success, round=1)],
                             [dict(success, corrected=201)], [dict(success, threadTotal=203)]):
                report["attempts"] = attempts
                with self.assertRaises(EvidenceError):
                    validate_calibration("fixture", "X64")

    def test_reject_wrong_build_unstable_bracket_and_inconsistent_transition(self):
        for change in ({"changes": 3}, {"active": 2}, {"retiredBytes": 400}, {"activeBytes": 500}):
            start = self.precise_snapshot(1000, 2, 1, 0)
            end = self.precise_snapshot(700, 1, 2, 500)
            end["retiredHeapEvidence"]["after"].update(change)
            with self.assertRaises(EvidenceError):
                precise_delta(dict(start=start, end=end), "X64", False)
        end = self.precise_snapshot(700, 1, 1, 500)
        with self.assertRaises(EvidenceError):
            precise_delta(dict(start=start, end=end), "X64", False)
        end = self.precise_snapshot(700, 1, 2, 500)
        end["retiredHeapEvidence"]["runtimeSha256"] = HASHES["Arm64"]
        with self.assertRaises(EvidenceError):
            precise_delta(dict(start=start, end=end), "X64", False)

    def test_fixed_runtime_never_adds_retired_history(self):
        start = dict(isServerGc=True, architecture="Arm64", runtimeVersion="11.0.0", totalAllocatedBytes=500)
        end = dict(start, totalAllocatedBytes=800)
        self.assertEqual(precise_delta(dict(start=start, end=end), "Arm64", True), 300)
        end["retiredHeapEvidence"] = {}
        with self.assertRaises(EvidenceError):
            precise_delta(dict(start=start, end=end), "Arm64", True)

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

    def test_extended_block_requires_three_separately_balanced_cycles(self):
        arms = {"fixed", "copy", "candidate"}
        cycle = list(permutations(sorted(arms)))
        orders = cycle + cycle[::-1] + cycle[3:] + cycle[:3]
        rows = [dict(run=i, cohort=arm) for i, order in enumerate(orders, 1) for arm in order]
        check_order(rows, arms, 18)
        with self.assertRaises(EvidenceError):
            check_order(rows, arms)
        with self.assertRaises(EvidenceError):
            check_order(rows[:36], arms, 12)
        # Overall slot counts remain balanced, but the first two cycles no longer are.
        rows[0]["cohort"], rows[18]["cohort"] = rows[18]["cohort"], rows[0]["cohort"]
        with self.assertRaises(EvidenceError):
            check_order(rows, arms, 18)

    def test_extended_resource_comparisons_reject_partial_series(self):
        rows = [pair("fixed", "copy"), pair("copy", "fixed")]
        for row in rows:
            row["pairedRuns"] = list(range(1, 19))
            row["metrics"][CPU]["pairs"] = 18
        self.assertEqual(len(resource_checks(rows, False, CPU, 18)), 2)
        rows[1]["pairedRuns"].pop()
        with self.assertRaises(EvidenceError):
            resource_checks(rows, False, CPU, 18)

    def test_extended_rate_uses_all_eighteen_pairs(self):
        arms = {"fixed", "copy", "candidate"}
        rows = []
        for run in range(1, 19):
            for arm in arms:
                metrics = {k: 100 for k in (CPU, RATE, PEAK, *LATENCY)}
                if arm == "candidate" and run > 6:
                    metrics[RATE] = 90
                rows.append(dict(cohort=arm, run=run, metrics=metrics, readyMilliseconds=50,
                                 validated=1000, externalWarmups=100))
        summary = dict(runs=rows, lifecycle=rows)
        result = core_checks(summary, arms, 18)
        self.assertEqual(result["medianPairedRatios"]["candidate/fixed"], 0.9)
        self.assertFalse(any(result["metrics"][RATE]["candidateWithinBudgetInThisBlock"].values()))
        with self.assertRaises(EvidenceError):
            core_checks(summary, arms)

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
