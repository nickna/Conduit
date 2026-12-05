"""Submit one fixed chat row to a dedicated Conduit deployment and verify its settled charge."""

import argparse
import json
import os
import re
import sys
import time
from datetime import datetime, timezone
from decimal import Decimal, ROUND_HALF_UP
from urllib.parse import urlsplit

import httpx
from openai import OpenAI


class CheckFailed(Exception):
    """Only messages constructed here are safe to print."""


def require(condition, message):
    if not condition:
        raise CheckFailed(message)


def root(name):
    url = os.environ.get(name, "").rstrip("/")
    parts = urlsplit(url)
    require(parts.hostname and not (parts.username or parts.password or parts.query or parts.fragment)
            and (parts.scheme == "https" or (parts.scheme == "http" and parts.hostname in {"localhost", "127.0.0.1", "::1"})),
            f"{name} must be a service root using HTTPS or loopback HTTP.")
    return url


def content(alias):
    row = {"custom_id": "qualification-1", "method": "POST", "url": "/v1/chat/completions",
           "body": {"model": alias, "messages": [{"role": "user", "content": "Reply OK."}],
                    "max_completion_tokens": 16}}
    return (json.dumps(row, ensure_ascii=True, separators=(",", ":")) + "\n").encode()


def optional_rate(value):
    value = Decimal(value)
    require(value.is_finite() and 0 <= value < 100_000_000, "Supply a finite nonnegative approved rate.")
    return value


def rate(value):
    value = optional_rate(value)
    require(value > 0, "Supply a positive input or output rate.")
    return value


def count(data, *names, default=None):
    values = [data[n] for n in names if n in data and data[n] is not None]
    require(all(type(v) is int and 0 <= v <= 2**31 - 1 for v in values) and len(set(values)) <= 1,
            "Invalid or conflicting token counts.")
    return values[0] if values else default


def details(usage, *names):
    found = [usage[n] for n in names if n in usage and usage[n] is not None]
    require(all(isinstance(d, dict) for d in found) and (len(found) < 2 or found[0] == found[1]),
            "Invalid or conflicting usage details.")
    return found[0] if found else {}


def money(value):
    require(isinstance(value, str) and re.fullmatch(r"[0-9]{1,20}\.[0-9]{8}", value),
            "Invalid fixed-point Admin billing amount.")
    return Decimal(value)


def route(read, provider, instance, alias):
    matches = [m for m in read("/model-provider-mappings") if m["isEnabled"]
               and m["modelAlias"].casefold() == alias.casefold()]
    require(len(matches) == 1 and matches[0]["modelAlias"] == alias and matches[0]["providerId"] == instance,
            "Use a dedicated alias with exactly one enabled mapping to the requested instance.")
    p = read(f"/providers/{instance}")
    require(p["id"] == instance and p["isEnabled"] and p["providerType"].casefold() == provider.casefold(),
            "The configured provider instance does not match the requested provider.")
    return matches[0]["providerModelId"]


def verify(job, detail, row, args):
    summary = detail["job"]
    require(summary["id"] == job.id and summary["providerId"] == args.instance
            and summary["providerType"].casefold() == args.provider.casefold() and summary["model"] == args.alias,
            "The admitted job did not use the expected route.")
    require(job.status == "completed" and summary["settlement"] == "Settled" and job.request_counts
            and (job.request_counts.total, job.request_counts.completed, job.request_counts.failed) == (1, 1, 0)
            and detail["outcomes"]["succeeded"] == 1, "A single successful settled row is required.")
    require(row["custom_id"] == "qualification-1" and row.get("error") is None
            and row["response"]["status_code"] == 200 and row["response"]["body"]["model"] == args.alias,
            "The result did not match the submitted alias and custom ID.")
    usage = row["response"]["body"]["usage"]
    prompt, completion = count(usage, "prompt_tokens", "input_tokens"), count(usage, "completion_tokens", "output_tokens")
    require(prompt and completion and completion <= 16 and count(usage, "total_tokens", default=prompt + completion) == prompt + completion,
            "Provider usage was missing or outside the canary bounds.")
    inputs = details(usage, "prompt_tokens_details", "input_tokens_details")
    outputs = details(usage, "completion_tokens_details", "output_tokens_details")
    cached = count({"nested": inputs.get("cached_tokens"), "direct": usage.get("prompt_cache_hit_tokens")},
                   "nested", "direct", default=0)
    reasoning = count({"nested": outputs.get("reasoning_tokens"), "direct": usage.get("reasoning_tokens")}, "nested", "direct")
    require(reasoning is not None or args.reasoning_rate in {None, args.output_rate}, "Missing independently priced reasoning usage.")
    reasoning = reasoning or 0
    require(cached <= prompt and reasoning <= completion and not count(inputs, "cache_write_tokens") and
            not count(inputs, "audio_tokens") and not count(outputs, "audio_tokens") and
            not any(details(inputs, "cache_write_tokens_details").values()), "Unsupported cache-write, audio or conflicting usage.")
    require(not cached or args.cache_rate is not None, "Provide the approved batch cache-read rate for this row.")
    # Completion already includes reasoning. Separate reasoning pricing replaces its output rate.
    expected = ((Decimal(prompt - cached) * args.input_rate + Decimal(cached) * (args.input_rate if args.cache_rate is None else args.cache_rate)
                 + Decimal(completion - reasoning) * args.output_rate
                 + Decimal(reasoning) * (args.output_rate if args.reasoning_rate is None else args.reasoning_rate)) / 1_000_000
                ).quantize(Decimal("0.00000001"), rounding=ROUND_HALF_UP)
    actual = money(summary["actualCost"])
    require(actual == expected == money(detail["confirmedCost"]), "The ledger charge does not match usage and approved rates.")
    standard = money(detail["standardCost"]) if detail["standardCost"] is not None else None
    require(standard is None or standard > actual, "The comparable settled row did not show a discount at ledger precision.")
    return {"checked_at_utc": datetime.now(timezone.utc).isoformat(), "provider": args.provider,
            "provider_instance_id": args.instance, "model_alias": args.alias, "upstream_model": args.upstream_model, "batch_id": job.id,
            "prompt_tokens": prompt, "completion_tokens": completion, "cached_tokens": cached, "reasoning_tokens": reasoning,
            "input_usd_per_million": str(args.input_rate), "output_usd_per_million": str(args.output_rate),
            "cache_usd_per_million": str(args.cache_rate) if args.cache_rate is not None else None,
            "reasoning_usd_per_million": str(args.reasoning_rate) if args.reasoning_rate is not None else None,
            "discount_comparison": "verified" if standard is not None else "unavailable",
            "expected_usd": str(expected), "settled_usd": str(actual), "estimated_standard_usd": detail["standardCost"]}


