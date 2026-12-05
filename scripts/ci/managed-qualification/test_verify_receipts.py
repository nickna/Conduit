"""Small offline fixtures for the managed image receipt verifier."""

import io
import json
import tarfile
import tempfile
import unittest
import zipfile
from pathlib import Path

import verify_receipts as verify


def tar_bytes(entries):
    data = io.BytesIO()
    with tarfile.open(fileobj=data, mode="w") as archive:
        for name, payload in entries:
            member = tarfile.TarInfo(name)
            member.size = len(payload)
            archive.addfile(member, io.BytesIO(payload))
    return data.getvalue()


def saved_image(*layers):
    raw = tar_bytes((str(i), tar_bytes(entries)) for i, entries in enumerate(layers))
    return tarfile.open(fileobj=io.BytesIO(raw))


def browser_stage():
    def response(method, path, status=200):
        return dict(method=method, path=path, status=status)

    keys = "/v1/admin/virtual-keys"
    page = response("GET", "/virtualkeys")
    token = response("POST", "/api/auth/ephemeral-master-key")
    read = response("GET", keys)
    group = response("GET", "/v1/admin/virtual-key-groups")
    replay = response("GET", keys, 401)
    return dict(
        name="before", status="passed", health=200,
        browser=dict(engine="Chromium", pageErrors=[], successfulNavigations=3, uiRenderedRealKey=True,
                     creationDialog=True, bffCredentialAcceptedOnce=True, authHeaderRemovalRejected=True),
        requests=[page, token, read] * 3 + [token, read, replay],
        adminNetwork=[response("OPTIONS", keys, 204)] + [read, group] * 3 + [read, replay],
    )


class BrowserTests(unittest.TestCase):
    def test_counts_only_real_navigations(self):
        summary = verify.verify_browser(browser_stage())
        self.assertEqual(summary, dict(stage="before", successfulNavigations=3, keyPreflights204=1,
                                       groupReads200=3, replayStatus=401))

    def test_rejects_missing_or_contradictory_observations(self):
        for name, alter in {
            "old report": lambda s: s["browser"].pop("successfulNavigations"),
            "too few visits": lambda s: s["browser"].update(successfulNavigations=2),
            "missing page": lambda s: s["requests"].pop(0),
            "missing group": lambda s: s["adminNetwork"].pop(2),
            "missing preflight": lambda s: s["adminNetwork"].pop(0),
            "failed preflight": lambda s: s["adminNetwork"][0].update(status=403),
            "wire mismatch": lambda s: s["adminNetwork"][0].update(wireStatus=500),
            "network error": lambda s: s["adminNetwork"][1].update(error="failed"),
            "replay allowed": lambda s: s["requests"][-1].update(status=200),
        }.items():
            with self.subTest(name=name):
                stage = browser_stage()
                alter(stage)
                with self.assertRaises(ValueError):
                    verify.verify_browser(stage)


