# Architecture decisions

Use these architecture decision records (ADRs) when reviewing a change.
The [feature map](../architecture/README.md) helps you find the owning project.

| Review question | Active decision |
| --- | --- |
| Can old and new readers exchange JSON during a rolling upgrade? | [0004 · Generate JSON metadata for service contracts](0004-json-source-generation-contract-inventory.md) |
| Which layer should log a failure? | [0005 · Log exceptions where the outcome is decided](0005-exception-logging-ownership.md) |
| Can callers share a cached price object? | [0010 · Give each Gateway caller a private price](0010-gateway-pricing-ownership.md) |

## Earlier decisions

Some code still refers to earlier ADR numbers. Use the current sources below
for implementation and operations. The [archived records](https://github.com/nickna/Conduit/tree/6ca3387d949b1f0c4f9233ff5f77819f65d54b3a/docs/decisions)
preserve the original rationale.

| ADR | Current source |
| --- | --- |
| 0001 | [Stateless Responses endpoint](../../Services/ConduitLLM.Gateway/Features/Responses/ResponsesEndpoints.cs) and [request translation](../../Services/ConduitLLM.Gateway/Features/Responses/ResponseTranslation.cs) |
| 0002 | [Provider settings registry](../../Shared/ConduitLLM.Providers/Configuration/ProviderConfigurationRegistry.cs) and [Admin schema](../../Services/ConduitLLM.Admin/Features/Providers/ProviderSettingsSchemaDto.cs) |
| 0003 | [Provider key auto-disable and recovery](../operations/provider-key-auto-disable.md) |
| 0006 and 0009 | [Managed and native persistence](../architecture/persistence.md) and [project dependencies](../operations/aot-dependency-boundaries.md) |
| 0007 | [Shared application cache](../operations/application-cache.md) |
| 0008 | [PostgreSQL distributed locks](../operations/distributed-locks.md) |
