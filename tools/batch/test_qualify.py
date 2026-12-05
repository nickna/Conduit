import json
import unittest
from decimal import Decimal
from types import SimpleNamespace as Obj
from unittest.mock import Mock

from qualify import CheckFailed, content, run


class QualificationTests(unittest.TestCase):
    def setUp(self):
        fid = "file-" + "b" * 32
        self.args = Obj(action="run", provider="OpenAI", instance=9, alias="canary", upstream_model="vendor-model", input_file_id=fid,
                        input_rate=Decimal("0.50"), output_rate=Decimal("2"), cache_rate=None,
                        reasoning_rate=None, wait_minutes=0)
        self.sdk = Mock()
        self.row = {"custom_id": "qualification-1", "response": {"status_code": 200, "body": {
            "model": "canary", "usage": {"prompt_tokens": 10, "completion_tokens": 3}}}}
        self.sdk.files.retrieve.return_value = Obj(purpose="batch", bytes=len(content("canary")))
        self.sdk.files.content.side_effect = lambda f: Obj(read=lambda: content("canary")
                                                           if f == fid else json.dumps(self.row).encode())
        self.sdk.batches.create.return_value = Obj(id="batch_fixture", status="completed", output_file_id="out",
                                                  error_file_id=None, request_counts=Obj(total=1, completed=1, failed=0))
        self.mappings = [dict(isEnabled=True, modelAlias="canary", providerId=9, providerModelId="vendor-model")]
        self.summary = dict(id="batch_fixture", providerId=9, providerType="OpenAI", model="canary",
                            settlement="Settled", status="Completed", actualCost="0.00001100")
        self.detail = dict(job=self.summary, outcomes={"succeeded": 1}, confirmedCost="0.00001100", standardCost="0.00002200")
        self.admin = {"/model-provider-mappings": self.mappings,
                      "/providers/9": dict(id=9, isEnabled=True, providerType="openAI"),
                      "/batches/batch_fixture": self.detail}

    def check(self):
        return run(self.sdk, self.admin.__getitem__, self.args)

    def test_exact_charge_and_replay(self):
        for _ in range(2):
            self.assertEqual(self.check()["settled_usd"], "0.00001100")
        calls = self.sdk.batches.create.call_args_list
        self.assertEqual(calls[0], calls[1])
        self.assertEqual(calls[0].kwargs["extra_headers"]["Idempotency-Key"], "qualify-" + self.args.input_file_id)
        self.assertNotIn("Reply OK.", json.dumps(self.check()))

    def test_prepare_just_uploads(self):
        self.args.action = "prepare"
        self.sdk.files.create.return_value = Obj(id="file-1")
        self.assertFalse(self.check()["billable_submission"])
        self.sdk.batches.create.assert_not_called()

    def test_ambiguous_route_or_different_input_never_submits(self):
        self.mappings.append(dict(isEnabled=True, modelAlias="CANARY", providerId=19))
        with self.assertRaises(CheckFailed):
            self.check()
        self.mappings.pop()
        self.sdk.files.content.side_effect = lambda _: Obj(read=lambda: b"x")
        with self.assertRaises(CheckFailed):
            self.check()
        self.sdk.batches.create.assert_not_called()

    def test_money_mismatch_and_unsettled_work_never_pass(self):
        self.summary["actualCost"] = "0.00002200"
        with self.assertRaisesRegex(CheckFailed, "charge"):
            self.check()
        self.summary["settlement"] = "NeedsReconciliation"
        with self.assertRaisesRegex(CheckFailed, "Reconciliation"):
            self.check()

    def test_separate_cache_and_reasoning_rates(self):
        self.row["response"]["body"]["usage"].update(prompt_tokens_details={"cached_tokens": 4},
                                                   completion_tokens_details={"reasoning_tokens": 2})
        with self.assertRaisesRegex(CheckFailed, "cache-read"):
            self.check()
        self.args.cache_rate, self.args.reasoning_rate = Decimal("0.25"), Decimal("3")
        self.summary["actualCost"] = self.detail["confirmedCost"] = "0.00001200"
        self.assertEqual(self.check()["expected_usd"], "0.00001200")

    def test_usage_aliases_and_zero_rates_are_preserved(self):
        self.row["response"]["body"]["usage"] = dict(input_tokens=10, output_tokens=3,
                                                   prompt_cache_hit_tokens=4, reasoning_tokens=2)
        self.args.cache_rate = self.args.reasoning_rate = Decimal(0)
        self.summary["actualCost"] = self.detail["confirmedCost"] = "0.00000500"
        self.detail["standardCost"] = None
        report = self.check()
        self.assertEqual((report["expected_usd"], report["cache_usd_per_million"], report["discount_comparison"]),
                         ("0.00000500", "0", "unavailable"))

    def test_invalid_or_unpriced_usage_cannot_qualify(self):
        usage = self.row["response"]["body"]["usage"]
        for name, value in [("total_tokens", 12), ("prompt_tokens_details", []), ("input_tokens", 12),
                            ("completion_tokens_details", {"audio_tokens": 1}), ("reasoning_tokens", True)]:
            with self.subTest(name=name), self.assertRaises(CheckFailed):
                usage[name] = value
                self.check()
            del usage[name]
        self.args.reasoning_rate = Decimal(3)
        with self.assertRaisesRegex(CheckFailed, "Missing"):
            self.check()

    def test_same_or_higher_cost_cannot_prove_discount(self):
        self.detail["standardCost"] = self.summary["actualCost"]
        with self.assertRaisesRegex(CheckFailed, "discount"):
            self.check()
