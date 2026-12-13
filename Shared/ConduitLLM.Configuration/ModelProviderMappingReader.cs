using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Extensions;
using ConduitLLM.Configuration.Interfaces;

namespace ConduitLLM.Configuration;

/// <summary>Loads routing graphs without depending on a provider or mapping writer.</summary>
public class ModelProviderMappingReader(IModelProviderMappingReadRepository repository) : IModelProviderMappingReader
{
    public Task<List<ModelProviderMapping>> GetAllMappingsAsync() =>
        RepositoryPaginationExtensions.GetAllViaPaginationAsync(repository.GetPaginatedAsync);

    public Task<ModelProviderMapping?> GetMappingByIdAsync(int id) => repository.GetByIdAsync(id);

    public Task<ModelProviderMapping?> GetMappingByModelAliasAsync(string modelAlias)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelAlias);
        return repository.GetEnabledByAliasAsync(modelAlias);
    }

    public Task<List<ModelProviderMapping>> GetMappingsByModelAliasAsync(string modelAlias)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelAlias);
        return repository.GetAllByModelNameAsync(modelAlias);
    }
}
