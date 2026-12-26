using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Constants;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Helpers;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Core.Utilities;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Wolverine.RDBMS;
using Wolverine.Runtime;

namespace ConduitLLM.Messaging.Wolverine;

public sealed class MediaTaskTerminalWriter(IWolverineRuntime runtime, IDistributedCache cache,
    IEventBus bus, ILogger<MediaTaskTerminalWriter> logger, IBatchSpendUpdateService? spend = null) : IMediaTaskTerminalWriter
{
    public async Task<bool> CommitAsync(MediaTaskTerminalTransition transition, CancellationToken cancellationToken = default)
    {
        if (transition.State is TaskState.Pending or TaskState.Processing)
            throw new ArgumentException("A terminal outcome is required.", nameof(transition));
        var outbox = new MessageContext(runtime);
        if (!outbox.TryFindMessageDatabase(out var database) || database == null)
            throw new InvalidOperationException("Media terminal commits require PostgreSQL-backed Wolverine persistence.");
        await using var connection = await database.DataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        outbox.EnlistInOutbox(new DatabaseEnvelopeTransaction(database, transaction));
        var now = DateTime.UtcNow;
        int oldState, owner, version;
        string type;
        string? metadataJson, worker;
        DateTime? lease, providerStarted, providerCompleted;
        await using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = """
                SELECT "State", "VirtualKeyId", "Version", "Type", "Metadata", "LeasedBy", "LeaseExpiryTime",
                    "ProviderInvocationStartedAt", "ProviderInvocationCompletedAt"
                FROM "AsyncTasks" WHERE "Id" = @id FOR UPDATE
                """;
            select.Parameters.Add(new NpgsqlParameter<string>("id", transition.TaskId));
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)) throw new InvalidOperationException("Media task does not exist.");
            oldState = reader.GetInt32(0); owner = reader.GetInt32(1); version = reader.GetInt32(2); type = reader.GetString(3);
            metadataJson = reader.IsDBNull(4) ? null : reader.GetString(4); worker = reader.IsDBNull(5) ? null : reader.GetString(5);
            lease = reader.IsDBNull(6) ? null : reader.GetDateTime(6);
            providerStarted = reader.IsDBNull(7) ? null : reader.GetDateTime(7);
            providerCompleted = reader.IsDBNull(8) ? null : reader.GetDateTime(8);
        }
        TaskMetadata? recoveredMetadata = null;
        var recovery = transition.ReconciliationDispatchId != null;
        if (recovery)
        {
            recoveredMetadata = JsonSerializer.Deserialize(metadataJson ?? "null", AsyncTaskJsonContext.Default.TaskMetadata);
            var decision = recoveredMetadata?.Reconciliation;
            if (oldState != 6 || worker != MediaTaskReconciliationStore.Worker(transition.ReconciliationDispatchId!) ||
                decision == null || decision.DispatchId != transition.ReconciliationDispatchId || decision.Outcome != "accepted") return false;
            var result = JsonSerializer.Deserialize(transition.ResultJson ?? "null", AsyncTaskJsonContext.Default.MediaGenerationTaskResult);
            if (transition.State != TaskState.Completed || recoveredMetadata!.VirtualKeyId != owner || decision.VirtualKeyId != owner ||
                result == null || result.Model != decision.Model || result.Data.Count != decision.ResultUrls.Count ||
                result.Data.Any(x => string.IsNullOrWhiteSpace(x.Url)))
                throw new InvalidOperationException("A verified recovery requires usable media belonging to the original task.");
            if (transition.RecoveredMedia == null || transition.RecoveredMedia.Count != result.Data.Count ||
                transition.RecoveredMedia.Where((media, i) => media.VirtualKeyId != owner ||
                    media.MediaUrl != result.Data[i].Url || string.IsNullOrWhiteSpace(media.StorageKey) ||
                    media.FileSizeBytes <= 0 || string.IsNullOrWhiteSpace(media.ContentType) ||
                    media.GeneratedByModel != decision.ProviderModelId ||
                    media.MediaType != (type == "image_generation" ? MediaType.Image : MediaType.Video)).Any())
                throw new InvalidOperationException("Recovered media requires matching lifecycle tracking intent.");
            recoveredMetadata.Reconciliation = decision with { Outcome = "completed" };
        }
        else if (oldState >= (int)TaskState.Completed) return false;
        if (!recovery && transition.ExpectedWorkerId != null &&
            (oldState != (int)TaskState.Processing || worker != transition.ExpectedWorkerId || lease <= now || lease == null))
            return false;

        // If the separate provider update failed, commit the actual count with the
        // delivery failure under the same task lock. Preserve the operation binding.
        var metadataToSave = recoveredMetadata;
        if (transition.GeneratedImageCount is int generated)
        {
            if (recovery || type != "image_generation" || transition.State != TaskState.Indeterminate ||
                string.IsNullOrWhiteSpace(transition.ExpectedWorkerId) || !providerCompleted.HasValue || generated < 1)
                throw new InvalidOperationException("An image count requires a completed invocation and its worker.");
            metadataToSave = JsonSerializer.Deserialize(metadataJson ?? "null", AsyncTaskJsonContext.Default.TaskMetadata);
            if (metadataToSave?.MediaProvider is not { } provider || metadataToSave.VirtualKeyId != owner ||
                metadataToSave.ProviderInvocationWorkerId != worker ||
                (provider.GeneratedImageCount.HasValue && provider.GeneratedImageCount != generated))
                throw new InvalidOperationException("Generated image count conflicts with the original provider binding.");
            metadataToSave.MediaProvider = provider with { GeneratedImageCount = generated };
        }

        // A delivery failure must retain the same pricing evidence as delivered output.
        // An operator recovering original files cannot set a new price or replace that evidence.
        if (transition.BaseCustomerPrice is decimal basePrice)
        {
            metadataToSave ??= JsonSerializer.Deserialize(metadataJson ?? "null", AsyncTaskJsonContext.Default.TaskMetadata);
            if (recovery || transition.State is not (TaskState.Completed or TaskState.Indeterminate) ||
                string.IsNullOrWhiteSpace(transition.ExpectedWorkerId) || !providerCompleted.HasValue ||
                metadataToSave?.VirtualKeyId != owner || metadataToSave.ReadSubscription() == null || basePrice < 0m)
                throw new InvalidOperationException("Invalid subscription media pricing evidence.");
            metadataToSave.ExtensionData!["baseCustomerPrice"] =
                JsonSerializer.SerializeToElement(basePrice, AsyncTaskJsonContext.Default.Decimal);
        }

        var state = transition.State;
        var error = transition.Error;
        var webhook = transition.Webhook;
        if (!recovery && providerStarted.HasValue && !providerCompleted.HasValue &&
            state is TaskState.Cancelled or TaskState.Failed or TaskState.TimedOut)
        {
            state = TaskState.Indeterminate;
            error = "Provider outcome is unknown; automatic retry is disabled.";
            webhook = null;
        }
        if (!recovery && state == TaskState.Completed && providerStarted.HasValue && !providerCompleted.HasValue)
            throw new InvalidOperationException("Provider completion must be recorded before completing a media task.");

        // API/event cancellation can win the race with the running orchestrator. It
        // must commit the callback here, rather than clear the lease and lose it.
        if (webhook == null && oldState == (int)TaskState.Processing && state == TaskState.Cancelled &&
            type is "image_generation" or "video_generation")
            webhook = CancellationWebhook(transition.TaskId, type, metadataJson, owner, error);
        if (webhook != null)
        {
            if (webhook.TaskId != transition.TaskId || !WebhookPayloadHelper.IsWithinSizeLimit(webhook.PayloadJson))
                throw new InvalidOperationException("Invalid terminal callback intent.");
            webhook = webhook with
            {
                EventId = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{transition.TaskId}:terminal:{version + 1}"))),
                VirtualKeyId = owner, Timestamp = now, DeliveryStartedAt = now,
                Headers = webhook.Headers == null ? null : new(webhook.Headers)
            };
        }
        await using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE "AsyncTasks" SET "State" = @state, "Progress" = COALESCE(@progress, "Progress"),
                    "Result" = COALESCE(@result, "Result"), "Error" = @error, "CompletedAt" = @now, "UpdatedAt" = @now,
                    "Version" = "Version" + 1, "LeasedBy" = NULL, "LeaseExpiryTime" = NULL,
                    "IsRetryable" = CASE WHEN @state = 6 OR @recovery THEN false ELSE "IsRetryable" END,
                    "Metadata" = COALESCE(@metadata, "Metadata"),
                    "ProviderOperationId" = COALESCE(@operation, "ProviderOperationId"),
                    "ProviderInvocationCompletedAt" = CASE WHEN @recovery THEN COALESCE("ProviderInvocationCompletedAt", @now)
                        ELSE "ProviderInvocationCompletedAt" END
                WHERE "Id" = @id AND "Version" = @version
                """;
            update.Parameters.Add(new NpgsqlParameter<string>("id", transition.TaskId));
            update.Parameters.Add(new NpgsqlParameter<int>("state", (int)state));
            update.Parameters.Add(new NpgsqlParameter<int>("version", version));
            update.Parameters.Add(new NpgsqlParameter<DateTime>("now", now));
            update.Parameters.Add(new NpgsqlParameter("progress", NpgsqlDbType.Integer) { Value = (object?)transition.Progress ?? DBNull.Value });
            update.Parameters.Add(new NpgsqlParameter("result", NpgsqlDbType.Text) { Value = (object?)transition.ResultJson ?? DBNull.Value });
            update.Parameters.Add(new NpgsqlParameter("error", NpgsqlDbType.Text) { Value = (object?)error ?? DBNull.Value });
            update.Parameters.Add(new NpgsqlParameter<bool>("recovery", recovery));
            update.Parameters.Add(new NpgsqlParameter("metadata", NpgsqlDbType.Text) { Value = metadataToSave == null ? DBNull.Value :
                JsonSerializer.Serialize(metadataToSave, AsyncTaskJsonContext.Default.TaskMetadata) });
            update.Parameters.Add(new NpgsqlParameter("operation", NpgsqlDbType.Text) { Value =
                (object?)recoveredMetadata?.Reconciliation?.ProviderOperationId ?? DBNull.Value });
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1) return false;
        }
        // The API may be on a different replica from the worker. Enlist the signal
        // with the winning transition, even if the provider outcome is indeterminate.
        // A worker finalizing its own claim does not need to interrupt itself.
        if (transition.State == TaskState.Cancelled && transition.ExpectedWorkerId is null)
        {
            if (type == "image_generation")
                await outbox.PublishAsync(new ImageGenerationCancelled
                {
                    TaskId = transition.TaskId, VirtualKeyId = owner, CancelledAt = now,
                    Reason = "Cancelled by user request", CorrelationId = Guid.NewGuid().ToString()
                });
            else if (type == "video_generation")
                await outbox.PublishAsync(new VideoGenerationCancelled
                {
                    RequestId = transition.TaskId, CancelledAt = now,
                    Reason = "User requested cancellation", CorrelationId = transition.TaskId
                });
        }
        if (webhook != null) await outbox.PublishAsync(webhook);
        if (recovery) foreach (var media in transition.RecoveredMedia!) await outbox.PublishAsync(media);
        if (recovery) await outbox.PublishAsync(new AsyncTaskUpdated { TaskId = transition.TaskId,
            State = state.ToString(), Progress = transition.Progress ?? 100, IsCompleted = true });

        // A replacement can fail validation before it reserves, leaving a crashed
        // predecessor's hold. Snapshot under the task lock so a later video retry
        // cannot be included, then release only those attempts after commit.
        string[] unusedAttempts = [];
        if (spend != null && type is ("image_generation" or "video_generation") &&
            providerStarted == null && providerCompleted == null &&
            state is (TaskState.Failed or TaskState.Cancelled or TaskState.TimedOut))
        {
            try
            {
                unusedAttempts = await spend.GetSpendReservationAttemptsAsync(owner, transition.TaskId)
                    .WaitAsync(TimeSpan.FromSeconds(1), cancellationToken) ?? [];
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                logger.LogWarning("Media reservation snapshot unavailable after {FailureType}", ex.GetType().Name);
            }
        }
        await transaction.CommitAsync(cancellationToken);
        if (state == TaskState.Indeterminate && transition.State == TaskState.Cancelled)
            ConduitLLM.Core.Metrics.MediaTaskIdempotencyMetrics.RecordIndeterminate("api_cancellation");
        try { await outbox.FlushOutgoingMessagesAsync(); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // A transport failure cannot undo the commit. Wolverine will retry the
            // durable envelope, and the caller still needs to signal its local worker.
            logger.LogWarning("Terminal dispatch deferred after {FailureType}. The committed envelope remains recoverable",
                ex.GetType().Name);
        }
        // Return the database connection before reservation cleanup reads key membership.
        await connection.CloseAsync();
        try { await cache.RemoveAsync($"{RedisKeys.AsyncTask.Prefix}{transition.TaskId}", CancellationToken.None); }
        catch (Exception) { logger.LogWarning("Terminal task cache invalidation failed for {TaskId}", transition.TaskId); }
        foreach (var attempt in unusedAttempts)
        {
            try { await spend!.ReleaseSpendReservationAsync(owner, transition.TaskId, attempt); }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                logger.LogWarning("Unused media reservation cleanup failed with {FailureType}", ex.GetType().Name);
            }
        }
        if (recovery)
            ConduitLLM.Core.Metrics.MediaTaskIdempotencyMetrics.RecordReconciliation(type, "completed", recoveredMetadata!.Reconciliation!.ProviderCost);
        try
        {
            if (!recovery) await bus.PublishAsync(new AsyncTaskUpdated { TaskId = transition.TaskId, State = state.ToString(),
                Progress = transition.Progress ?? 0, IsCompleted = true }, CancellationToken.None);
        }
        catch (Exception) { logger.LogWarning("Terminal task notification failed for {TaskId}", transition.TaskId); }
        return true;
    }

    private static WebhookDeliveryRequested? CancellationWebhook(string id, string type, string? json, int owner, string? error)
    {
        var metadata = JsonSerializer.Deserialize(json ?? "null", AsyncTaskJsonContext.Default.TaskMetadata);
        if (metadata == null) return null;
        if (metadata.VirtualKeyId != owner) throw new InvalidOperationException("Task callback ownership metadata is inconsistent.");
        var command = MediaGenerationCommandReconstruction.Build(id, type, metadata);
        var url = command.Image?.WebhookUrl ?? command.Video?.WebhookUrl;
        if (string.IsNullOrWhiteSpace(url)) return null;
        object payload;
        if (command.Image is { } image)
            payload = new ImageCompletionWebhookPayload { TaskId = id, Status = "cancelled", ImageUrls = [],
                ImagesGenerated = 0, ImagesRequested = image.Request.N, Model = image.Request.Model ?? "",
                Prompt = image.Request.Prompt, Size = image.Request.Size, ResponseFormat = image.Request.ResponseFormat ?? "url", Error = error };
        else
        {
            var video = command.Video!.ResolveRequest();
            payload = new VideoCompletionWebhookPayload { TaskId = id, Status = "cancelled", Model = video.Model, Prompt = video.Prompt, Error = error };
        }
        return new() { TaskId = id, TaskType = type == "image_generation" ? "image" : "video", VirtualKeyId = owner,
            EventType = WebhookEventType.TaskCancelled, WebhookUrl = url, PayloadJson = WebhookPayloadHelper.SerializePayload(payload, CoreWebhookJsonContext.Default),
            Headers = command.Image?.WebhookHeaders ?? command.Video?.WebhookHeaders, CorrelationId = metadata.CorrelationId ?? id };
    }
}
