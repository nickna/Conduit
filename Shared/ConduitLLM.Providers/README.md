# ConduitLLM.Providers

## Overview

**ConduitLLM.Providers** is a core library within the [ConduitLLM](../) solution, responsible for providing modular, extensible integration with various Large Language Model (LLM) backends and services. It abstracts the details of interacting with different LLM providers and exposes a uniform interface for the rest of the Conduit ecosystem.

This project is part of the larger `Conduit.slnx` solution, which is composed of several sub-projects:

- **ConduitLLM.Gateway**: The HTTP API layer that exposes LLM functionality via REST endpoints.
- **WebAdmin**: The web-based user interface for interacting with LLMs.
- **ConduitLLM.Configuration**: Centralized configuration and settings management.
- **ConduitLLM.Providers**: (This project) LLM provider abstraction and implementations.
- **Other sub-projects**: May include Caching, Utilities, or Domain-specific libraries.

## How It Fits Into Conduit

The Providers library is consumed by both the API and UI layers. It allows the Conduit solution to support multiple LLM backends (e.g., OpenAI, Azure OpenAI, HuggingFace, local models) without requiring changes in the API or UI code. New providers can be added by implementing the appropriate interfaces.

```
[WebAdmin] <---> [Http API] <---> [Providers] <---> [LLM Backends]
                             ^
                             |
                    [Configuration]
```

## Features

- Unified interface for LLM operations (completion, chat, embeddings, etc.)
- Plug-and-play support for multiple LLM vendors
- Extensible: add custom providers by implementing interfaces
- Centralized provider configuration (via ConduitLLM.Configuration)
- Dependency injection friendly

## Native chat batches

Workers can resolve `IBatchProviderClientFactory` and call `CreateForJobAsync(job, ct)` for a persisted job. The client supports upload, submission, polling, cancellation, result downloads and file deletion. See [the batch epic](https://github.com/nickna/Conduit/issues/1795) for Gateway routing, quotas and settlement.

Only the providers in `BatchProviderCatalog` qualify. Each selected upstream model also needs explicit batch eligibility. Groq has an additional model allowlist. Validate the rewritten file against the selected capabilities before upload. All three adapters accept up to 50,000 rows, default to `24h` and use `/v1/chat/completions` inside the file and create request.

| Provider | Default API root path | File limit | Completion window | Scheduling considerations |
| --- | --- | --- | --- | --- |
| [OpenAI](https://developers.openai.com/api/docs/guides/batch) | `/v1` | 200 MB | `24h` | Up to 2,000 batches per hour, with queued token limits per model |
| [Groq](https://console.groq.com/docs/batch) | `/openai/v1` | 100 MB | Whole hours or days from `24h` through `7d` | Check account and model quotas |
| [DeepInfra](https://docs.deepinfra.com/batch/introduction) | `/v1/openai` | 200 MB | `24h` | Up to 100 concurrent batches per user |

MB uses decimal bytes. Groq's [API reference](https://console.groq.com/docs/api-reference) gives a lower limit than its 200 MB batch guide, so the adapter uses the lower value. Account limits may be tighter.

### Worker responsibilities

- At admission, `BatchProviderClientFactory.Bind(provider, credential)` returns the provider, credential and group references plus a SHA-256 fingerprint of the effective API root and account headers. A credential URL takes precedence over the provider root. Save these values on the job. Jobs without a fingerprint require reconciliation.
- Job clients reload the pinned credential for every operation and reject changes to the account binding. Rotate keys only within the same upstream account. The fingerprint excludes the secret, so operators must verify account ownership when replacing a key, especially when the provider infers ownership solely from that key.
- Submit once after claiming the job. The batch HTTP client disables redirects and has no automatic retry policy. An `AmbiguousSubmission` can mean the provider accepted a billable job. Reconcile it before any further submission. A definite rejection carries the HTTP status and available diagnostics. Honor `RetryAfter` when scheduling another eligible operation.
- Supply cancellation deadlines for streaming downloads. The caller owns input and destination streams. Job clients restore the original model alias in parsed results and downloaded JSONL. Both paths cap each input row at 16 MiB. The low-level admission client can download unmodified provider bytes.
- Use `IRecoverableBatchResults.ReadAvailableResultsAsync` during terminal ingestion to report malformed lines for reconciliation and continue reading valid rows. Transport failures still interrupt the download. Keep provider files private. The Gateway matches results to the manifest, checks replay digests and sanitizes error diagnostics before publishing local files.
- Inspect both output and error files, including after cancellation or expiry. Unknown upstream states remain nonterminal. Missing usage stays unresolved and estimates remain separate from provider-reported charges. Treat provider diagnostics and response bodies as private data.

## Usage

### Adding a Provider

To add a new provider, implement the relevant interfaces (e.g., `ILLMProvider`, `IChatProvider`) and register your implementation in the DI container (typically in the API or startup project).

### Example: Registering Providers

```csharp
services.AddLLMProviders(Configuration);
```

This will scan and register all available providers based on your configuration.

### Consuming a Provider

Inject the desired interface into your service or controller:

```csharp
public class MyService
{
    private readonly ILLMProvider _llmProvider;
    public MyService(ILLMProvider llmProvider) { _llmProvider = llmProvider; }

    public async Task<string> GetCompletion(string prompt)
    {
        return await _llmProvider.CompleteAsync(prompt);
    }
}
```

## Configuration

Provider selection and credentials are configured via environment variables or configuration files, typically managed by the `ConduitLLM.Configuration` project.

Example environment variables (names may vary by provider):

- `OpenAI__ApiKey`
- `AzureOpenAI__Endpoint`
- `HuggingFace__Token`
- `DefaultProvider=OpenAI`

You can set these in your environment, `appsettings.json`, or through Docker Compose.

## Extending

To add a new provider:

1. Implement the provider interface(s).
2. Register the provider in the DI container.
3. Add configuration schema in `ConduitLLM.Configuration` if needed.

## Dependencies

- .NET 7.0+ (or as specified by the solution)
- Dependency Injection (Microsoft.Extensions.DependencyInjection)
- Configuration (Microsoft.Extensions.Configuration)

## Development

- All code should be unit tested.
- Follow the project’s code style and contribution guidelines.
- PRs for new providers should include documentation and tests.

## License

This project is part of the ConduitLLM solution and inherits its license.
