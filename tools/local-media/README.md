# Local inference and media storage

The [development Compose file](../../docker-compose.dev.yml) has three
optional profiles. Pick only the services you need. **Keep the stack private.**
WebAdmin [bypasses sign-in](../../docs/configuration.md#webadmin-sign-in)
in development. Neither model server publishes a host port.

## Configure the profiles

Follow the [Docker prerequisites](../../scripts/README.md#start-a-local-stack).
From the repository root in PowerShell 7, run `./scripts/dev.ps1 -InitOnly`
to create a missing `.env`. Edit that ignored file using
[.env.example](../../.env.example) as a reference. For example, set
`COMPOSE_PROFILES=local-storage,local-media-models` for local image and video
generation with persistent storage.

| Profile | Required setup |
| --- | --- |
| `local-storage` | Set the [MinIO settings](#local-storage) and supply fresh `CONDUIT_S3_ACCESS_KEY` and `CONDUIT_S3_SECRET_KEY` values. |
| `local-model` | Set `CONDUIT_LOCAL_MODEL_PATH` to the absolute path of an existing chat GGUF file. Set `CONDUIT_LOCAL_MODEL_KEY` for llama.cpp. |
| `local-media-models` | Give Docker access to an NVIDIA GPU. Set `CONDUIT_LOCAL_MODELS_DIR` to the [weights directory](#model-weights) and `CONDUIT_LOCAL_MEDIA_KEY` to a private random value of at least 32 characters. |

Use independent local credentials. Keep them out of commits and logs.
Once the files and settings are ready, run `./scripts/dev.ps1 -NoWatch`.
Check `./scripts/dev.ps1 -Status` and use `./scripts/dev.ps1 -Logs -LogService local-media-models`
to investigate worker startup.

### Local storage

MinIO uses the S3 access and secret keys as root credentials. Set these
additional values in `.env`. Choose a dedicated bucket for test media.

```dotenv
CONDUIT_MEDIA_STORAGE_TYPE=S3
CONDUIT_S3_ENDPOINT=http://local-storage:9000
CONDUIT_S3_PRESIGN_ENDPOINT=http://127.0.0.1:19000
CONDUIT_S3_REGION=us-east-1
CONDUIT_S3_BUCKET_NAME=conduit-media
CONDUIT_S3_PUBLIC_BASE_URL=
```

The APIs reach MinIO by service name. The [presigned URLs](../../Tests/ConduitLLM.Tests/Core/Services/S3MediaStorageServiceTests.UrlGeneration.cs)
use the loopback address so a browser on the Docker host can fetch media.
Keep signed URLs private. If PostgreSQL already references media, restore the
matching bucket contents before use. Start [cleanup](../../docs/operations/deployment/media-cleanup-configuration.md)
in dry-run mode. `-Down` preserves volumes. **`-Clean` deletes database and
media volumes.**

### Model weights

The CPU chat example uses [Qwen2.5 1.5B Instruct](https://huggingface.co/Qwen/Qwen2.5-1.5B-Instruct-GGUF)
in Q4_K_M format. For GPU inference, prepare **both** directories below
under `CONDUIT_LOCAL_MODELS_DIR`. Preserve each Diffusers directory tree,
tokenizer, scheduler, configuration and safetensors files. Compose mounts
the directories read-only. The [worker](server.py) loads models offline.

| Directory | Model and weights | Tested revision |
| --- | --- | --- |
| `image/` | [Stable Diffusion 1.5](https://huggingface.co/stable-diffusion-v1-5/stable-diffusion-v1-5), FP16 variants including the safety checker | `451f4fe16113bff5a5d2269ed5ad43b0592e9a14` |
| `video/` | [CogVideoX 2B](https://huggingface.co/zai-org/CogVideoX-2b), default weights including the sharded text encoder | `1137dacfc2c9c012bed6a0793f4ecf2ca8e7ba01` |

`/health` returns 503 if CUDA or either `model_index.json` is missing.
The first request of each type loads the corresponding pipeline. Check the
worker logs for missing weights if generation fails after a healthy start.

## Route requests through Gateway

In [WebAdmin](../../docs/configuration.md#configure-your-first-chat-route),
set the provider endpoint explicitly. Use `CONDUIT_LOCAL_MODEL_KEY` for
OpenAI Compatible and `CONDUIT_LOCAL_MEDIA_KEY` for Replicate. Check that
any credential URL overrides also point to the local service. Associate the
provider model ID with the appropriate model and capability, set an active
price and map the alias to the local provider instance.

| Example alias | Provider and endpoint | Provider model ID | Example test price |
| --- | --- | --- | --- |
| `local-chat` | OpenAI Compatible at `http://local-model:8080/v1` | `local-chat` | 1 credit per million input or output tokens |
| `local-image` | Replicate at `http://local-media-models:8000/v1` | `local/image` | 0.01 credits per image |
| `local-video` | Replicate at `http://local-media-models:8000/v1` | `local/video` | 0.01 credits per second |

Use a funded test group's virtual key with Gateway. Verify the selected
provider in Request Logs. These example prices exercise [Conduit billing](../../docs/concepts.md#how-spend-works).
The [Replicate client](../../Shared/ConduitLLM.Providers/Providers/Replicate/ReplicateClient.Predictions.cs)
uses the local worker's prediction endpoints for both media types.

## Worker behavior and tests

- The worker runs one job at a time. Four unfinished jobs, including the
  running job, fill the queue. Another submission returns HTTP 429.
- Images start at 512×512. Video uses 49 source frames and defaults to
  720×480 output. The worker resizes and resamples for the requested output.
  An optional integer `seed` initializes one generator per request.
- Running jobs check for cancellation between inference steps and during
  video encoding. Wait for `canceled` to confirm the work stopped.
- Worker output links require no authorization header. Keep them inside
  Docker. Gateway [downloads and stores](../../Shared/ConduitLLM.Core/Services/Strategies/UrlMediaProcessor.cs)
  the files. The worker can remove completed jobs and files once 30 minutes
  have elapsed since submission.

To check [Gateway downloads](../../Tests/ConduitLLM.Tests/Core/Services/UrlMediaProcessorTests.cs)
and browser URL signing without Docker or model weights, run the focused
.NET tests from the repository root.

```powershell
./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~UrlMediaProcessorTests|FullyQualifiedName~GenerateUrlAsync_SignsForBrowserWithoutChangingStorageEndpoint'
```

Run the [worker tests](test_server.py) with the [worker image](Dockerfile).
Building the image downloads the Python and CUDA dependencies. The tests
use mock pipelines and require no GPU, model files or running stack.

```powershell
docker build -t conduit-local-media-test ./tools/local-media
$source = (Resolve-Path ./tools/local-media).Path
docker run --rm --network none --mount "type=bind,source=$source,target=/srv,readonly" `
  --entrypoint python conduit-local-media-test -m unittest test_server
```
