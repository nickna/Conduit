using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Persistence.Interfaces;

namespace ConduitLLM.Gateway.Services.Batches;

/// <summary>Runs under the deployment operator's database and Redis credentials without starting the HTTP server.</summary>
internal static class BatchAccountingCommand
{
    internal static async Task<int> RunAsync(string[] args, IServiceProvider services, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var sp = scope.ServiceProvider;
        if (args is ["batch-accounting", "resolve", var path])
        {
            await using var input = File.OpenRead(path);
            if (input.Length is 0 or > 8 * 1024 * 1024) throw new InvalidDataException("Resolution file must be 1 byte to 8 MiB.");
            var context = new BatchWorkerJsonContext(new JsonSerializerOptions
            {
                AllowDuplicateProperties = false,
                RespectRequiredConstructorParameters = true
            });
            var plan = await JsonSerializer.DeserializeAsync(input, context.BatchResolutionPlan, ct)
                ?? throw new InvalidDataException("Empty resolution plan.");
            var job = await sp.GetRequiredService<BatchAccountingRecovery>().ResolveAsync(plan, ct);
            Write(job);
            return 0;
        }
        if (args.Length >= 4 && int.TryParse(args[2], out int owner) && owner > 0)
        {
            var store = sp.GetRequiredService<IBatchRuntimeStore>();
            var job = await store.GetJobAsync(owner, args[3], ct) ?? throw new InvalidOperationException("No batch for this owner.");
            if (args is ["batch-accounting", "inspect", _, _])
            {
                BatchJobSpendReceipt receipt;
                try { receipt = await sp.GetRequiredService<IBatchJobSpendService>().InspectAsync(job, ct); }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    // Preserve access to PostgreSQL evidence during a Redis outage.
                    receipt = new("unavailable", null);
                }
                Write(job, receipt);
                await foreach (var row in BatchBilling.ManifestAsync(store, job, ct))
                    Console.WriteLine(JsonSerializer.Serialize(new BatchLineInspection(row.LineNumber, row.CustomId,
                        row.Outcome.ToString(), row.UsageJson != null, row.Cost, row.RequestLogId),
                        BatchWorkerJsonContext.Default.BatchLineInspection));
                return 0;
            }
            if (args is ["batch-accounting", "attach", _, _, var upstream, var actor, var evidence] &&
                BatchAccountingRecovery.ValidText(actor, 128) && BatchAccountingRecovery.ValidText(evidence, 2048))
            {
                bool attached = await sp.GetRequiredService<BatchSubmissionRecovery>().AttachAsync(job.Id, upstream, ct,
                    new(actor, evidence, DateTime.UtcNow, Environment.UserName));
                Console.WriteLine(attached ? "Verified the upstream job and resumed polling." : "Could not verify the attachment.");
                return attached ? 0 : 1;
            }
        }
        Console.Error.WriteLine("Usage: batch-accounting inspect KEY_ID BATCH_ID | resolve PLAN.json | attach KEY_ID BATCH_ID UPSTREAM_JOB_ID ACTOR EVIDENCE");
        return 2;
    }

    private static void Write(BatchJob job, BatchJobSpendReceipt? receipt = null)
    {
        var progress = BatchProgress.FromJob(job);
        Console.WriteLine(JsonSerializer.Serialize(new BatchBillingInspection(job.Id, job.BillingRequestId,
            job.VirtualKeyId, job.VirtualKeyGroupId, job.State.ToString(), job.Settlement.ToString(),
            job.ReservedAmount, job.SettledAmount ?? progress.ConfirmedCharge, job.SettledAmount, job.BilledAt,
            progress.Resolution, progress.Attachment, receipt, job.ProviderId, job.ProviderKeyCredentialId,
            job.ProviderInputFileId, job.ProviderJobId, job.ProviderOutputFileId, job.ProviderErrorFileId),
            BatchWorkerJsonContext.Default.BatchBillingInspection));
    }
}

internal sealed record BatchLineInspection(int Line, string CustomId, string Outcome, bool HasUsage, decimal? Cost, int? RequestLogId);
internal sealed record BatchBillingInspection(string JobId, string BillingRequestId, int VirtualKeyId, int GroupId, string State,
    string Settlement, decimal ReservedMaximum, decimal? ConfirmedCharge, decimal? SettledAmount, DateTime? BilledAt,
    BatchResolutionIntent? Resolution, BatchAttachment? Attachment, BatchJobSpendReceipt? Receipt,
    int ProviderId, int? ProviderKeyCredentialId, string? ProviderInputFileId, string? ProviderJobId,
    string? ProviderOutputFileId, string? ProviderErrorFileId);