def run(sdk, read, args):
    model = route(read, args.provider, args.instance, args.alias)
    data = content(args.alias)
    if args.action == "prepare":
        f = sdk.files.create(file=("qualification.jsonl", data), purpose="batch")
        return {"input_file_id": f.id, "upstream_model": model, "billable_submission": False}

    require(model == args.upstream_model, "The current upstream model differs from the approved rate card.")
    file_id = args.input_file_id
    require(re.fullmatch(r"file-[0-9a-f]{32}", file_id), "Supply the local input ID returned by prepare.")
    info = sdk.files.retrieve(file_id)
    require(info.purpose == "batch" and info.bytes == len(data) and sdk.files.content(file_id).read() == data,
            "The input is not the fixed single-row qualification file.")
    # The file ID is the saved operation handle. Replaying after a lost HTTP response uses the same key and body.
    job = sdk.batches.create(input_file_id=file_id, endpoint="/v1/chat/completions", completion_window="24h",
                             metadata={"purpose": "release-qualification"},
                             extra_headers={"Idempotency-Key": "qualify-" + file_id})
    deadline = time.monotonic() + args.wait_minutes * 60
    while True:
        detail = read("/batches/" + job.id)
        require(detail["job"]["providerId"] == args.instance and detail["job"]["model"] == args.alias,
                "Route mismatch. Drain admission and inspect the existing job.")
        require(detail["job"]["settlement"] != "NeedsReconciliation" and detail["job"]["status"] != "NeedsReconciliation",
                "Reconciliation required. Inspect the existing job. Do not issue a replacement.")
        require(job.status not in {"expired", "cancelled", "failed"}, "The canary did not complete successfully.")
        if job.status == "completed" and detail["job"]["settlement"] == "Settled":
            break
        require(time.monotonic() < deadline, "Wait ended. Resume with the same input file ID.")
        time.sleep(min(15, max(0, deadline - time.monotonic())))
        job = sdk.batches.retrieve(job.id)
    require(job.output_file_id and not job.error_file_id, "Unexpected output or error file.")
    lines = sdk.files.content(job.output_file_id).read().splitlines()
    require(len(lines) == 1, "Expected a single output line.")
    return verify(job, detail, json.loads(lines[0]), args)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    actions = parser.add_subparsers(dest="action", required=True)
    for action in ("prepare", "run"):
        p = actions.add_parser(action)
        p.add_argument("--provider", required=True, choices=["OpenAI", "Groq", "DeepInfra"])
        p.add_argument("--instance", required=True, type=int)
        p.add_argument("--alias", required=True)
        if action == "run":
            p.add_argument("--input-file-id", required=True)
            p.add_argument("--upstream-model", required=True)
            p.add_argument("--input-rate", required=True, type=rate)
            p.add_argument("--output-rate", required=True, type=rate)
            p.add_argument("--cache-rate", type=optional_rate)
            p.add_argument("--reasoning-rate", type=optional_rate)
            p.add_argument("--wait-minutes", type=int, default=30)
            p.add_argument("--allow-billable", required=True, action="store_true")
    args = parser.parse_args()
    require(args.instance > 0 and (args.action == "prepare" or args.wait_minutes > 0), "Positive instance and wait time required.")
    gateway, admin = root("CONDUIT_URL"), root("CONDUIT_ADMIN_URL")
    with httpx.Client(base_url=admin + "/v1/admin/", headers={"X-Master-Key": os.environ["CONDUIT_MASTER_KEY"]},
                      follow_redirects=False, timeout=20) as operator, OpenAI(
            base_url=gateway + "/v1", api_key=os.environ["CONDUIT_VIRTUAL_KEY"], max_retries=0, timeout=30,
            http_client=httpx.Client(follow_redirects=False)) as sdk:
        def read(path):
            response = operator.get(path.lstrip("/"))
            response.raise_for_status()
            return response.json()

        print(json.dumps(run(sdk, read, args), indent=2))


if __name__ == "__main__":
    try:
        main()
    except CheckFailed as exc:
        sys.exit(str(exc))
    except Exception as exc:
        # SDK and HTTP exceptions may include response bodies or signed URLs.
        sys.exit(f"Qualification failed ({type(exc).__name__}). Inspect the dedicated deployment and reuse the same input file ID.")
