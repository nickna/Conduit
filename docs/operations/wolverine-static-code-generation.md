# Regenerate Wolverine handlers

Both hosts [load static adapters](../../Shared/ConduitLLM.Messaging.Wolverine/WolverineMessagingExtensions.cs)
with `TypeLoadMode.Static`. Commit the generated C# with changes to handlers,
signatures, middleware, event subscriptions, bridges or endpoint policies.
A production host cannot compile a missing adapter at runtime.

## Generate and review

1. Start a clean PowerShell session at the repository root with disposable
   local PostgreSQL and Redis. The [generator](../../scripts/generate-wolverine-code.ps1)
   defaults to localhost ports 5432 and 6379, `Production`, PostgreSQL
   transport and `CONDUIT_MIGRATION_MODE=Skip`. It keeps nonblank environment
   values. Check `DATABASE_URL`, `REDIS_URL` and messaging overrides before
   running it. Keep deployment credentials out of the session.
2. Run the generator once. It builds Gateway and Admin serially. Its
   generation-only compiler dependencies stay under `conduit-wolverine-codegen`
   in the system temporary directory. Avoid concurrent generator runs.

```powershell
./scripts/generate-wolverine-code.ps1
git status --short --untracked-files=all -- Services/ConduitLLM.Gateway/Internal/Generated Services/ConduitLLM.Admin/Internal/Generated
```

3. Review changed, added and deleted adapters for both hosts. If they look
   wrong, fix the source registrations and regenerate. Never hand-edit the
   generated files.

## Verify committed output

```powershell
./scripts/generate-wolverine-code.ps1 -Verify
```

`-Verify` **rewrites both trees** before running `git status`. It fails for
staged, unstaged or untracked differences, including intended changes that
have yet to be committed. Use a clean checkout of the candidate commit for
the same check as [CI](../../.github/workflows/ci.yml). For a changed message,
also check [JSON compatibility](../decisions/0004-json-source-generation-contract-inventory.md)
and delivery between hosts.
