"""Local GPU worker for Conduit's Replicate client. No external provider calls."""
import logging
import os
import secrets
import time
from concurrent.futures import CancelledError, Future, ThreadPoolExecutor
from dataclasses import dataclass
from datetime import datetime, timezone
from pathlib import Path
from threading import Event

import torch
from diffusers import CogVideoXDPMScheduler, CogVideoXPipeline, StableDiffusionPipeline
from imageio.v2 import get_writer
import numpy as np
from fastapi import Depends, FastAPI, Header, HTTPException
from fastapi.responses import FileResponse
from pydantic import BaseModel, Field


app = FastAPI(docs_url=None, redoc_url=None, openapi_url=None)
key = os.environ["MEDIA_MODEL_KEY"]
if len(key) < 32:
    raise RuntimeError("Set a private MEDIA_MODEL_KEY before starting local inference")
worker = ThreadPoolExecutor(max_workers=1)
jobs = {}
files = {}
pipelines = {}


class Inputs(BaseModel):
    prompt: str = Field(min_length=1, max_length=4096)
    num_outputs: int = Field(default=1, ge=1, le=4)
    width: int | None = Field(default=None, ge=128, le=2048)
    height: int | None = Field(default=None, ge=128, le=2048)
    duration: int = Field(default=5, ge=1, le=10)
    fps: int = Field(default=8, ge=1, le=60)
    seed: int | None = Field(default=None, ge=-(2**63), le=2**64 - 1)


class Prediction(BaseModel):
    input: Inputs


@dataclass
class Job:
    future: Future
    stop: Event
    started: float
    created_at: str


def authorize(authorization: str = Header(default="")):
    if not secrets.compare_digest(authorization, "Token " + key):
        raise HTTPException(401, "Invalid model credential")


@app.get("/health")
def health():
    if not torch.cuda.is_available() or not all(
        Path("/models", name, "model_index.json").is_file() for name in ("image", "video")
    ):
        raise HTTPException(503, "Missing GPU or model files")
    return {"status": "ready"}


@app.get("/v1/account", dependencies=[Depends(authorize)])
async def account():
    return {"username": "local", "type": "user"}


def pipeline(kind):
    if kind not in pipelines:
        # Offload inactive components so both models fit on one workstation GPU.
        if kind == "image":
            pipe = StableDiffusionPipeline.from_pretrained(
                "/models/image", variant="fp16", torch_dtype=torch.float16,
                use_safetensors=True, local_files_only=True,
            )
        else:
            pipe = CogVideoXPipeline.from_pretrained(
                "/models/video", torch_dtype=torch.float16,
                use_safetensors=True, local_files_only=True,
            )
            pipe.scheduler = CogVideoXDPMScheduler.from_config(
                pipe.scheduler.config, timestep_spacing="trailing"
            )
            pipe.vae.enable_tiling()
            pipe.vae.enable_slicing()
        pipe.enable_model_cpu_offload()
        pipe.set_progress_bar_config(disable=True)
        pipelines[kind] = pipe
    return pipelines[kind]


@torch.inference_mode()
def generate(kind, options, stop):
    def check_cancelled():
        if stop.is_set():
            raise CancelledError()

    def after_step(pipe, step, timestep, state):
        check_cancelled()
        return state

    check_cancelled()
    pipe = pipeline(kind)
    # Advance one generator across the batch so outputs are distinct but reproducible.
    generator = None if options.seed is None else torch.Generator().manual_seed(options.seed)
    outputs = []
    try:
        for _ in range(options.num_outputs):
            check_cancelled()
            path = Path("/tmp", secrets.token_hex(24) + (".png" if kind == "image" else ".mp4"))
            outputs.append(path)  # Include partial files if encoding fails.
            if kind == "image":
                result = pipe(options.prompt, num_inference_steps=24, width=512, height=512,
                              generator=generator, callback_on_step_end=after_step)
                if result.nsfw_content_detected and result.nsfw_content_detected[0]:
                    raise ValueError("Image rejected by safety checker")
                result.images[0].resize((options.width or 512, options.height or 512)).save(path)
            else:
                frames = pipe(options.prompt, num_frames=49, num_inference_steps=24,
                              guidance_scale=6.0, use_dynamic_cfg=True, generator=generator,
                              callback_on_step_end=after_step).frames[0]
                # Stream resampled frames into FFmpeg without allocating the full output.
                count = options.duration * options.fps
                with get_writer(str(path), fps=options.fps, macro_block_size=2) as writer:
                    for i in range(count):
                        check_cancelled()
                        frame = frames[i * len(frames) // count]
                        writer.append_data(np.asarray(frame.resize(
                            (options.width or 720, options.height or 480))))
        check_cancelled()
        return outputs
    except Exception:
        for path in outputs:
            try:
                path.unlink(missing_ok=True)
            except OSError:
                logging.exception("Could not remove incomplete output")
        # Raising in a step callback bypasses the normal Diffusers offload path.
        try:
            pipe.maybe_free_model_hooks()
        except Exception:
            logging.exception("Failed to restore model offload hooks")
        raise


def run_job(kind, options, stop):
    # Avoid retaining pipeline tracebacks (and their GPU tensors) in completed futures.
    try:
        return generate(kind, options, stop)
    except CancelledError:
        return None
    except Exception:
        logging.exception("Local inference failed")
        return []


def expire():
    for job_id, job in list(jobs.items()):
        future = job.future
        if future.done() and time.monotonic() - job.started > 1800:
            del jobs[job_id]
            if not future.cancelled() and not future.exception():
                for path in future.result() or []:
                    files.pop(path.name, None)
                    path.unlink(missing_ok=True)


@app.post("/v1/models/local/{model}/predictions", dependencies=[Depends(authorize)])
async def predict(model: str, request: Prediction):
    if model not in ("image", "video"):
        raise HTTPException(404, "Unknown model")
    expire()
    if sum(not job.future.done() for job in jobs.values()) >= 4:
        raise HTTPException(429, "Local GPU queue is full")
    job_id = secrets.token_hex(16)
    created_at = datetime.now(timezone.utc).isoformat()
    stop = Event()
    jobs[job_id] = Job(worker.submit(run_job, model, request.input, stop), stop,
                       time.monotonic(), created_at)
    return {"id": job_id, "created_at": created_at, "status": "starting"}


@app.get("/v1/predictions/{job_id}", dependencies=[Depends(authorize)])
async def status(job_id: str):
    expire()
    if job_id not in jobs:
        raise HTTPException(404, "Unknown prediction")
    job = jobs[job_id]
    future = job.future
    response = {"id": job_id, "created_at": job.created_at}
    if not future.done():
        return {**response, "status": "processing"}
    paths = None if future.cancelled() else future.result()
    if paths is None:
        return {**response, "status": "canceled"}
    if not paths:
        return {**response, "status": "failed", "error": "Local inference failed"}
    files.update({path.name: path for path in paths})
    return {**response, "status": "succeeded", "output": [
        f"http://local-media-models:8000/output/{path.name}" for path in paths
    ]}


@app.post("/v1/predictions/{job_id}/cancel", dependencies=[Depends(authorize)])
async def cancel(job_id: str):
    if job_id not in jobs:
        raise HTTPException(404, "Unknown prediction")
    job = jobs[job_id]
    job.stop.set()
    job.future.cancel()  # Stops queued work. Active work checks the signal at each step.
    return await status(job_id)


@app.get("/output/{name}")
async def output(name: str):
    # The gateway downloads generated assets without a provider authorization header.
    expire()
    if name not in files:
        raise HTTPException(404, "Unknown output")
    return FileResponse(files[name])
