"""Local GPU worker for Conduit's Replicate client. No external provider calls."""
import logging
import os
import secrets
import time
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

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


class Prediction(BaseModel):
    input: Inputs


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
def generate(kind, options):
    pipe = pipeline(kind)
    outputs = []
    for _ in range(options.num_outputs):
        path = Path("/tmp", secrets.token_hex(24) + (".png" if kind == "image" else ".mp4"))
        if kind == "image":
            result = pipe(options.prompt, num_inference_steps=24, width=512, height=512)
            if result.nsfw_content_detected and result.nsfw_content_detected[0]:
                raise ValueError("Image rejected by safety checker")
            result.images[0].resize((options.width or 512, options.height or 512)).save(path)
        else:
            frames = pipe(options.prompt, num_frames=49, num_inference_steps=24,
                          guidance_scale=6.0, use_dynamic_cfg=True).frames[0]
            # CogVideoX generates 49 frames at 720x480. Render the requested playback rate.
            count = options.duration * options.fps
            # Feed frames to FFmpeg incrementally, even for high requested output rates.
            with get_writer(str(path), fps=options.fps, macro_block_size=2) as writer:
                for i in range(count):
                    frame = frames[i * len(frames) // count]
                    writer.append_data(np.asarray(frame.resize(
                        (options.width or 720, options.height or 480))))
        outputs.append(path)
    return outputs


def expire():
    for job_id, (future, started) in list(jobs.items()):
        if future.done() and time.monotonic() - started > 1800:
            del jobs[job_id]
            if not future.cancelled() and not future.exception():
                for path in future.result():
                    files.pop(path.name, None)
                    path.unlink(missing_ok=True)


@app.post("/v1/models/local/{model}/predictions", dependencies=[Depends(authorize)])
async def predict(model: str, request: Prediction):
    if model not in ("image", "video"):
        raise HTTPException(404, "Unknown model")
    expire()
    if sum(not future.done() for future, _ in jobs.values()) >= 4:
        raise HTTPException(429, "Local GPU queue is full")
    job_id = secrets.token_hex(16)
    jobs[job_id] = worker.submit(generate, model, request.input), time.monotonic()
    return {"id": job_id, "status": "starting"}


@app.get("/v1/predictions/{job_id}", dependencies=[Depends(authorize)])
async def status(job_id: str):
    expire()
    if job_id not in jobs:
        raise HTTPException(404, "Unknown prediction")
    future, _ = jobs[job_id]
    if future.cancelled():
        return {"id": job_id, "status": "canceled"}
    if not future.done():
        return {"id": job_id, "status": "processing"}
    try:
        paths = future.result()
    except Exception:
        logging.exception("Local inference failed")
        return {"id": job_id, "status": "failed", "error": "Local inference failed"}
    files.update({path.name: path for path in paths})
    return {"id": job_id, "status": "succeeded", "output": [
        f"http://local-media-models:8000/output/{path.name}" for path in paths
    ]}


@app.post("/v1/predictions/{job_id}/cancel", dependencies=[Depends(authorize)])
async def cancel(job_id: str):
    if job_id not in jobs:
        raise HTTPException(404, "Unknown prediction")
    jobs[job_id][0].cancel()
    return await status(job_id)


@app.get("/output/{name}")
async def output(name: str):
    # The gateway downloads generated assets without a provider authorization header.
    expire()
    if name not in files:
        raise HTTPException(404, "Unknown output")
    return FileResponse(files[name])
