#if CONDUIT_NATIVE_AOT
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;

using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ConduitLLM.Gateway.Extensions;

/// <summary>
/// Selects fixed-shape persistence implementations for extracted native Gateway slices.
/// </summary>
public static class NativeRuntimePersistenceExtensions
{
    /// <summary>
    /// Replaces EF reference repositories only after the normal registration graph has
    /// been assembled. Unextracted contracts intentionally remain on EF and observable
    /// through the native feature matrix.
    /// </summary>
    public static IServiceCollection UseNativeRuntimePersistence(this IServiceCollection services)
    {
        services.Replace(ServiceDescriptor.Singleton<IGlobalSettingRepository, NpgsqlGlobalSettingRepository>());
        services.Replace(ServiceDescriptor.Singleton<IIpFilterRepository, NpgsqlIpFilterRepository>());
        services.Replace(ServiceDescriptor.Singleton<IProviderRepository, NpgsqlProviderRepository>());
        services.Replace(ServiceDescriptor.Singleton<IProviderRuntimeSelectionReader>(provider =>
            (IProviderRuntimeSelectionReader)provider.GetRequiredService<IProviderRepository>()));
        services.Replace(ServiceDescriptor.Singleton<IProviderKeyCredentialRepository, NpgsqlProviderKeyCredentialRepository>());
        services.Replace(ServiceDescriptor.Singleton<IVirtualKeyRuntimeStore, NpgsqlVirtualKeyRuntimeStore>());
        services.Replace(ServiceDescriptor.Singleton<IGatewayMetricsStore, NpgsqlGatewayMetricsStore>());
        services.Replace(ServiceDescriptor.Singleton<IFunctionDiscoveryRuntimeStore, NpgsqlFunctionDiscoveryRuntimeStore>());
        services.Replace(ServiceDescriptor.Singleton<IFunctionExecutionConfigurationStore, NpgsqlFunctionExecutionConfigurationStore>());
        services.Replace(ServiceDescriptor.Singleton<IFunctionExecutionRuntimeWriter, NpgsqlFunctionExecutionRuntimeWriter>());
        services.Replace(ServiceDescriptor.Singleton<IFunctionExecutionRuntimeReader, NpgsqlFunctionExecutionRuntimeReader>());
        services.Replace(ServiceDescriptor.Singleton<IFunctionPricingRuntimeStore, NpgsqlFunctionPricingRuntimeStore>());
        services.Replace(ServiceDescriptor.Singleton<IAsyncTaskRuntimeStore, NpgsqlAsyncTaskRuntimeStore>());
        services.Replace(ServiceDescriptor.Singleton<IBatchRuntimeStore, NpgsqlBatchRuntimeStore>());
        services.Replace(ServiceDescriptor.Singleton<IMediaRuntimeStore, NpgsqlMediaRuntimeStore>());
        services.Replace(ServiceDescriptor.Singleton<IModelProviderMappingRuntimeStore, NpgsqlModelProviderMappingRuntimeStore>());
        services.Replace(ServiceDescriptor.Singleton<IModelProviderMappingReadRepository, StoreBackedModelProviderMappingRepository>());
        services.Replace(ServiceDescriptor.Singleton<IRequestLogRuntimeStore, NpgsqlBatchingRequestLogRuntimeStore>());
        services.Replace(ServiceDescriptor.Singleton<IRequestLogRuntimeWriter, StoreBackedRequestLogRuntimeWriter>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, NativeRequestLogDrainHostedService>());
        return services;
    }
}

/// <summary>Borrowed lifecycle bridge; DI owns and disposes the single store.</summary>
internal sealed class NativeRequestLogDrainHostedService : IHostedService
{
    private readonly NpgsqlBatchingRequestLogRuntimeStore _store;

    public NativeRequestLogDrainHostedService(IRequestLogRuntimeStore store)
    {
        _store = (NpgsqlBatchingRequestLogRuntimeStore)store;
    }

    public Task StartAsync(CancellationToken cancellationToken) => _store.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => _store.StopAsync(cancellationToken);
}
#endif
