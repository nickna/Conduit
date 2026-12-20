# Local inference and media storage

Run `./scripts/dev.ps1 -NoWatch` from the repository root. The optional
development profiles below use Docker networking. Only the S3 endpoint is
published to the host, on loopback port 19000. Model servers load local
weights and have no published ports.

## Configuration

Set `COMPOSE_PROFILES=local-storage,local-model,local-media-models` in the
ignored `.env` to enable all three services. Omit profiles you don't use.
Generate an independent random value for each key. In PowerShell 7.3+,
`[Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))`
produces one such value. Keep keys out of source control.

| Profile | Settings in `.env` |
| --- | --- |
| `local-storage` | Set `CONDUIT_MEDIA_STORAGE_TYPE=S3`, `CONDUIT_S3_ENDPOINT=http://local-storage:9000`, `CONDUIT_S3_PRESIGN_ENDPOINT=http://127.0.0.1:19000`, `CONDUIT_S3_REGION=us-east-1` and `CONDUIT_S3_BUCKET_NAME`. Set fresh local `CONDUIT_S3_ACCESS_KEY` and `CONDUIT_S3_SECRET_KEY`. Leave `CONDUIT_S3_PUBLIC_BASE_URL` empty. |
| `local-model` | Set `CONDUIT_LOCAL_MODEL_PATH` to the absolute path of a chat GGUF file and set `CONDUIT_LOCAL_MODEL_KEY`. |
| `local-media-models` | Set `CONDUIT_LOCAL_MODELS_DIR` to the directory containing the `image` and `video` folders below. Set `CONDUIT_LOCAL_MEDIA_KEY`. Requires an NVIDIA GPU accessible to Docker. |

The storage profile uses a persistent volume. If the database already
references media, restore the corresponding bucket contents before using it.
Keep cleanup in dry-run mode until you have confirmed the correct bucket.
`-Down` preserves volumes. `-Clean` removes local database and media volumes.

## Weights

The tested configuration uses [Qwen2.5 1.5B Instruct](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF)
in Q4_K_M format for CPU chat. For the GPU worker, keep the original Diffusers
subdirectories, tokenizer files, scheduler and model configuration files.
Use only safetensors weights. The worker runs offline.

| Subdirectory | Model | Revision | Weights |
| --- | --- | --- | --- |
| `image` | [Stable Diffusion 1.5](https://huggingface.co/stable-diffusion-v1-5/stable-diffusion-v1-5) | `451f4fe16113bff5a5d2269ed5ad43b0592e9a14` | FP16 variants, including the safety checker |
| `video` | [CogVideoX 2B](https://huggingface.co/zai-org/CogVideoX-2b) | `1137dacfc2c9c012bed6a0793f4ecf2ca8e7ba01` | Default safetensors, including the sharded text encoder |

## Routes

Add providers, keys, model identifiers and mappings in WebAdmin. Use the
local base URLs for both the provider and its key. The media worker implements
the prediction endpoints used by the Replicate client. All requests go to
the local worker. Keep enabled routes associated with active prices.

| Alias | Provider type and URL | Provider model ID | Capability | Local metering example |
| --- | --- | --- | --- | --- |
| `local-chat` | OpenAI Compatible, `http://local-model:8080/v1` | `local-chat` | Chat and streaming | 1 test credit per million input or output tokens |
| `local-image` | Replicate, `http://local-media-models:8000/v1` | `local/image` | Image generation | 0.01 test credit per image |
| `local-video` | Replicate, `http://local-media-models:8000/v1` | `local/video` | Video generation | 0.01 test credit per second |

Use `CONDUIT_LOCAL_MODEL_KEY` for chat and `CONDUIT_LOCAL_MEDIA_KEY` for the
media provider. Client requests to the Gateway still use a Conduit virtual
key. Test prices exercise local accounting and do not represent vendor fees.

The worker queues one generation at a time. It generates images at 512×512
and video at 720×480 with 49 source frames, then resizes and resamples for
the requested output. The first request loads weights into memory.
An optional integer `seed` initializes one generator per request. A running job
checks for cancellation between inference steps and during video encoding.
Wait for the prediction status to become `canceled` to confirm it stopped.

To run the worker regression tests without a GPU, mount this directory in
the built worker image and run `python -m unittest test_server` from it.
