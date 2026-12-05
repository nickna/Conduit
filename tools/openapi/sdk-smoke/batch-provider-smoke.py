"""Release qualification against the disposable Gateway started by BatchProviderSdkSmokeTests."""
import json
import os
import time

from openai import APIStatusError, OpenAI


def require(condition, message):
    if not condition:
        raise AssertionError(message)


def expect_error(status, error_type, operation):
    try:
        operation()
    except APIStatusError as error:
        require((error.status_code, error.type) == (status, error_type), str(error))
        return
    raise AssertionError(f"Expected HTTP {status}")


def wait_for(job_id, status):
    deadline = time.monotonic() + 70
    while True:
        job = client.batches.retrieve(job_id)
        if job.status == status:
            return job
        if job.status in {"failed", "expired", "cancelled", "completed"} or time.monotonic() >= deadline:
            raise AssertionError(f"Expected {status}: {job}")
        time.sleep(0.2)


def download(file):
    require(file.startswith("file-"), f"Expected a local file ID: {file}")
    return [json.loads(line) for line in client.files.content(file).read().splitlines()]


def delete_when_eligible(file_id):
    deadline = time.monotonic() + 30
    while True:
        try:
            return client.files.delete(file_id).deleted
        except APIStatusError as error:
            if error.status_code != 409 or time.monotonic() >= deadline:
                raise
            time.sleep(0.2)


base = os.environ["CONDUIT_SMOKE_BASE_URL"]
alias = os.environ["CONDUIT_SMOKE_CHAT_MODEL"]
window = os.environ["CONDUIT_SMOKE_BATCH_WINDOW"]
endpoint = "/v1/chat/completions"

with (OpenAI(base_url=base, api_key="smoke-key", max_retries=0) as client,
      OpenAI(base_url=base, api_key="other-smoke-key", max_retries=0) as other):
    payload = "".join(json.dumps({
        "custom_id": row, "method": "POST", "url": endpoint,
        "body": {"model": alias, "messages": [{"role": "user", "content": row}],
                 "max_completion_tokens": 16},
    }) + "\n" for row in ["alpha", "bad", "omega"]).encode()
    expect_error(400, "invalid_request_error", lambda: client.files.create(file=("invalid.jsonl", b"{}\n"), purpose="batch"))
    files = [client.files.create(file=("requests.jsonl", payload), purpose="batch") for _ in range(2)]
    require({f.id for f in client.files.list(limit=1, purpose="batch")} == {f.id for f in files}, "File pagination")
    for f in files:
        require(f.id.startswith("file-") and f.bytes == len(payload) and f.purpose == "batch", "File metadata")
        require(client.files.content(f.id).read() == payload, "Public input was rewritten")
    submission = dict(input_file_id=files[0].id, endpoint=endpoint, completion_window=window)
    expect_error(404, "invalid_request_error", lambda: other.files.retrieve(files[0].id))
    expect_error(400, "invalid_request_error", lambda: client.batches.create(**{**submission, "endpoint": "/v1/embeddings"}))
    expect_error(400, "invalid_request_error", lambda: client.batches.create(**{**submission, "completion_window": "1h"}))
    empty_group_file = other.files.create(file=("empty-budget.jsonl", payload), purpose="batch")
    expect_error(402, "billing_error", lambda: other.batches.create(**{**submission, "input_file_id": empty_group_file.id}))
    require(other.files.delete(empty_group_file.id).deleted, "Unfunded owner could not clean up its input")
    ids = []
    for case, f in zip(["mixed", "drain"], files):
        metadata = {"scenario": case, "alias": alias}
        params = {**submission, "input_file_id": f.id, "metadata": metadata}
        replay = {"Idempotency-Key": f"release-{case}"}
        created = client.batches.create(**params, extra_headers=replay)
        require(created.object == "batch" and created.id.startswith("batch_"), "Local job ID")
        require(client.batches.create(**params, extra_headers=replay).id == created.id, "Duplicate admission")
        expect_error(409, "invalid_request_error", lambda: client.batches.create(
            **{**params, "metadata": {"scenario": "changed"}}, extra_headers=replay))
        expect_error(404, "invalid_request_error", lambda: other.batches.cancel(created.id))
        ids.append(created.id)
        if case == "drain":
            wait_for(created.id, "in_progress")
            # The fixture disables new admissions to this provider when it accepts this job.
            expect_error(400, "invalid_request_error", lambda: client.batches.create(**params))
            expect_error(409, "invalid_request_error", lambda: client.files.delete(f.id))
            require(client.batches.cancel(created.id).status in ("cancelling", "cancelled"), "Cancellation")
        job = wait_for(created.id, "cancelled" if case == "drain" else "completed")
        require(job.metadata == metadata and job.input_file_id == f.id and job.completion_window == window, "Job metadata")
        require((job.request_counts.total, job.request_counts.completed, job.request_counts.failed) ==
                (3, 2, 1), f"Incorrect counts: {job.request_counts}")
        require(job.output_file_id != job.error_file_id, "Result files must be distinct")
        expect_error(404, "invalid_request_error", lambda: other.files.content(job.output_file_id))
        successes = download(job.output_file_id)
        require(len(successes) == 2, "Duplicate or missing results")
        successes = {r["custom_id"]: r for r in successes}
        for row, tokens in [("alpha", 5), ("omega", 9)]:
            r = successes[row]
            response = r["response"]
            body = response["body"]
            require(r["id"].startswith("batch_req_") and response["request_id"].startswith("req_"), "Local result IDs")
            require(response["status_code"] == 200 and r["error"] is None and body["model"] == alias, "Result envelope")
            require(body["choices"][0]["message"]["content"] == row and body["usage"]["prompt_tokens"] == tokens,
                    "Result text or usage was attributed to the wrong custom_id")
            require("cost" not in body["usage"] and "estimated_cost" not in body["usage"], "Private cost exposed")
        failures = download(job.error_file_id)
        require(len(failures) == 1 and failures[0]["custom_id"] == "bad" and failures[0]["response"] is None, "Error row")
        require(failures[0]["error"]["code"] == "invalid_request_error" and
                "private diagnostic" not in failures[0]["error"]["message"], "Error sanitization")
        for file_id in [job.output_file_id, job.error_file_id, f.id]:
            require(delete_when_eligible(file_id), "File deletion")
            expect_error(404, "invalid_request_error", lambda: client.files.retrieve(file_id))
    require({job.id for job in client.batches.list(limit=1)} == set(ids), "Batch pagination")
    require(not list(other.batches.list()) and not list(other.files.list()), "Cross-key listing")
