"""Explicit deployment probe. Use a funded test key and isolated routes."""

import asyncio
import base64
import logging
import math
import os
import sys
from datetime import datetime, timezone
from urllib.parse import urlsplit

from openai import AsyncOpenAI, BadRequestError, DefaultAsyncHttpxClient


def required(name):
    value = os.environ["CONDUIT_SMOKE_" + name].strip()
    if not value:
        raise ValueError
    return value


def check(valid):
    if not valid:
        raise ValueError


def passed(valid):
    check(valid)
    print(datetime.now(timezone.utc).isoformat(), "python", step, "PASS", flush=True)


async def probe():
    global step
    base_url = required("BASE_URL")
    url = urlsplit(base_url)
    local = url.hostname in ("localhost", "127.0.0.1", "::1")
    check(url.scheme == "https" or (local and url.scheme == "http"))
    check(url.hostname and not (url.username or url.password or url.query or url.fragment)
          and url.path.rstrip("/").endswith("/v1"))
    aliases = [required(name + "_MODEL") for name in ("CHAT", "EMBEDDING", "IMAGE", "IMAGE_STREAM", "SPEECH")]
    chat, embedding, image, image_stream, speech = aliases
    async with AsyncOpenAI(
        base_url=base_url, api_key=required("API_KEY"), max_retries=0, timeout=120,
        http_client=DefaultAsyncHttpxClient(follow_redirects=False),
    ) as client:
        step = "models.list"
        models = await client.models.list()
        passed(models.object == "list" and set(aliases) <= {model.id for model in models.data})

        step = "models.retrieve"
        model = await client.models.retrieve(chat)
        passed(model.id == chat and model.object == "model" and isinstance(model.created, int) and model.owned_by)

        request = dict(model=chat, messages=[{"role": "user", "content": "Reply with just OK."}], max_completion_tokens=64)
        step = "chat.fingerprint-400"
        try:
            await client.chat.completions.create(**request, extra_body={"system_fingerprint": "probe"})
        except BadRequestError as error:
            passed(error.status_code == 400 and error.type == "invalid_request_error"
                   and error.code == "unsupported_parameter" and error.param == "system_fingerprint")
        else:
            raise ValueError

        step = "chat.create"
        result = await client.chat.completions.create(**request)
        choice = result.choices[0]
        passed(result.object == "chat.completion" and choice.message.content.strip() and choice.finish_reason)

        step = "chat.stream"
        text, finished = "", False
        async with await client.chat.completions.create(**request, stream=True) as chunks:
            async for chunk in chunks:
                check(chunk.object == "chat.completion.chunk")
                for item in chunk.choices:
                    text += item.delta.content or ""
                    finished |= bool(item.finish_reason)
        passed(text.strip() and finished)

        step = "embeddings"
        vectors = await client.embeddings.create(model=embedding, input="Python beta probe")
        vector = vectors.data[0].embedding
        passed(vectors.object == "list" and isinstance(vector, list) and vector and all(map(math.isfinite, vector)))

        step = "images"
        prompt = "A small blue square"
        images = await client.images.generate(model=image, prompt=prompt, response_format="b64_json")
        passed(len(images.data) == 1 and base64.b64decode(images.data[0].b64_json, validate=True))

        step = "images.stream"
        completed = False
        async with await client.images.generate(model=image_stream, prompt=prompt, stream=True, partial_images=1) as events:
            async for event in events:
                check(not completed and base64.b64decode(event.b64_json, validate=True))
                completed = event.type == "image_generation.completed"
                check(completed or event.type == "image_generation.partial_image")
        passed(completed)

        step = "speech"
        audio = await client.audio.speech.create(model=speech, input="Hello", voice="alloy", response_format="mp3")
        passed(audio.response.headers["content-type"].split(";")[0] == "audio/mpeg" and await audio.aread())


if __name__ == "__main__":
    # Exception messages and SDK debug logs can contain upstream content.
    logging.disable(logging.CRITICAL)
    step = "configuration"
    try:
        asyncio.run(asyncio.wait_for(probe(), timeout=300))
    except Exception as error:
        status = getattr(error, "status_code", None)
        reason = f"HTTP {status}" if isinstance(status, int) else "client or contract"
        print(datetime.now(timezone.utc).isoformat(), "python", step, "FAIL", reason, file=sys.stderr)
        sys.exit(1)
