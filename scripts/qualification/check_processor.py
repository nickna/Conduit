"""Record the assigned native host before a processor-specific qualification block."""

import json
import os
from pathlib import Path
import platform
import subprocess


def model_names(topology):
    return sorted({value.strip() for line in topology.splitlines()
                   for label, sep, value in [line.partition(":")]
                   if sep and label.strip() == "Model name" and value.strip()})


def main():
    env = os.environ
    topology = subprocess.check_output(["lscpu"], text=True, env={**env, "LC_ALL": "C"})
    models = model_names(topology)
    required = env["REQUIRED_PROCESSOR"]
    machine = platform.machine()
    if machine != "aarch64" or env["ARCHITECTURE"] != "Arm64" or not models or not required:
        raise ValueError(f"Cannot verify native ARM64 processor: {machine}, {models}")
    matched = models == [required]
    receipt = dict(run=env["GITHUB_RUN_ID"], attempt=int(env["GITHUB_RUN_ATTEMPT"]),
                   checkout=env["GITHUB_SHA"], candidate=env["CANDIDATE_REVISION"],
                   profile=env["BLOCK_PROFILE"], block=int(env["BLOCK_NUMBER"]),
                   machine=machine, required=required, observed=models, matched=matched,
                   topology=topology.splitlines())
    Path(env["RUNNER_TEMP"], "processor.json").write_text(json.dumps(receipt, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(receipt))
    if not matched:
        raise SystemExit("Processor mismatch before measurement")


if __name__ == "__main__":
    main()
