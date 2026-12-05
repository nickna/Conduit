"""Small offline fixtures for the managed image receipt verifier."""

import io
import json
import tarfile
import tempfile
import unittest
import zipfile
from pathlib import Path

import verify_receipts as verify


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
            raw = io.BytesIO()
            with tarfile.open(fileobj=raw, mode="w") as image:
                saved = b'[{"Config":"config.json","Layers":["layer.tar"]}]'
                for name, data in [("manifest.json", saved), ("config.json", config), ("layer.tar", contents)]:
                    info = tarfile.TarInfo(name)
                    info.size = len(data)
                    image.addfile(info, io.BytesIO(data))
            with zipfile.ZipFile(io.BytesIO(), "w") as archive:
                archive.writestr("admin.tar", raw.getvalue())
                verify.verify_tar(archive, "admin.tar", verify.sha(raw.getvalue()), manifest, "amd64", "admin")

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


class GateTests(unittest.TestCase):
    def test_tiering_checks_the_packaged_gateway_and_later_layers(self):
        launch = dict(WorkingDir="/app", Entrypoint=["dotnet", "ConduitLLM.Gateway.dll"])
        name = "app/ConduitLLM.Gateway.runtimeconfig.json"

        def layer(path, data):
            raw = io.BytesIO()
            with tarfile.open(fileobj=raw, mode="w") as image:
                member = tarfile.TarInfo(path)
                member.size = len(data)
                image.addfile(member, io.BytesIO(data))
            return raw.getvalue()

        def check(properties, extra=(), config=launch):
            raw = json.dumps(dict(runtimeOptions=dict(tfm="net11.0", configProperties=properties))).encode()
            data = io.BytesIO()
            with tarfile.open(fileobj=data, mode="w") as image:
                for index, payload in enumerate([layer(name, raw), *extra]):
                    member = tarfile.TarInfo(str(index))
                    member.size = len(payload)
                    image.addfile(member, io.BytesIO(payload))
            data.seek(0)
            with tarfile.open(fileobj=data) as image:
                result = verify.gateway_tiering(image, image.getnames(), config)
                self.assertEqual(result, dict(tieredPGO=False, runtimeConfigSha256=verify.sha(raw)))

        expected = {"System.Runtime.TieredPGO": False}
        check(expected)
        for bad in ({}, {"System.Runtime.TieredPGO": "false"}, {"System.Runtime.TieredPGO": True},
                    expected | {"System.Runtime.TieredCompilation": False}):
            with self.assertRaisesRegex(ValueError, "Wrong Gateway tiering"):
                check(bad)
        with self.assertRaisesRegex(ValueError, "overrides"):
            check(expected, config=launch | dict(Env=["DOTNET_TieredPGO=1"]))
        with self.assertRaisesRegex(ValueError, "Missing Gateway"):
            check(expected, [layer("app/.wh..wh..opq", b"")])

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

    def test_rejects_changed_ledger(self):
        checkpoint = dict(
            migrations=["migration"], postgresVersion="17.1",
            logs=dict(count=12, cost="0.0048", wrongUsageOrStatus=0),
            ledger=dict(debit="0.0048", duplicateKeys=0),
            group=dict(spent="0.0048", credits="100", balance="99.9952"),
            providerCiphertext=dict(protected=True), dataProtection=dict(keyCount=1),
        )
        verify.verify_checkpoint(checkpoint, checkpoint, 12)
        checkpoint["ledger"]["debit"] = "0.0047"
        with self.assertRaisesRegex(ValueError, "Spend"):
            verify.verify_checkpoint(checkpoint, checkpoint, 12)


if __name__ == "__main__":
    unittest.main()
