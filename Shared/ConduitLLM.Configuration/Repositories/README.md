# Managed PostgreSQL repositories

Start with the [persistence contract](../../ConduitLLM.Persistence.Abstractions/Interfaces/)
and the [host registrations](../README.md#which-implementation-runs).
Follow the [operation checklist](../../../docs/architecture/persistence.md#adding-a-persistence-operation)
when adding a query or write. Reuse the [host data source](../../../docs/operations/postgresql-connection-configuration.md#pool-ownership).

| Operation | Managed adapter | Typed adapter | PostgreSQL tests |
| --- | --- | --- | --- |
| Global settings | [GlobalSettingRepository](GlobalSettingRepository.cs) | [NpgsqlGlobalSettingRepository](../../ConduitLLM.Persistence.Npgsql/GlobalSettings/NpgsqlGlobalSettingRepository.cs) | [Settings parity](../../../Tests/ConduitLLM.IntegrationTests/Tests/GlobalSettingRepositoryParityTests.cs) |
| Access policy | [IpFilterRepository](IpFilterRepository.cs) | [NpgsqlIpFilterRepository](../../ConduitLLM.Persistence.Npgsql/IpFilters/NpgsqlIpFilterRepository.cs) | [IP filter parity](../../../Tests/ConduitLLM.IntegrationTests/Tests/IpFilterRepositoryParityTests.cs) |
| Providers and credentials | [Providers](ProviderRepository.cs), [keys](ProviderKeyCredentialRepository.cs) | [Npgsql provider adapters](../../ConduitLLM.Persistence.Npgsql/Providers/) | [Provider parity](../../../Tests/ConduitLLM.IntegrationTests/Tests/ProviderPersistenceParityTests.cs) |

## Change the primary credential for a provider

When an operator selects a provider's primary credential, the
[writer](../Services/ProviderCredentialWriter.cs) calls
[`SetPrimaryWithPreviousAsync`](../../ConduitLLM.Persistence.Abstractions/Interfaces/IProviderKeyCredentialRepository.cs).
The [EF](ProviderKeyCredentialRepository.cs) and
[Npgsql](../../ConduitLLM.Persistence.Npgsql/Providers/NpgsqlProviderKeyCredentialRepository.cs)
adapters lock the provider row before checking the target credential. Both
reject disabled keys. A switch demotes the previous primary and promotes
the new one in a single transaction.

Keep external effects outside the [EF transaction delegate](../Data/ExecutionStrategyExtensions.cs).
A retrying execution strategy can run the whole delegate again.
[Admin](../../../Services/ConduitLLM.Admin/Features/Providers/ProviderCredentialsEndpoints.Keys.cs)
uses the returned previous ID to suppress the change event when the target
was already primary. Verify the [repository result](../../../Tests/ConduitLLM.Tests/Configuration/Repositories/ProviderKeyCredentialRepositoryTests.SetPrimary.cs)
and the [next Gateway read](../../../docs/architecture/README.md#virtual-keys-and-provider-credentials).
