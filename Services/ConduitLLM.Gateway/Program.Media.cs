using ConduitLLM.Core.Extensions;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Providers.Batches;


public partial class Program
{
    public static void ConfigureMediaServices(WebApplicationBuilder builder)
    {
        // Use the shared media services configuration from ConduitLLM.Core
        // This provides IMediaStorageService for storing generated images/videos
        builder.Services.AddMediaServices(builder.Configuration);

        var files = builder.Configuration.GetSection("BatchFiles");
        builder.Services.AddOptions<BatchFileOptions>().Bind(files)
            .Validate(o => o.MaxFileBytes is > 0 and <= 200_000_000 && o.MaxLineBytes is > 0 and <= 200_000_000
                && o.RetentionDays is > 0 and <= 36500 && o.CleanupIntervalMinutes is > 0 and <= 43200
                && o.OrphanGraceMinutes is > 0 and <= 43200, "Invalid batch file size or retention limits.")
            .ValidateOnStart();
        builder.Services.AddOptions<BatchAdmissionLimits>().Bind(files)
            .Validate(o => o.MaxStoredBytesPerKey > 0 && o.MaxFilesPerKey > 0 && o.MaxOutstandingJobsPerKey > 0,
                "Batch storage, file and outstanding job limits must be positive.")
            .ValidateOnStart();
        builder.Services.AddBatchObjectStorage(builder.Configuration);
        builder.Services.AddSingleton<BatchJsonlProcessor>();
        builder.Services.AddScoped<IBatchFileService, BatchFileService>();
        builder.Services.AddHostedService<BatchFileCleanup>();
        builder.Services.AddOptions<BatchRoutingOptions>().Bind(builder.Configuration.GetSection("BatchRouting"));
        builder.Services.AddScoped<BatchRoutePolicy>();
        builder.Services.AddScoped<BatchRouteResolver>();
        builder.Services.AddScoped<BatchRoutingService>();
        builder.Services.AddScoped<IBatchJobService, BatchJobService>();
        builder.Services.AddScoped<BatchResultIngestor>();
        builder.Services.AddScoped<BatchSubmissionRecovery>();
        builder.Services.AddOptions<BatchWorkerOptions>().Bind(builder.Configuration.GetSection("BatchWorker"))
            .Validate(o => o.ProviderRetentionHours is >= 0 and <= 876000, "Invalid provider file retention.")
            .ValidateOnStart();
        builder.Services.AddScoped<IBatchBilling, BatchBilling>();
        builder.Services.AddScoped<BatchJobProcessor>();
        builder.Services.AddScoped<BatchAccountingRecovery>();
        builder.Services.AddHostedService<BatchWorker>();
    }
}
