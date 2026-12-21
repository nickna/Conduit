# Managed PostgreSQL repositories

This directory contains EF Core implementations of the
[persistence contracts](../../ConduitLLM.Persistence.Abstractions/).
Start with an existing operation that has similar consistency requirements.

| Operation | Managed adapter | Typed adapter | PostgreSQL tests |
| --- | --- | --- | --- |
| Global settings | [GlobalSettingRepository](GlobalSettingRepository.cs) | [NpgsqlGlobalSettingRepository](../../ConduitLLM.Persistence.Npgsql/GlobalSettings/NpgsqlGlobalSettingRepository.cs) | [Settings parity](../../../Tests/ConduitLLM.IntegrationTests/Tests/GlobalSettingRepositoryParityTests.cs) |
| Access policy | [IpFilterRepository](IpFilterRepository.cs) | [NpgsqlIpFilterRepository](../../ConduitLLM.Persistence.Npgsql/IpFilters/NpgsqlIpFilterRepository.cs) | [IP filter parity](../../../Tests/ConduitLLM.IntegrationTests/Tests/IpFilterRepositoryParityTests.cs) |
| Provider records and credentials | [Providers](ProviderRepository.cs), [keys](ProviderKeyCredentialRepository.cs) | [Npgsql provider adapters](../../ConduitLLM.Persistence.Npgsql/Providers/) | [Provider parity](../../../Tests/ConduitLLM.IntegrationTests/Tests/ProviderPersistenceParityTests.cs) |

## Adding an operation

1. Define a named operation in Persistence.Abstractions. Return materialized
   values and keep query expressions, EF contexts and driver types in the
   adapter. For example, compare [IProviderRepository](../../ConduitLLM.Persistence.Abstractions/Interfaces/IProviderRepository.cs)
   with [ProviderRepository](ProviderRepository.cs).
2. Implement the managed path here. Use the [host data source](../../../docs/operations/postgresql-connection-configuration.md#pool-ownership)
   and register the service through [Persistence.Composition](../../ConduitLLM.Persistence.Composition/).
   For writes, preserve transaction boundaries, concurrency checks and
   [cache invalidation](../../../docs/architecture/README.md#follow-a-change).
3. If a native host needs the operation, implement the corresponding typed
   adapter. Test both against the same database behavior, including rollback,
   cancellation and concurrent access. Follow the [persistence guide](../../../docs/architecture/persistence.md)
   before enabling the operation in a native host.
