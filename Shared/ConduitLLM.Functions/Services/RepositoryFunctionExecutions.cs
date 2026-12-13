using ConduitLLM.Functions.Entities;
using ConduitLLM.Functions.Interfaces;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Functions.Services;

/// <summary>Preserves the repository-backed execution service used by Admin and direct callers.</summary>
internal sealed class RepositoryFunctionExecutions(IFunctionExecutionRepository repository)
    : IFunctionExecutionRuntimeReader, IFunctionExecutionRuntimeWriter
{
    public Task<FunctionExecution?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        repository.GetByIdAsync(id, cancellationToken);

    public async Task<IReadOnlyList<FunctionExecution>> ListByVirtualKeyAsync(
        int virtualKeyId, CancellationToken cancellationToken = default) =>
        await repository.GetByVirtualKeyIdAsync(virtualKeyId, cancellationToken);

    public Task<Guid> CreateAsync(FunctionExecution execution, CancellationToken cancellationToken = default) =>
        repository.CreateAsync(execution, cancellationToken);

    public Task<bool> UpdateAsync(FunctionExecution execution, CancellationToken cancellationToken = default) =>
        repository.UpdateAsync(execution, cancellationToken);
}
