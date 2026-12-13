using ConduitLLM.Core.Extensions;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Providers.Batches;

namespace ConduitLLM.Gateway.Extensions;

internal static class BatchServiceCollectionExtensions
{
    internal static void AddGatewayBatches(this IServiceCollection services, IConfiguration configuration)
    {
        var files = configuration.GetSection("BatchFiles");
        services.AddOptions<BatchFileOptions>().Bind(files)
            .Validate(o => o.MaxFileBytes is > 0 and <= 200_000_000 && o.MaxLineBytes is > 0 and <= 200_000_000
                && o.RetentionDays is > 0 and <= 36500 && o.CleanupIntervalMinutes is > 0 and <= 43200
                && o.OrphanGraceMinutes is > 0 and <= 43200, "Invalid batch file size or retention limits.")
            .ValidateOnStart();
        services.AddOptions<BatchAdmissionLimits>().Bind(files)
            .Validate(o => o.MaxStoredBytesPerKey > 0 && o.MaxFilesPerKey > 0 && o.MaxOutstandingJobsPerKey > 0,
                "Batch storage, file and outstanding job limits must be positive.")
            .ValidateOnStart();
        services.AddBatchObjectStorage(configuration);
        services.AddSingleton<BatchJsonlProcessor>();
        services.AddScoped<IBatchFileService, BatchFileService>();
        services.AddHostedService<BatchFileCleanup>();
        services.AddOptions<BatchRoutingOptions>().Bind(configuration.GetSection("BatchRouting"));
        services.AddScoped<BatchRoutePolicy>();
        services.AddScoped<BatchRouteResolver>();
        services.AddScoped<BatchRoutingService>();
        services.AddScoped<IBatchJobService, BatchJobService>();
        services.AddScoped<BatchResultIngestor>();
        services.AddScoped<BatchSubmissionRecovery>();
        services.AddOptions<BatchWorkerOptions>().Bind(configuration.GetSection("BatchWorker"))
            .Validate(o => o.ProviderRetentionHours is >= 0 and <= 876000, "Invalid provider file retention.")
            .ValidateOnStart();
        services.AddScoped<IBatchBilling, BatchBilling>();
        services.AddScoped<BatchJobProcessor>();
        services.AddScoped<BatchAccountingRecovery>();
        services.AddHostedService<BatchWorker>();
    }
}
