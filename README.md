# ConduitLLM

[![CodeQL](https://github.com/nickna/Conduit/actions/workflows/codeql-analysis.yml/badge.svg)](https://github.com/nickna/Conduit/actions/workflows/codeql-analysis.yml)
[![Build & Test](https://github.com/nickna/Conduit/actions/workflows/ci.yml/badge.svg)](https://github.com/nickna/Conduit/actions/workflows/ci.yml)
[![OpenAI Compatible](https://img.shields.io/badge/OpenAI-Compatible-brightgreen.svg)](https://platform.openai.com/docs/api-reference)
[![Built with .NET](https://img.shields.io/badge/.NET-11.0-512BD4)](https://dotnet.microsoft.com/)
[![Docker Ready](https://img.shields.io/badge/Docker-Ready-2496ED)](https://www.docker.com/)

> An LLM gateway: one OpenAI-compatible API in front of many upstream providers, with central
> access control, prepaid billing, and routing and failover.

## Why ConduitLLM?

Are you juggling multiple LLM provider APIs in your applications? ConduitLLM gives you:

- **Single integration point**: Write your code once against an OpenAI-compatible API, switch
  providers anytime
- **Vendor independence**: Avoid lock-in to any single LLM provider
- **Central access control**: Virtual API keys (`condt_...`) with spending limits and prepaid
  balances
- **Routing and failover**: Map one model alias to many providers, spread load across keys, and
  fail over automatically
- **Cost tracking**: Per-request billing against configured model costs, with continuous billing
  reconciliation and a synthetic cost canary

A client authenticates with a **virtual key**, sends a request naming a **model alias**, and
Conduit decides which provider and account actually serves it, calls upstream, streams the result
back, and bills the request. Start with **[Core concepts](docs/concepts.md)** for the full mental
model.

## Key Features

- **OpenAI-compatible REST API** — a drop-in replacement for the OpenAI API; standard OpenAI SDKs
  and tools work without modification
- **Multi-provider, multi-account** — run several providers of the same type side by side
  (e.g. "Production OpenAI" and "Dev Azure"), each with multiple API keys for load spreading and
  failover
- **Model routing** — client-facing model aliases map to concrete provider models; one alias can
  fan out to many providers with session affinity and a kill switch
- **Virtual key management** — Conduit-specific API keys with built-in spend tracking, budgets,
  and prepaid group balances
- **Multi-modal** — chat, embeddings, image generation, video generation, and audio
  (speech-to-text and text-to-speech)
- **Streaming** — real-time SSE token streaming, with optional Conduit-specific events for
  reasoning, tool execution progress, and performance metrics
- **[Function calling and agentic workflows](docs/api-guides/agentic-workflows.md)** — let
  Conduit run configured tools, track costs and stream progress, or handle tool calls in your application
- **Media generation webhooks** — per-request callbacks with retry logic, circuit breakers, and
  delivery tracking for async image/video generation
- **Web-based admin UI** — Next.js dashboard for configuration and monitoring, with real-time
  updates over SignalR
- **Observability built in** — Prometheus metrics, bundled Grafana dashboards and alert rules,
  and multi-layered health checks (see [Monitoring](docs/monitoring.md))
- **Billing correctness** — reserve-then-settle spend admission, continuous reconciliation, and
  alerting (see [Billing correctness alerting](docs/billing-alerting.md))
- **Security features** — IP filtering, rate limiting, failed-auth banning, and security headers

## 🏗️ Architecture

Conduit is two deployable APIs plus an admin UI, backed by a set of shared libraries:

| | Gateway API | Admin API |
|---|---|---|
| Purpose | Serving inference (chat, embeddings, images, audio, …) | Configuring the system (providers, keys, mappings, costs, limits) |
| Who calls it | Your applications and end users | Operators, and the WebAdmin UI |
| Key | A **virtual key** | The **master key** |
| Default port | 5000 | 5002 |

```mermaid
flowchart LR
    Client["Client App"] -->|virtual key| Gateway["ConduitLLM.Gateway(OpenAI-compatible API)"]
    WebAdmin["WebAdmin(Next.js admin UI)"] -->|Admin credentials| AdminAPI["ConduitLLM.Admin(Admin API)"]
    WebAdmin -->|ephemeral keys| Gateway
    Gateway --> Core["ConduitLLM.Core(Orchestration)"]
    Core -->|via client factory| Providers["ConduitLLM.Providers(Routing and provider adapters)"]
    Providers --> LLM["LLM Backends(OpenAI, Anthropic, etc.)"]
    Gateway --> Config["ConduitLLM.Configuration(Managed persistence)"]
    AdminAPI --> Config
    Core --> Persistence["ConduitLLM.Persistence.Abstractions(Repository interfaces)"]
    Config --> Persistence
```

### Repository layout

- **`Services/ConduitLLM.Gateway`** — the OpenAI-compatible REST API gateway (authentication,
  routing, billing, streaming)
- **`Services/ConduitLLM.Admin`** — the administrative API (providers, keys, mappings, costs,
  media lifecycle)
- **`WebAdmin/`** — the Next.js admin dashboard. In production, Clerk authenticates
  administrators. Direct browser calls use short-lived credentials. Server-only
  operations such as batch management run through authenticated WebAdmin routes.
- **`Shared/ConduitLLM.Core`** — orchestration, interfaces and shared pricing logic
- **`Shared/ConduitLLM.Providers`** — routing and provider-specific upstream adapters
- **`Shared/ConduitLLM.Configuration`** — managed EF Core persistence and schema migrations
- **`Shared/ConduitLLM.Persistence.Abstractions`** — persisted types and repository interfaces
- **`Shared/ConduitLLM.Contracts`** — transport-neutral event and messaging contracts
- **`Shared/ConduitLLM.Functions`** — server-side function calling and tool execution
- **`Shared/ConduitLLM.Security`** — IP filtering, rate limiting, and related middleware
- **`Tests/`**, **`docs/`**, **`grafana/`**, **`nginx/`**, **`scripts/`** — tests, documentation,
  bundled observability stack, edge proxy config, and dev tooling

### Infrastructure

Conduit needs exactly two backing services:

- **PostgreSQL** (required) — configuration, billing, and the message queue. Async messaging runs
  on **Wolverine over the PostgreSQL transport with an outbox**; there is no separate message
  broker to deploy or operate.
- **Redis** (required for the Gateway, including single-node deployments) — caching, rate
  limiting, spending coordination, and the SignalR backplane for real-time updates. Admin can run
  without Redis; Redis-backed provider-error monitoring is then unavailable.

The bundled Docker Compose stack also runs Prometheus, Grafana (pre-provisioned dashboards and
alert rules), and an nginx edge proxy that serves the WebAdmin and its embedded Grafana UI from a
single origin.

## Quick Start

### Prerequisites

- Docker Desktop (or a compatible engine with Compose) and PowerShell 7 for local development
- The .NET 11 SDK selected by [`global.json`](global.json) if you want to build or run the services directly

### Run with Docker Compose

**Use an isolated development host.** The development overlay binds published
ports to `127.0.0.1`. WebAdmin skips Clerk sign-in, so anyone who can reach
port 3000 can obtain the backend master key. For shared access, follow
the [WebAdmin sign-in instructions](docs/configuration.md#webadmin-sign-in).

**Start local development** from the repository root with Docker Engine 28.0.0+,
Docker Compose 2.24.4+ and PowerShell 7 (7.3+ on Linux and macOS).

```powershell
./scripts/dev.ps1
```

The script creates a missing `.env` with random backend and Grafana secrets,
preserves existing settings and builds the stack. Compose starts Gateway and Admin
only after `migrate` succeeds. Once services are healthy, the script watches WebAdmin
for edits. Ctrl+C stops the watcher and leaves the containers running.

- Open [WebAdmin](http://localhost:3000) for setup and embedded Grafana.
- Explore the [Gateway API](http://localhost:5000/scalar/v1) and [Admin API](http://localhost:5002/scalar/v1).
- Use `./scripts/dev.ps1 -NoWatch` to start in the background or
  `./scripts/dev.ps1 -Down` to stop and keep your data. See the [scripts guide](scripts/README.md)
  for logs, rebuilds and test keys.

New installations start with an empty model catalog. Follow the
[WebAdmin setup steps](docs/configuration.md#configure-your-first-chat-route)
to import a model and price, configure a provider and mapping, fund a key group
and issue a virtual key. See [catalog updates](docs/api-guides/model-catalog.md)
to refresh prices while preserving local overrides.

### Base Compose stack

To run without the development overrides, use `./scripts/dev.ps1 -InitOnly`
or copy [`.env.example`](.env.example) to `.env` and set strong, distinct values
for `CONDUIT_GRAFANA_ADMIN_PASSWORD` and `CONDUIT_API_TO_API_BACKEND_AUTH_KEY`.
Configure [Clerk sign-in for WebAdmin](docs/configuration.md#webadmin-sign-in),
then run `docker compose up -d`.

Production deployments should terminate HTTPS in front of the stack and set
`CONDUIT_API_BASE_URL` / `CONDUIT_GRAFANA_ROOT_URL` to the public-facing URLs.

### Development environment

The services target `net11.0`. Run CLI commands from the repository root so
`global.json` selects the .NET 11 compiler and its stable SDK roll-forward policy.
[`Directory.Packages.props`](Directory.Packages.props) pins EF Core, the PostgreSQL
provider and Npgsql to 11.x. Use the repository's [EF 11 migration tools](scripts/migrations/README.md).
The comparison fixtures and isolated EF 10 reproducers retain their original versions.

```bash
dotnet --version
dotnet restore Conduit.slnx
dotnet build Conduit.slnx -c Release --no-restore
```

See the [scripts guide](scripts/README.md) for service management, local tests,
coverage and workflow validation.

### Docker images

Each service is published as an independent image on GHCR, tagged per
[release channel](docs/Versioning.md) (`:latest` for stable, `:beta` for pre-releases, plus
immutable version tags):

```bash
docker pull ghcr.io/nickna/conduit-webadmin:latest
docker pull ghcr.io/nickna/conduit-admin:latest
docker pull ghcr.io/nickna/conduit-http:latest
```

The checked-in [`docker-compose.yml`](docker-compose.yml) is the reference for wiring them
together (environment variables, health checks, and the observability stack).

To build the production images locally, run these commands from the repository root.
Each service has its own Dockerfile; the repository root is the build context for all three:

```bash
docker build -f Services/ConduitLLM.Admin/Dockerfile -t conduit-admin:local .
docker build -f Services/ConduitLLM.Gateway/Dockerfile -t conduit-http:local .
docker build -f WebAdmin/Dockerfile -t conduit-webadmin:local .
```

The managed API Dockerfiles pin .NET 11 SDK/ASP.NET images on Ubuntu 26.04
(`resolute`). Build on native `linux/amd64` and `linux/arm64` hosts for the
corresponding platform; add `--platform linux/arm64` when selecting an ARM64
build explicitly. Qualify the final images on each architecture before rollout,
including their business and browser flows. An emulated build does not establish
native ARM64 performance. The separate NativeAOT images remain x64 canaries; see
the [canary runbook](docs/operations/native-aot-canary.md). For managed services,
check the [decision for each target](evidence/dotnet11-qualification/managed-release.md)
and [PostgreSQL compatibility](docs/operations/dotnet11-database-compatibility.md)
and follow the [qualification and rollback runbook](docs/operations/dotnet11-managed-qualification.md).

To build and start the complete stack, follow the environment setup under
[Run with Docker Compose](#run-with-docker-compose) and run
`docker compose up --build -d` from the repository root.

## Configuration

Configuration lives in two places: **deploy-time environment variables** (connection strings,
secrets, service URLs) and the **runtime Admin UI/API** (providers, keys, model mappings, costs).
[`.env.example`](.env.example) is the annotated source of truth for every environment variable;
[Configuration](docs/configuration.md) explains the shape of each area. The essentials:

```bash
# PostgreSQL (required) — the app fails to start without it
DATABASE_URL=postgresql://conduit:conduitpass@postgres:5432/conduitdb

# Redis (required for the Gateway) — also enables distributed caching automatically
REDIS_URL=redis://redis:6379

# Backend service-to-service authentication (WebAdmin backend → APIs)
CONDUIT_API_TO_API_BACKEND_AUTH_KEY=your-secure-backend-key

# WebAdmin admin sign-in (Clerk; users need siteadmin: true in public metadata)
NEXT_PUBLIC_CLERK_PUBLISHABLE_KEY=pk_...
CLERK_SECRET_KEY=sk_...
```

Authentication is layered:

- **Virtual keys** (`condt_...`) — what your applications use against the Gateway API; created
  via the Admin API or WebAdmin
- **Master key** — operator access to the Admin API
- **Clerk** — in production, signed-in site administrators use short-lived Gateway tokens
  and single-use Admin keys for direct browser calls
- **`CONDUIT_API_TO_API_BACKEND_AUTH_KEY`** — the backend master secret. Keep it server-side
  in production. The [isolated development stack](docs/configuration.md#webadmin-sign-in)
  can return it to the browser.

## Usage

### Using the API

```bash
# Example: Chat completion request
curl http://localhost:5000/v1/chat/completions \
  -H "Content-Type: application/json" \
  -H "Authorization: Bearer condt_yourvirtualkey" \
  -d '{
    "model": "my-gpt4",
    "messages": [{"role": "user", "content": "Hello, world!"}]
  }'
```

### Using with OpenAI SDKs

Conduit is compatible with standard OpenAI SDKs — point them at your Conduit instance:

```python
from openai import OpenAI

client = OpenAI(
    api_key="condt_yourvirtualkey",
    base_url="http://localhost:5000/v1",  # or your deployed CONDUIT_API_BASE_URL
)

response = client.chat.completions.create(
    model="my-gpt4",
    messages=[{"role": "user", "content": "Hello, world!"}]
)
```

### Integrating beyond OpenAI compatibility

Both APIs ship authoritative OpenAPI contracts — generate a typed client in your language of
choice, or explore them interactively at `/scalar/v1` on each service:

- Gateway API: [`Services/ConduitLLM.Gateway/openapi-gateway.json`](Services/ConduitLLM.Gateway/openapi-gateway.json)
- Admin API: [`Services/ConduitLLM.Admin/openapi-admin.json`](Services/ConduitLLM.Admin/openapi-admin.json)

Conduit-specific streaming events (reasoning, tool execution progress, metrics) are opt-in
extensions documented in the Gateway contract; standard OpenAI clients are unaffected.

## Documentation

Find [API guides, operator runbooks and contributor references](docs/README.md). Start with
[core concepts](docs/concepts.md) or [configuration](docs/configuration.md).

## 📦 Versioning & Releases

See [Versions and releases](docs/Versioning.md) for stable and beta tags,
how to identify a running build in WebAdmin, and how to deploy a matching
set of images.

## Contributing

Start with [AGENTS.md](AGENTS.md), the shared repository guide for coding assistants
and contributors. If your assistant doesn't load repository instructions automatically,
ask it to read that file first. See [development references](docs/README.md#develop-and-maintain-conduit)
for task-specific procedures.

Create feature branches from `master` and target pull requests to `master`.
Never push directly to protected `master`.

## License

This project is licensed under the terms specified in the `LICENSE` file.
