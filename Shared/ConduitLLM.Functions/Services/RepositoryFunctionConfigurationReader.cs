using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Enums;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Functions.Services;

/// <summary>Adapts existing repository constructors to the configuration reads used by Gateway.</summary>
public class RepositoryFunctionConfigurationReader(IFunctionConfigurationRepository repository) : IFunctionConfigurationReader
{
    private readonly IFunctionConfigurationRepository _repository =
        repository ?? throw new ArgumentNullException(nameof(repository));

    public Task<FunctionConfiguration?> GetConfigurationAsync(int id, CancellationToken cancellationToken = default) =>
        _repository.GetByIdAsync(id, cancellationToken);

    public async Task<IReadOnlyList<FunctionConfiguration>> GetConfigurationsAsync(
        IReadOnlyList<int>? ids, CancellationToken cancellationToken = default)
    {
        if (ids is null || ids.Count == 0) return [];
        return await _repository.GetByIdsAsync(ids as List<int> ?? ids.ToList(), cancellationToken);
    }
}

internal sealed class RepositoryFunctionExecutionConfigurationStore(
    IFunctionConfigurationRepository configurations, IFunctionCredentialRepository credentials)
    : RepositoryFunctionConfigurationReader(configurations), IFunctionExecutionConfigurationStore
{
    public async Task<IReadOnlyList<FunctionCredential>> ListCredentialsForProviderAsync(
        FunctionProviderType providerType, CancellationToken cancellationToken = default) =>
        await credentials.GetByProviderTypeAsync(providerType, cancellationToken);
}
