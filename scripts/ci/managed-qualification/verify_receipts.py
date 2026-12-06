"""Verify one completed Conduit managed qualification run and write its image receipts."""

import argparse
import gzip
import hashlib
import json
import re
import subprocess
import tarfile
import tempfile
import zipfile
from collections import Counter
from contextlib import ExitStack
from decimal import Decimal
from pathlib import Path, PurePosixPath

API = "repos/nickna/Conduit/actions/"
FALLBACK = "911d7b6bbe54b4a6b77058b75ee2a86bc2d59097"
SCHEMA = json.loads(Path(__file__).with_name("schema.json").read_text(encoding="utf-8"))
ARCHES = {"amd64": "x86_64", "arm64": "aarch64"}
MAJORS = ("16", "17")
STAGES = ["before", "candidate", "rollback"]
SERVICES = {"admin", "http", "webadmin"}
PACKAGES = {
    "busybox": "1.38.0-r9",
    "busybox-binsh": "1.38.0-r9",
    "ssl_client": "1.38.0-r9",
    "libssl3": "3.5.10-r0",
    "libcrypto3": "3.5.10-r0",
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique(rows, key):
    result = {row[key]: row for row in rows}
    require(len(result) == len(rows), f"Duplicate {key}")
    return result


def sha(data):
    return "sha256:" + hashlib.sha256(data).hexdigest()


def digest(stream):
    return "sha256:" + hashlib.file_digest(stream, "sha256").hexdigest()


def api(path):
    return json.loads(subprocess.check_output(["gh", "api", API + path]))


def listing(run, field):
    page = api(f"runs/{run}/{field}?per_page=100")
    require(len(page[field]) == page["total_count"], f"Incomplete {field} listing")
    return page[field]


def verify_provider(stats):
    # Include the cancelled stream in the original credential's total.
    expected = dict(completed=9, streamed=4, rejectedCredentials=0, observedCredentialHashes={
        hashlib.sha256(b"phase2-provider-v10").hexdigest(): 8,
        hashlib.sha256(b"phase2-provider-v11").hexdigest(): 5,
    })
    # Preserve JSON types so false cannot substitute for a zero rejection count.
    require(json.dumps(stats, sort_keys=True) == json.dumps(expected, sort_keys=True),
            "Wrong provider calls or rotated credentials")


def verify_ci(meta, jobs):
    require(meta["path"] == ".github/workflows/ci.yml" and meta["event"] == "workflow_dispatch",
            "Expected a manual CI run")
    require(meta["status"] == "completed" and meta["conclusion"] == "success", "CI has not succeeded")
    require(all(j["conclusion"] == "success" and j["head_sha"] == meta["head_sha"] for j in jobs),
            "Every CI job must succeed on the same commit")
    named = unique(jobs, "name")
    require("CI required" in named, "Missing required CI job")
    required = {
        "Verify archive scan and native execution identities",
        "Enforce unchanged release image security policy",
        "Enforce the same image policy on the rollback set",
        *(f"Rehearse upgrade and rollback on PostgreSQL {major}" for major in MAJORS),
    }
    for arch in ARCHES:
        job = named[f"Packaged application business flows ({arch})"]
        require(job["run_attempt"] == meta["run_attempt"], f"Stale packaged job for {arch}")
        passed = {s["name"] for s in job["steps"] if s["conclusion"] == "success"}
        require(required <= passed, f"{arch} missing successful steps: {required - passed}")


def artifact_zip(cache, artifact):
    number = artifact["id"]
    path = cache / f"{number}.zip"
    download = not path.exists()
    source = path.with_suffix(".partial") if download else path
    if download:
        require(not artifact["expired"], f"Expired archive {number}")
        with source.open("wb") as dest:
            subprocess.run(["gh", "api", API + f"artifacts/{number}/zip"], stdout=dest, check=True)
    require(source.stat().st_size == artifact["size_in_bytes"], f"Wrong size for {source}")
    with source.open("rb") as stream:
        require(digest(stream) == artifact["digest"], f"Wrong GitHub digest for {source}")
    if download:
        source.replace(path)
    return zipfile.ZipFile(path)


def image_file(image, layers, names, label, size_limit=None):
    """Read one regular file from the merged image, allowing alternate locations."""
    targets = {PurePosixPath(name) for name in names}
    parents = {parent for target in targets for parent in target.parents}
    whiteouts = {}
    for target in targets:
        path = target
        while path.name:
            for marker in (path.with_name(".wh." + path.name), path.parent / ".wh..wh..opq"):
                whiteouts.setdefault(marker, set()).add(target)
            path = path.parent

    visible = {}
    for layer in layers:
        # OCI whiteouts affect lower layers only, regardless of tar entry order.
        added = {}
        with image.extractfile(layer) as data, tarfile.open(fileobj=data, mode="r|*") as files:
            for member in files:
                path = PurePosixPath(member.name)
                require(not path.is_absolute() and ".." not in path.parts, "Unexpected image layer path")
                for target in whiteouts.get(path, ()):
                    visible.pop(target, None)
                if path in parents:
                    require(member.isdir(), f"Unexpected {label} parent {path}")
                if path in targets:
                    require(path not in added and member.isfile() and
                            (size_limit is None or member.size <= size_limit), f"Unexpected {label} at {path}")
                    added[path] = files.extractfile(member).read()
        visible.update(added)
    require(visible, f"Missing {label}")
    require(len(visible) == 1, f"Ambiguous {label}")
    return next(iter(visible.values()))


def apk_inventory(image, layers):
    raw = image_file(image, layers, ("lib/apk/db/installed", "usr/lib/apk/db/installed"), "Alpine package database")
    packages = {}
    for entry in raw.decode().split("\n\n"):
        fields = dict(line.split(":", 1) for line in entry.splitlines() if ":" in line)
        if fields.get("P") in PACKAGES:
            packages[fields["P"]] = fields["V"]
    require(packages == PACKAGES, f"Unexpected WebAdmin packages: {packages}")
    return packages


def api_tiering(image, layers, config, service, mode="disabled"):
    """Check the managed launch path in a Docker save without running the image."""
    require(config.get("WorkingDir") == "/app" and
            config.get("Entrypoint") == ["dotnet", f"ConduitLLM.{service}.dll"], f"Unexpected {service} entrypoint")
    for setting in config.get("Env") or []:
        key = setting.partition("=")[0].lower()
        require(not key.startswith(("dotnet_tiered", "complus_tiered", "dotnet_tc_", "complus_tc_")),
                f"Image overrides {service} tiering")
    name = f"app/ConduitLLM.{service}.runtimeconfig.json"
    raw = image_file(image, layers, (name,), f"{service} runtime configuration", size_limit=65536)
    options = json.loads(raw)["runtimeOptions"]
    properties = options["configProperties"]
    if mode == "default":
        require(options["tfm"] == "net11.0" and
                not any(key.startswith("System.Runtime.Tiered") for key in properties),
                f"Expected default {service} tiering")
        return dict(runtimeConfigSha256=sha(raw), tiering="runtime-default")
    require(mode == "disabled", f"Unknown {service} tiering mode")
    allowed = {"System.Runtime.TieredPGO", "System.Runtime.TieredCompilation"}
    require(options["tfm"] == "net11.0" and properties.get("System.Runtime.TieredPGO") is False and
            properties.get("System.Runtime.TieredCompilation", True) is True and
            all(key in allowed or not key.startswith("System.Runtime.Tiered") for key in properties),
            f"Wrong {service} tiering")
    return dict(runtimeConfigSha256=sha(raw), tieredPGO=False)


def verify_tar(archive, member, expected, manifest, arch, role, check_tiering=False, fallback=FALLBACK):
    # Docker save stores uncompressed layer hashes in config.rootfs.diff_ids.
    # Registry layer digests can differ because the registry compresses layers.
    with tempfile.TemporaryFile() as raw:
        checksum = hashlib.sha256()
        with archive.open(member) as source:
            while chunk := source.read(1024 * 1024):
                checksum.update(chunk)
                raw.write(chunk)
        require("sha256:" + checksum.hexdigest() == expected, f"Wrong archive digest for {member}")
        raw.seek(0)
        with tarfile.open(fileobj=raw, mode="r:") as image:
            require(len(image.getnames()) == len(set(image.getnames())), f"Duplicate member in {member}")
            saved, = json.load(image.extractfile("manifest.json"))
            data = image.extractfile(saved["Config"]).read()
            descriptor = manifest["config"]
            require(sha(data) == descriptor["digest"] and len(data) == descriptor["size"],
                    f"Registry and archive configs disagree for {member}")
            config = json.loads(data)
            require(config["os"] == "linux" and config["architecture"] == arch, f"Wrong platform for {member}")
            if role.startswith("fallback-"):
                require(config["config"]["Labels"]["org.opencontainers.image.revision"] == fallback,
                        f"Wrong fallback revision for {member}")
            layers = saved["Layers"]
            require(layers and len(layers) == len(manifest["layers"]), f"Wrong layer count for {member}")
            for name, expected_layer in zip(layers, config["rootfs"]["diff_ids"], strict=True):
                with image.extractfile(name) as blob:
                    compressed = blob.read(2) == b"\x1f\x8b"
                    blob.seek(0)
                    actual = digest(gzip.GzipFile(fileobj=blob) if compressed else blob)
                    require(actual == expected_layer, f"Wrong layer {name} in {member}")
            if role == "webadmin":
                return apk_inventory(image, layers)
            if role in ("http", "admin") and check_tiering:
                service = "Gateway" if role == "http" else "Admin"
                return api_tiering(image, layers, config["config"], service, check_tiering)


def verify_scan(data, ref, config):
    scan = json.loads(data)
    require(scan["ArtifactName"] == ref and scan["Metadata"]["ImageID"] == config,
            f"Scan identity mismatch for {ref}")
    require(any(r.get("Class") == "os-pkgs" for r in scan["Results"]), f"Missing OS scan for {ref}")
    findings = [v for result in scan["Results"] for v in result.get("Vulnerabilities", [])]
    counts = Counter(v["Severity"] for v in findings)
    require(not counts["CRITICAL"], f"Critical vulnerability in {ref}")
    high = sorted({
        (v["VulnerabilityID"], v["PkgName"], v["InstalledVersion"], v.get("FixedVersion", ""))
        for v in findings if v["Severity"] == "HIGH"
    })
    return dict(scan=sha(data), scanCounts=dict(counts),
                high=[dict(zip(("advisory", "package", "version", "fixed"), item)) for item in high])


def verify_images(meta, arch, evidence, archives, rollback, check_tiering=False, fallback=FALLBACK,
                  admin_tiering=False):
    root = "image-evidence/"
    state = json.loads(evidence.read(root + "state.json"))
    verification = json.loads(evidence.read(root + "verification.json"))
    source = state["source"]
    require(source["checkoutSha"] == meta["head_sha"] and source["event"] == meta["event"]
            and source["runId"] == str(meta["id"]) and source["runAttempt"] == str(meta["run_attempt"]),
            f"Stale build metadata for {arch}")
    boot = verification["nativeBoot"]
    require(state["platform"] == boot["hostPlatform"] == "linux/" + arch
            and verification["succeeded"] is True and boot["succeeded"] is True and boot["checks"] > 0,
            f"Missing native boot verification for {arch}")
    built = unique(state["images"], "service")
    verified = unique(verification["images"], "service")
    require(built.keys() == verified.keys() == SERVICES, "Incomplete candidate image set")
    registry = state["registry"]["origin"].removeprefix("http://")
    images = {}
    platform = dict(images=images, boot=boot, scanner=verification["scanner"], source=source)
    for role, item in built.items():
        manifest = evidence.read(root + role + ".registry-manifest.json")
        parsed = json.loads(manifest)
        config = parsed["config"]["digest"]
        ref = f"{registry}/ci/{role}@{sha(manifest)}"
        require(item["registryManifestDigest"] == sha(manifest) and item["configDigest"] == config
                and item["imageId"] in (config, sha(manifest))
                and item["scanReference"] == ref, f"Wrong candidate identity for {role}")
        scan = evidence.read(root + "security/" + role + ".json")
        require(verified[role]["passed"] is True and sha(scan) == verified[role]["reportSha256"],
                f"Unverified scan for {role}")
        archive = item["archiveSha256"]
        require(archives.getinfo(role + ".tar").file_size == item["archiveBytes"], f"Wrong {role} archive size")
        mode = admin_tiering if role == "admin" else check_tiering
        inventory = verify_tar(archives, role + ".tar", archive, parsed, arch, role, mode)
        if role == "webadmin":
            platform["webadminPackages"] = inventory
        elif role == "http" and check_tiering:
            platform["gatewayTiering"] = inventory
        elif role == "admin" and admin_tiering:
            platform["adminTiering"] = inventory
        images[role] = dict(manifest=sha(manifest), config=config, archive=archive, **verify_scan(scan, ref, config))

    for role in ("admin", "gateway"):
        prefix = "fallback/" + role
        manifest = rollback.read(prefix + ".manifest.json")
        parsed = json.loads(manifest)
        config = parsed["config"]["digest"]
        archive = "sha256:" + rollback.read(prefix + ".sha256").decode().split()[0]
        ref = f"{registry}/rollback/{role}@{sha(manifest)}"
        scan = rollback.read(prefix + ".scan.json")
        verify_tar(rollback, prefix + ".tar", archive, parsed, arch, "fallback-" + role, fallback=fallback)
        images["fallback-" + role] = dict(manifest=sha(manifest), config=config, archive=archive,
                                          **verify_scan(scan, ref, config))
    return platform


def verify_browser(stage):
    browser = stage["browser"]
    label = stage["name"]
    require(stage["status"] == "passed" and stage["health"] == 200 and browser["engine"] == "Chromium"
            and browser["pageErrors"] == [] and browser.get("successfulNavigations") == 3
            and all(browser[k] is True for k in ("uiRenderedRealKey", "creationDialog",
                                                 "bffCredentialAcceptedOnce", "authHeaderRemovalRejected")),
            f"{label}: require current three-navigation Chromium report")
    keys = "/v1/admin/virtual-keys"
    groups = "/v1/admin/virtual-key-groups"
    requests = stage["requests"]
    network = stage["adminNetwork"]
    require(all(not any(r.get(k) for k in ("error", "blocked", "cors", "cancelled"))
                and r.get("wireStatus", r["status"]) == r["status"] for r in network),
            f"{label}: failed Admin network request")

    def statuses(rows, method, path):
        return [r["status"] for r in rows if (r["method"], r["path"]) == (method, path)]

    preflight = statuses(network, "OPTIONS", keys)
    require(preflight and all(s == 204 for s in preflight + statuses(network, "OPTIONS", groups)),
            f"{label}: missing or failed real Admin preflight")
    reads = statuses(network, "GET", keys)
    require(reads == statuses(requests, "GET", keys) and reads[:-1] == [200] * 4 and reads[-1] in (401, 403),
            f"{label}: expected three key reads, one successful token use and one rejected replay")
    group_reads = statuses(network, "GET", groups)
    require(len(group_reads) >= 3 and all(s == 200 for s in group_reads), f"{label}: failed group reads")
    pages = [r["path"] for r in requests if r["method"] == "GET" and r["status"] == 200]
    tokens = statuses(requests, "POST", "/api/auth/ephemeral-master-key")
    require(pages == ["/virtualkeys", keys] * 3 + [keys]
            and statuses(requests, "GET", "/virtualkeys") == [200] * 3
            and len(tokens) >= 4 and all(s == 200 for s in tokens), f"{label}: missing page or BFF response")
    return dict(stage=label, successfulNavigations=3, keyPreflights204=len(preflight),
                groupReads200=len(group_reads), replayStatus=reads[-1])


def is_zero(value):
    # JSON false also converts to Decimal(0), but is not a recorded balance.
    return not isinstance(value, bool) and Decimal(value) == 0


def verify_drained(drain, group):
    require(all(is_zero(drain[k]) for k in ("pendingSpend", "pendingUnits", "pendingWindowUnits"))
            and isinstance(drain["windows"], list) and all(is_zero(w["value"]) for w in drain["windows"]),
            f"Undrained {group} spend")


def verify_accounting(stages):
    before, candidate, rollback = stages
    hold = rollback["hold"]
    require(before["hold"] == candidate["hold"] == hold and Decimal(hold["held"]) > 0
            and re.fullmatch("[0-9a-f]{64}", hold["sha256"]) and int(hold["virtualKeyId"]) > 0
            and hold["knownUnits"] == "40000" and hold["ledgerRows"] == 1 and hold["settled"] == "0.00040000",
            "Missing or changed cancelled-stream hold")
    for stage in stages:
        for group in ("cancelled", "queued"):
            verify_drained(stage["drained"][group], group)
    require(all(s["queuedBeforeSwap"] == 2 and s["batchBeforeSwap"] == 1 for s in (before, candidate)),
            "Missing queued messages before swap")
    queue = rollback["queue"]
    require(candidate["queue"] == queue and queue["ledgerRows"] == 1 and queue["debit"] == "0.00000100"
            and queue["balance"] == "99.99999900" and queue["pending"] == 0
            and queue["window"] == "2026-10-10T01:00:00Z",
            "Incorrect replay settlement")


def verify_checkpoint(checkpoint, end, count):
    logs, ledger, group = (checkpoint[k] for k in ("logs", "ledger", "group"))
    require(checkpoint["migrations"] == end["migrations"] and end["migrations"]
            and checkpoint["postgresVersion"] == end["postgresVersion"], "Database identity changed")
    require(logs["count"] == count and logs["wrongUsageOrStatus"] == ledger["duplicateKeys"] == 0,
            "Wrong request count, usage, status or duplicate ledger key")
    cost = Decimal("0.0004") * count
    require(Decimal(logs["cost"]) == Decimal(ledger["debit"]) == Decimal(group["spent"]) == cost
            and Decimal(group["balance"]) + cost == Decimal(group["credits"]) == 100, "Spend does not reconcile")
    reservations = checkpoint["reservations"]
    require(all(type(reservations[k]) is int and reservations[k] == 0 for k in ("active", "started", "indeterminate"))
            and is_zero(reservations["reservedSpend"]), "Outstanding normal reservations")
    verify_drained(reservations, "normal")
    require(checkpoint["providerCiphertext"]["protected"] is True and checkpoint["dataProtection"]["keyCount"] > 0
            and checkpoint["dataProtection"] == end["dataProtection"], "Missing protection or changed key ring")


def verify_scrape(record):
    state = record.get("scrape", {})
    require(state.get("runtimeEnabled") is True and state.get("asyncProfilerEnabled") is False,
            f"{record['role']} missing runtime counters or unexpected async profiling after scrape")


def verify_hosts(hosts, candidate):
    require(len(hosts) == 4, "Expected two host probes per API")
    settings = {"admin": ("Webhooks:Delivery:AttemptTimeoutSeconds", 0),
                "gateway": ("UsageTracking:GracefulShutdownSeconds", 1)}
    for role, (key, invalid) in settings.items():
        bad, good = [h for h in hosts if h["role"] == role]
        require(bad["image"] == good["image"] == candidate["images"][role]["id"]
                and bad["key"] == good["key"] == key, f"Wrong {role} host probe")
        require(bad["environment"] == good["jsonAndCli"] == invalid and bad["jsonAndCli"] == 10
                and good["environment"] == 7 and bad["rejectedExit"] > 0, f"{role} precedence check failed")
        require(good["restarts"] == 1 and good["workerExit"] > 0 and good["workerExit"] != 137
                and good["sigtermExit"] == 0 and good["after"] > good["before"], f"{role} restart check failed")
        # Earlier archives predate the in-process subscription probe.
        if "scrape" in good:
            verify_scrape(good)


def verify_upgrade(upgrade, admin):
    require(upgrade["previousRevision"] == SCHEMA["previousRevision"]
            and re.fullmatch(r"[0-9a-f]{64}", upgrade["previousMigratorSha256"])
            and upgrade["upgradeImage"] == admin
            and upgrade["previous"] == SCHEMA["previous"]
            and upgrade["upgraded"] == SCHEMA["previous"] + SCHEMA["upgrade"], "Wrong schema upgrade")


def verify_empty_batches(checkpoint):
    rows = checkpoint["batchRows"]
    require(rows.keys() == set(SCHEMA["emptyTables"])
            and all(type(n) is int and n == 0 for n in rows.values()), "Unexpected batch state")


def verify_publishers(records, revision, before, candidate, batch_schema):
    publishers = unique(records, "revision" if batch_schema else "targetFramework")
    keys = (SCHEMA["fallbackRevision"], revision) if batch_schema else ("net10.0", "net11.0")
    require(len(publishers) == 2 and publishers.keys() == set(keys), "Missing or unexpected publishers")
    for key, stage in zip(keys, (before, candidate)):
        publisher = publishers[key]
        require(publisher["targetFramework"] == ("net11.0" if batch_schema else key)
                and re.fullmatch(r"[0-9a-f]{64}", publisher["sha256"])
                and publisher["publisherImage"] == stage["images"]["admin"]["id"]
                and publisher["queuedWhileApplicationHostsStopped"] is True, f"Wrong {key} producer")
    return publishers


def verify_database(archive, major, arch, revision, images, fallback=FALLBACK):
    name, = [n for n in archive.namelist() if n.startswith(major + "/") and n.endswith("/report.json")]
    base = name.removesuffix("report.json")
    raw = archive.read(name)
    report = json.loads(raw)

    def read(suffix):
        return json.loads(archive.read(base + suffix))

    batch_schema = fallback == SCHEMA["fallbackRevision"]
    require(report["candidateRevision"] == revision and report["fallbackRevision"] == fallback,
            "Wrong rehearsal revision")
    require(report["production"] is False and report["status"] == "passed" and report["rollbackExercised"] is True
            and report["cleanupSucceeded"] is True, "Incomplete isolated rehearsal")
    cleanup = read("cleanup.json")
    require(cleanup and all(c["removed"] is True for c in cleanup), "Incomplete cleanup")
    host = report["dockerHost"]
    require(host["OSType"] == "linux" and host["Architecture"] == ARCHES[arch], "Wrong native Docker host")
    manifests = unique(report["candidateManifests"], "service")
    require(manifests.keys() == SERVICES, "Incomplete rehearsal manifests")
    for role, item in manifests.items():
        known = images[role]
        require(item["registryManifestDigest"] == known["manifest"] and item["configDigest"] == known["config"]
                and item["archiveSha256"] == known["archive"], f"Unbound rehearsal image {role}")

    stages = report["stages"]
    web = report["webadmin"]["stages"]
    require([s["name"] for s in stages] == [s["name"] for s in web] == STAGES, "Wrong stage sequence")
    before, candidate, rollback = stages
    require(before["images"] == rollback["images"] and before["images"]["webadmin"] == candidate["images"]["webadmin"],
            "Rollback changed original images")
    for stage, roles in ((before, ["fallback-admin", "fallback-gateway"]), (candidate, ["admin", "http"])):
        for service, role in zip(("admin", "gateway", "webadmin"), [*roles, "webadmin"]):
            require(stage["images"][service]["id"] in (images[role]["config"], images[role]["manifest"]),
                    f"Wrong running image for {role}")
    require(report["webadmin"]["sessionOriginPreserved"] is True and len({s["origin"] for s in web}) == 1
            and all(s["imageId"] == candidate["images"]["webadmin"]["id"] for s in web), "WebAdmin changed")
    navigation = [verify_browser(s) for s in web]
    require(report["hosts"] == read("hosts.json"), "Conflicting host results")
    verify_hosts(report["hosts"], candidate)
    verify_accounting(stages)
    verify_provider(read("provider-stats.json"))

    requests = report["executedRequests"]
    require(report["successfulRequests"] == len(requests) == 12 and report["expectedCostUsd"] == "0.00480000"
            and Counter(r["stage"] for r in requests) == dict(before=3, candidate=4, rollback=5)
            and all(r["status"] == 200 and r["usage"] == dict(prompt=100, completion=50)
                    and Decimal(str(r["costUsd"])) == Decimal("0.0004") for r in requests), "Wrong billed requests")
    end = read("after-host-tests-checkpoint.json")
    require(end["postgresVersion"].startswith(major + "."), "Wrong PostgreSQL major")
    verify_checkpoint(end, end, 12)
    if batch_schema:
        verify_upgrade(report["schemaUpgrade"], candidate["images"]["admin"]["id"])
        require(end["migrations"] == report["schemaUpgrade"]["upgraded"], "Lost upgraded schema")
        verify_empty_batches(end)
    else:
        require(end["migrations"] == SCHEMA["previous"], "Wrong historical migration history")
    for stage, count in zip(STAGES, (3, 7, 12)):
        for suffix in ("", "-after-shutdown"):
            checkpoint = read(stage + suffix + "-checkpoint.json")
            verify_checkpoint(checkpoint, end, count)
            if batch_schema:
                verify_empty_batches(checkpoint)

    publishers = verify_publishers([json.loads(archive.read(n)) for n in archive.namelist()
                                    if n.startswith(base) and n.endswith("-publisher-identity.json")],
                                   revision, before, candidate, batch_schema)

    return dict(
        reportSha256=sha(raw), server=end["postgresVersion"], kernel=host["KernelVersion"], host=host,
        fixtures={k: v["id"] for k, v in report["fixtureImages"].items()},
        migrationCount=len(end["migrations"]), lastMigration=end["migrations"][-1],
        **(dict(schemaUpgrade=report["schemaUpgrade"], batchRows=end["batchRows"],
                publisherHashes={k: v["sha256"] for k, v in publishers.items()}) if batch_schema else {}),
        normal={k: end[k] for k in ("logs", "ledger", "group")},
        cancelled=rollback["hold"], replayed=rollback["queue"], producers=sorted(publishers),
        hostChecks=report["hosts"], checks=len(report["checks"]), cleanup=True,
        browserChecks=[len(s["checks"]) for s in web], browserVersions=[s["browser"]["version"] for s in web],
        navigation=navigation, batchRequestsPerSwap=1, spendRequestsPerSwap=2,
        allGroupsDrainedAfterEachShutdown=True, webadminSameOrigin=True,
    )


def collect(run, cache, check_tiering=False, fallback=FALLBACK, admin_tiering=False):
    meta = api(f"runs/{run}")
    jobs = listing(run, "jobs")
    verify_ci(meta, jobs)
    artifacts = unique(listing(run, "artifacts"), "name")
    platforms = {}
    cache.mkdir(parents=True, exist_ok=True)
    for arch in ARCHES:
        print(f"Checking {arch} archives and PostgreSQL rehearsals", flush=True)
        receipts = {}
        with ExitStack() as stack:
            def acquire(prefix):
                name = prefix + "-" + arch
                item = artifacts[name]
                receipts[name] = {k: item[k] for k in ("id", "digest", "size_in_bytes", "expires_at")}
                archive = stack.enter_context(artifact_zip(cache, item))
                require(len(archive.namelist()) == len(set(archive.namelist())), f"Duplicate member in {name}")
                return archive

            evidence = acquire("packaged-application-evidence")
            archives = acquire("packaged-image-archives")
            rollback = acquire("managed-rollback")
            platform = verify_images(meta, arch, evidence, archives, rollback, check_tiering, fallback, admin_tiering)
            platform["artifacts"] = receipts
            platform["databases"] = {
                major: verify_database(rollback, major, arch, meta["head_sha"], platform["images"], fallback)
                for major in MAJORS
            }
            platforms[arch] = platform
    final = api(f"runs/{run}")
    require(all(final[k] == meta[k] for k in ("run_attempt", "status", "conclusion", "head_sha")),
            "CI changed during verification")
    return dict(revision=meta["head_sha"], url=meta["html_url"], event=meta["event"], attempt=meta["run_attempt"],
                status=meta["status"], conclusion=meta["conclusion"], fallbackRevision=fallback,
                jobs=[{k: j[k] for k in ("name", "conclusion", "id")} for j in jobs], platforms=platforms)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("run", type=int, help="GitHub Actions run ID")
    parser.add_argument("--cache", required=True, type=Path, help="Directory for GitHub artifact ZIPs")
    parser.add_argument("--output", required=True, type=Path, help="Destination JSON, replaced only on success")
    parser.add_argument("--check-tiering", nargs="?", choices=("default", "disabled"), const="disabled",
                        help="Verify default .NET 11 tiering or the earlier disabled dynamic PGO setting "
                             "(bare flag retains the earlier check)")
    parser.add_argument("--require-scrape", action="store_true",
                        help="Require the post-scrape event source probe in both hosts on every swap")
    parser.add_argument("--batch-schema", action="store_true",
                        help="Require the four batch migrations and the pinned same-schema .NET 11 fallback")
    parser.add_argument("--check-admin-tiering", choices=("default", "disabled"),
                        help="Verify the managed Admin tiering setting independently of Gateway")
    args = parser.parse_args()
    fallback = SCHEMA["fallbackRevision"] if args.batch_schema else FALLBACK
    result = collect(args.run, args.cache, args.check_tiering, fallback, args.check_admin_tiering)
    if args.require_scrape:
        for platform in result["platforms"].values():
            for database in platform["databases"].values():
                for record in database["hostChecks"]:
                    if "workerExit" in record:
                        verify_scrape(record)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    temporary = args.output.with_name(args.output.name + ".partial")
    temporary.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8", newline="\n")
    temporary.replace(args.output)
    print(f"Verified {result['revision']} and wrote {args.output}")


if __name__ == "__main__":
    main()
