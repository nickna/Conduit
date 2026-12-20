"""Run inside the worker image with the source directory mounted. No GPU needed."""
import asyncio
import os
import secrets
import unittest
from datetime import datetime, timezone
from pathlib import Path
from tempfile import TemporaryDirectory
from threading import Event
from types import SimpleNamespace
from unittest.mock import Mock, patch

os.environ.setdefault("MEDIA_MODEL_KEY", secrets.token_hex(32))
import server


class WorkerTests(unittest.TestCase):
    def setUp(self):
        directory = TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.folder = Path(directory.name)
        self.enterContext(patch.object(server, "Path", lambda _, name: self.folder / name))
        self.pipe = Mock()
        self.enterContext(patch.object(server, "pipeline", return_value=self.pipe))
        self.addCleanup(server.jobs.clear)
        self.addCleanup(server.files.clear)
        self.image = Mock()
        self.image.resize.return_value.save.side_effect = lambda path: path.write_bytes(b"image")
        self.result = SimpleNamespace(nsfw_content_detected=[False], images=[self.image])

    def test_failed_second_output_removes_first_file(self):
        self.pipe.side_effect = [self.result, SimpleNamespace(nsfw_content_detected=[True])]
        with self.assertRaisesRegex(ValueError, "safety checker"):
            server.generate("image", server.Inputs(prompt="test", num_outputs=2), Event())
        self.assertEqual(list(self.folder.iterdir()), [])

    def test_video_encoder_failure_removes_partial_file(self):
        self.pipe.return_value = SimpleNamespace(frames=[[self.image]])

        def fail(path, **kwargs):
            Path(path).write_bytes(b"partial")
            raise OSError("encoder")

        with patch.object(server, "get_writer", side_effect=fail), self.assertRaisesRegex(OSError, "encoder"):
            server.generate("video", server.Inputs(prompt="test", seed=42), Event())
        self.assertEqual(self.pipe.call_args.kwargs["generator"].initial_seed(), 42)
        self.pipe.maybe_free_model_hooks.assert_called_once_with()
        self.assertEqual(list(self.folder.iterdir()), [])

    def test_completed_prediction_preserves_creation_time_seed_and_result_until_expiry(self):
        self.pipe.return_value = self.result
        request = server.Prediction(input=server.Inputs(prompt="test", seed=0))
        start = datetime.now(timezone.utc)
        prediction = asyncio.run(server.predict("image", request))
        job = server.jobs[prediction["id"]]
        path, = job.future.result(timeout=5)
        response = asyncio.run(server.status(prediction["id"]))
        self.assertEqual(response["status"], "succeeded")
        self.assertEqual(response["created_at"], prediction["created_at"])
        self.assertGreaterEqual(datetime.fromisoformat(response["created_at"]), start)
        self.assertEqual(self.pipe.call_args.kwargs["generator"].initial_seed(), 0)
        self.assertTrue(path.is_file())
        job.started -= 1801
        server.expire()
        self.assertFalse(path.exists())
        self.assertFalse(server.files)

    def test_active_cancellation_is_confirmed_only_after_worker_stops(self):
        started, resume = Event(), Event()

        def render(prompt, **kwargs):
            started.set()
            resume.wait(timeout=5)
            kwargs["callback_on_step_end"](self.pipe, 0, 0, {})
            return self.result

        self.pipe.side_effect = render
        request = server.Prediction(input=server.Inputs(prompt="test"))
        job_id = asyncio.run(server.predict("image", request))["id"]
        try:
            self.assertTrue(started.wait(timeout=5))
            self.assertEqual(asyncio.run(server.cancel(job_id))["status"], "processing")
        finally:
            resume.set()
        server.jobs[job_id].future.result(timeout=5)
        self.assertEqual(asyncio.run(server.status(job_id))["status"], "canceled")
        self.pipe.maybe_free_model_hooks.assert_called_once_with()
        self.assertEqual(list(self.folder.iterdir()), [])