class ArchiveTests(unittest.TestCase):
    def test_rejects_corrupt_cached_zip_before_use(self):
        with tempfile.NamedTemporaryFile(suffix=".zip", delete=False) as temporary:
            path = Path(temporary.name)
            self.addCleanup(path.unlink)
            with zipfile.ZipFile(temporary, "w") as archive:
                archive.writestr("file", b"test")
        data = path.read_bytes()
        artifact = dict(id=path.stem, digest=verify.sha(data), size_in_bytes=len(data))
        with verify.artifact_zip(path.parent, artifact) as checked:
            self.assertEqual(checked.read("file"), b"test")
        path.write_bytes(b"X" + data[1:])
        with self.assertRaisesRegex(ValueError, "GitHub digest"):
            verify.artifact_zip(path.parent, artifact)

    def test_binds_saved_config_and_layers_to_registry_config(self):
        layer = b"layer"
        config = json.dumps(dict(os="linux", architecture="amd64",
                                 rootfs=dict(diff_ids=[verify.sha(layer)]))).encode()
        manifest = dict(config=dict(digest=verify.sha(config), size=len(config)), layers=[{}])

        def check(contents):
            saved = b'[{"Config":"config.json","Layers":["layer.tar"]}]'
            raw = tar_bytes([("manifest.json", saved), ("config.json", config), ("layer.tar", contents)])
            with zipfile.ZipFile(io.BytesIO(), "w") as archive:
                archive.writestr("admin.tar", raw)
                verify.verify_tar(archive, "admin.tar", verify.sha(raw), manifest, "amd64", "admin")

        check(layer)
        with self.assertRaisesRegex(ValueError, "Wrong layer"):
            check(b"altered")
        manifest["config"]["digest"] = verify.sha(b"other")
        with self.assertRaisesRegex(ValueError, "configs disagree"):
            check(layer)

    def test_rejects_unrelated_or_critical_scan(self):
        finding = dict(Severity="HIGH", VulnerabilityID="test", PkgName="test", InstalledVersion="1")
        scan = dict(ArtifactName="ref", Metadata=dict(ImageID="config"),
                    Results=[dict(Class="os-pkgs", Vulnerabilities=[finding])])
        data = json.dumps(scan).encode()
        self.assertEqual(verify.verify_scan(data, "ref", "config")["high"][0]["advisory"], "test")
        with self.assertRaises(ValueError):
            verify.verify_scan(data, "other", "config")
        with self.assertRaises(ValueError):
            verify.verify_scan(data, "ref", "other")
        finding["Severity"] = "CRITICAL"
        with self.assertRaises(ValueError):
            verify.verify_scan(json.dumps(scan).encode(), "ref", "config")

    def test_apk_database_must_be_visible_in_the_final_image(self):
        packages = "\n\n".join(f"P:{k}\nV:{v}" for k, v in verify.PACKAGES.items()).encode()
        for prefix in ("lib", "usr/lib"):
            path = f"{prefix}/apk/db/installed"
            for marker in (f"{prefix}/apk/db/.wh.installed", f"{prefix}/.wh.apk",
                           f"{prefix}/apk/.wh..wh..opq", ".wh..wh..opq"):
                with self.subTest(path=path, marker=marker):
                    deletion = ("./" + marker, b"")
                    with saved_image([(path, packages)], [deletion]) as image:
                        with self.assertRaisesRegex(ValueError, "Missing Alpine"):
                            verify.apk_inventory(image, image.getnames())
                    replacement = (path, packages)
                    for entries in ([replacement, deletion], [deletion, replacement]):
                        with saved_image([(path, b"outdated")], entries) as image:
                            self.assertEqual(verify.apk_inventory(image, image.getnames()), verify.PACKAGES)


