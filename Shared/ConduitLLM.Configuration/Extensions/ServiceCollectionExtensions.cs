using ConduitLLM.Configuration.Data;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Functions.Interfaces;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Configuration.Extensions
{
    /// <summary>
    /// Extension methods for configuring repository services
    /// </summary>
    public static class ServiceCollectionExtensions
    {
        /// <summary>
        /// Adds repository services to the service collection
        /// </summary>
        /// <param name="services">The service collection</param>
        /// <returns>The service collection for chaining</returns>
        public static IServiceCollection AddRepositories(this IServiceCollection services)
        {
            services.AddScoped<IModelProviderMappingRepository, ModelProviderMappingRepository>();
            services.AddScoped<IModelProviderMappingReadRepository>(provider =>
                provider.GetRequiredService<IModelProviderMappingRepository>());
            services.AddScoped<IModelCostRepository, ModelCostRepository>();
            services.AddScoped<IFunctionConfigurationRepository, FunctionConfigurationRepository>();
            services.AddScoped<IFunctionCredentialRepository, FunctionCredentialRepository>();
            services.AddScoped<IFunctionExecutionRepository, FunctionExecutionRepository>();
            return services.AddCommonRepositories();
        }

        /// <summary>Gateway does not register mapping or price management repositories.</summary>
        public static IServiceCollection AddGatewayRepositories(this IServiceCollection services)
        {
#if !CONDUIT_NATIVE_AOT
            services.AddScoped<IModelProviderMappingReadRepository, ModelProviderMappingRepository>();
            services.AddScoped<IReadOnlyRepository<Entities.ModelCost, int>, ModelCostRepository>();
#endif
            return services.AddCommonRepositories();
        }

        private static IServiceCollection AddCommonRepositories(this IServiceCollection services)
        {
            // Register DbContext interface
            services.AddScoped<IConfigurationDbContext>(provider =>
                provider.GetRequiredService<ConduitDbContext>());

            // Register repositories
            services.AddScoped<IVirtualKeyRepository, VirtualKeyRepository>();
            services.AddScoped<IVirtualKeyGroupRepository, VirtualKeyGroupRepository>();
#if !CONDUIT_NATIVE_AOT
            services.AddScoped<IBatchRuntimeStore, EfBatchRuntimeStore>();
            services.AddSingleton<IVirtualKeyRuntimeStore, EfVirtualKeyRuntimeStore>();
            services.AddScoped<IGatewayMetricsStore, EfGatewayMetricsStore>();
            services.AddScoped<IFunctionDiscoveryRuntimeStore, EfFunctionDiscoveryRuntimeStore>();
#endif
            services.AddScoped<IProviderRepository, ProviderRepository>();
            services.AddScoped<IProviderKeyCredentialRepository, ProviderKeyCredentialRepository>();
            services.AddScoped<IGlobalSettingRepository, GlobalSettingRepository>();
            services.AddScoped<IModelRepository, ModelRepository>();
            services.AddScoped<IModelSeriesRepository, ModelSeriesRepository>();
            services.AddScoped<IModelAuthorRepository, ModelAuthorRepository>();
            services.AddScoped<IRequestLogRepository, RequestLogRepository>();
            
            // Register validator
            services.AddScoped<ProviderKeyCredentialValidator>();

            // Register new repositories
            services.AddScoped<INotificationRepository, NotificationRepository>();
            services.AddScoped<IVirtualKeySpendHistoryRepository, VirtualKeySpendHistoryRepository>();
            services.AddScoped<IIpFilterRepository, IpFilterRepository>();

            // Register async task repository
            services.AddScoped<IAsyncTaskRepository, AsyncTaskRepository>();
            services.AddScoped<IAsyncTaskRuntimeStore, EfAsyncTaskRuntimeStore>();

            // Register media record repository
            services.AddScoped<IMediaRecordRepository, MediaRecordRepository>();
            services.AddScoped<IMediaRuntimeStore, EfMediaRuntimeStore>();

            // Register Function repositories
            services.AddScoped<IFunctionCostRepository, FunctionCostRepository>();
            services.AddScoped<IFunctionCostMappingRepository, FunctionCostMappingRepository>();

            return services;
        }

        /// <summary>Bind the Cache section without selecting the host's distributed cache.</summary>
        public static IServiceCollection AddConfiguredMemoryCache(this IServiceCollection services, IConfiguration configuration)
        {
            var section = configuration.GetSection(CacheOptions.SectionName);
            services.Configure<CacheOptions>(section);
            return services.AddMemoryCache(options =>
                options.SizeLimit = section.GetValue<long?>(nameof(CacheOptions.MaxCacheItems)));
        }
    }
}
