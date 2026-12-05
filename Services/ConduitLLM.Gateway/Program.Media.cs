using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Options;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.Media;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Providers.Batches;

using Microsoft.Extensions.Options;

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
        builder.Services.AddSingleton<IBatchObjectStore>(sp =>
        {
            var media = sp.GetRequiredService<IOptions<S3StorageOptions>>().Value;
            var storage = new S3StorageOptions
            {
                ServiceUrl = media.ServiceUrl, Region = media.Region, ForcePathStyle = media.ForcePathStyle,
                AccessKey = media.AccessKey, SecretKey = media.SecretKey
            };
            files.GetSection("S3").Bind(storage);
            // Never inherit the media bucket, even when reusing its endpoint and credentials.
            storage.BucketName = files["BucketName"] ?? string.Empty;
            return new S3BatchObjectStore(storage, media.BucketName);
        });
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
        // The production billing implementation is deliberately absent until reservation
        // and settlement are available. No configuration switch bypasses that dependency.
        builder.Services.AddScoped(sp => new BatchJobProcessor(
            sp.GetRequiredService<IBatchRuntimeStore>(), sp.GetRequiredService<IBatchProviderClientFactory>(),
            sp.GetRequiredService<BatchRoutingService>(), sp.GetRequiredService<BatchResultIngestor>(),
            sp.GetRequiredService<IBatchBilling>(), sp.GetRequiredService<IOptions<BatchWorkerOptions>>(),
            sp.GetRequiredService<ILogger<BatchJobProcessor>>(), sp.GetService<TimeProvider>()));
        builder.Services.AddHostedService<BatchWorker>();
    }
}