class GateTests(unittest.TestCase):
    def test_scrape_requires_runtime_without_async_profiling(self):
        record = {"role": "gateway"}
        with self.assertRaises(ValueError):
            verify.verify_scrape(record)
        for runtime, profiler in ((True, True), (False, False), (True, None), (1, 0)):
            with self.assertRaises(ValueError):
                verify.verify_scrape(dict(record, scrape=dict(runtimeEnabled=runtime, asyncProfilerEnabled=profiler)))
        verify.verify_scrape(dict(record, scrape=dict(runtimeEnabled=True, asyncProfilerEnabled=False)))

    def test_admin_tiering_checks_the_admin_entrypoint_and_configuration(self):
        launch = dict(WorkingDir="/app", Entrypoint=["dotnet", "ConduitLLM.Admin.dll"])
        raw = json.dumps(dict(runtimeOptions=dict(tfm="net11.0",
                              configProperties={"System.Runtime.TieredPGO": False}))).encode()
        with saved_image([("app/ConduitLLM.Admin.runtimeconfig.json", raw)]) as image:
            result = verify.api_tiering(image, image.getnames(), launch, "Admin")
            self.assertEqual(result, dict(tieredPGO=False, runtimeConfigSha256=verify.sha(raw)))
            with self.assertRaisesRegex(ValueError, "entrypoint"):
                verify.api_tiering(image, image.getnames(), launch, "Gateway")
            with self.assertRaisesRegex(ValueError, "default Admin"):
                verify.api_tiering(image, image.getnames(), launch, "Admin", "default")

    def test_tiering_checks_the_packaged_gateway_and_later_layers(self):
        launch = dict(WorkingDir="/app", Entrypoint=["dotnet", "ConduitLLM.Gateway.dll"])
        name = "app/ConduitLLM.Gateway.runtimeconfig.json"

        def runtime_config(properties):
            return json.dumps(dict(runtimeOptions=dict(tfm="net11.0", configProperties=properties))).encode()

        def check(properties, config=launch):
            raw = runtime_config(properties)
            with saved_image([(name, raw)]) as image:
                result = verify.api_tiering(image, image.getnames(), config, "Gateway")
                self.assertEqual(result, dict(tieredPGO=False, runtimeConfigSha256=verify.sha(raw)))

        expected = {"System.Runtime.TieredPGO": False}
        check(expected)
        with saved_image([(name, runtime_config({}))]) as image:
            result = verify.api_tiering(image, image.getnames(), launch, "Gateway", "default")
            self.assertEqual(result["tiering"], "runtime-default")
            with self.assertRaisesRegex(ValueError, "overrides"):
                verify.api_tiering(image, image.getnames(), launch | dict(Env=["COMPlus_TC_CallCountThreshold=300"]),
                                   "Gateway", "default")
        for override in (expected, {"System.Runtime.TieredCompilation.CallCountThreshold": 300}):
            with saved_image([(name, runtime_config(override))]) as image:
                with self.assertRaisesRegex(ValueError, "Expected default"):
                    verify.api_tiering(image, image.getnames(), launch, "Gateway", "default")
        for bad in ({}, {"System.Runtime.TieredPGO": "false"}, {"System.Runtime.TieredPGO": True},
                    expected | {"System.Runtime.TieredCompilation": False},
                    expected | {"System.Runtime.TieredCompilation.CallCountThreshold": 300}):
            with self.assertRaisesRegex(ValueError, "Wrong Gateway tiering"):
                check(bad)
        with self.assertRaisesRegex(ValueError, "overrides"):
            check(expected, config=launch | dict(Env=["DOTNET_TieredPGO=1"]))
        raw = runtime_config(expected)
        for marker in ("app/.wh.ConduitLLM.Gateway.runtimeconfig.json", ".wh.app",
                       "app/.wh..wh..opq", ".wh..wh..opq"):
            with self.subTest(marker=marker):
                deletion = (marker, b"")
                with saved_image([(name, raw)], [deletion]) as image:
                    with self.assertRaisesRegex(ValueError, "Missing Gateway"):
                        verify.api_tiering(image, image.getnames(), launch, "Gateway")
                replacement = (name, raw)
                for entries in ([replacement, deletion], [deletion, replacement]):
                    with saved_image([(name, runtime_config({}))], entries) as image:
                        result = verify.api_tiering(image, image.getnames(), launch, "Gateway")
                        self.assertEqual(result["runtimeConfigSha256"], verify.sha(raw))

    def test_rotation_binds_calls_to_each_credential(self):
        original = "8e5d41463dabd99b9b0f30c09e26911987de82e48458e3e39a17f2880f3980d3"
        rotated = "91cfb64ba58b05cfcc4eb30174f4417fdc8185262081d33ee6899939b8743bd8"
        stats = dict(completed=9, streamed=4, rejectedCredentials=0,
                     observedCredentialHashes={original: 8, rotated: 5})
        verify.verify_provider(stats)
        for change in (dict(observedCredentialHashes={original: 9, rotated: 4}),
                       dict(completed=10, streamed=3), dict(rejectedCredentials=1),
                       dict(rejectedCredentials=False)):
            with self.assertRaisesRegex(ValueError, "provider calls"):
                verify.verify_provider(stats | change)

    def test_requires_successful_final_ci(self):
        meta = dict(path=".github/workflows/ci.yml", event="workflow_dispatch",
                    status="in_progress", conclusion=None)
        with self.assertRaisesRegex(ValueError, "CI has not succeeded"):
            verify.verify_ci(meta, [])
        meta.update(status="completed", conclusion="failure")
        with self.assertRaisesRegex(ValueError, "CI has not succeeded"):
            verify.verify_ci(meta, [])

    def checkpoint(self):
        return dict(
            migrations=["migration"], postgresVersion="17.1",
            logs=dict(count=12, cost="0.0048", wrongUsageOrStatus=0),
            ledger=dict(debit="0.0048", duplicateKeys=0),
            group=dict(spent="0.0048", credits="100", balance="99.9952"),
            providerCiphertext=dict(protected=True), dataProtection=dict(keyCount=1),
            reservations=dict(active=0, started=0, indeterminate=0, settledTombstones=12,
                              reservedSpend="0", pendingSpend="0.00000000", pendingUnits="0",
                              pendingWindowUnits="0", windows=[dict(value="0")]),
        )

    def test_rejects_changed_ledger(self):
        checkpoint = self.checkpoint()
        verify.verify_checkpoint(checkpoint, checkpoint, 12)
        checkpoint["ledger"]["debit"] = "0.0047"
        with self.assertRaisesRegex(ValueError, "Spend"):
            verify.verify_checkpoint(checkpoint, checkpoint, 12)

    def test_upgrade_requires_exact_forward_history_and_candidate_image(self):
        schema = verify.SCHEMA
        upgrade = dict(previousRevision=schema["previousRevision"], previousMigratorSha256="a" * 64,
                       upgradeImage="candidate", previous=schema["previous"],
                       upgraded=schema["previous"] + schema["upgrade"])
        verify.verify_upgrade(upgrade, "candidate")
        for change in (dict(previous=upgrade["upgraded"]), dict(upgraded=upgrade["previous"]),
                       dict(upgraded=list(reversed(upgrade["upgraded"]))), dict(upgradeImage="fallback"),
                       dict(previousRevision="other"), dict(previousMigratorSha256="missing")):
            with self.assertRaisesRegex(ValueError, "schema upgrade"):
                verify.verify_upgrade(upgrade | change, "candidate")

    def test_every_batch_table_must_be_empty(self):
        rows = dict.fromkeys(verify.SCHEMA["emptyTables"], 0)
        verify.verify_empty_batches(dict(batchRows=rows))
        for invalid in ({}, rows | {"BatchJobs": 1}, rows | {"BatchItems": False}):
            with self.assertRaisesRegex(ValueError, "batch state"):
                verify.verify_empty_batches(dict(batchRows=invalid))

    def test_same_framework_publishers_must_match_each_revision_and_running_image(self):
        before = dict(images=dict(admin=dict(id="old")))
        candidate = dict(images=dict(admin=dict(id="new")))
        first = dict(targetFramework="net11.0", revision=verify.SCHEMA["fallbackRevision"],
                     publisherImage="old", sha256="a" * 64, queuedWhileApplicationHostsStopped=True)
        second = first | dict(revision="review", publisherImage="new", sha256="b" * 64)
        verify.verify_publishers([first, second], "review", before, candidate, True)
        for change in (dict(revision=first["revision"]), dict(publisherImage="old"),
                       dict(targetFramework="net10.0"), dict(sha256=""), dict(queuedWhileApplicationHostsStopped=False)):
            with self.assertRaises(ValueError):
                verify.verify_publishers([first, second | change], "review", before, candidate, True)

    def test_rejects_outstanding_normal_reservations_or_pending_spend(self):
        end = self.checkpoint()
        for field, value in dict(active=1, started=1, indeterminate=1, reservedSpend="0.00000001",
                                 pendingSpend="1", pendingUnits="1", pendingWindowUnits="1",
                                 windows=[dict(value="0"), dict(value="1")]).items():
            with self.subTest(field=field):
                checkpoint = self.checkpoint()
                checkpoint["reservations"][field] = value
                with self.assertRaisesRegex(ValueError, "normal"):
                    verify.verify_checkpoint(checkpoint, end, 12)
        missing = self.checkpoint()
        del missing["reservations"]
        with self.assertRaises(KeyError):
            verify.verify_checkpoint(missing, end, 12)
        for field in ("active", "reservedSpend", "pendingUnits"):
            with self.subTest(field=field):
                checkpoint = self.checkpoint()
                checkpoint["reservations"][field] = False
                with self.assertRaisesRegex(ValueError, "normal"):
                    verify.verify_checkpoint(checkpoint, end, 12)


if __name__ == "__main__":
    unittest.main()
