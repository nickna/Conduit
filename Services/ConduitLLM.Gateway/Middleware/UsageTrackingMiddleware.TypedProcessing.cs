using System.Text.Json;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Gateway.UsageTracking;
using ConduitLLM.Gateway.Serialization;
using IVirtualKeyRuntimeService = ConduitLLM.Core.Interfaces.IVirtualKeyRuntimeService;

namespace ConduitLLM.Gateway.Middleware;

public partial class UsageTrackingMiddleware
{
    private async Task ProcessTypedResponseAsync(
        HttpContext context,
        ICostCalculationService costCalculationService,
        IBatchSpendUpdateService batchSpendService,
        IRequestLogRuntimeWriter requestLogService,
        IVirtualKeyRuntimeService virtualKeyService,
        IBillingAuditService billingAuditService,
        IToolCostCalculationService toolCostCalculationService)
    {
        var snapshot = context.GetRequestAccountingSnapshot();
        if (context.Response.StatusCode >= StatusCodes.Status400BadRequest &&
            !HasTypedAccountingEvidence(snapshot))
        {
            await LogBillingDecisionAsync(context, billingAuditService);
            return;
        }

        // A provider can complete and publish aggregate usage before response conversion
        // fails. The client status does not invalidate that evidence or require per-call IDs.

        if (snapshot is null || snapshot.Operation == RequestOperation.Unknown)
        {
            LogMissingUsageData(
                context,
                billingAuditService,
                "Controller did not publish typed accounting evidence",
                "missing_typed_evidence");
            return;
        }

        if (snapshot.Operation == RequestOperation.Function)
        {
            await ProcessTypedFunctionResponseAsync(
                context,
                snapshot,
                batchSpendService,
                requestLogService,
                virtualKeyService,
                billingAuditService);
            return;
        }

        if (snapshot.Operation is RequestOperation.Image or RequestOperation.Video or RequestOperation.Audio)
        {
            await ProcessTypedMediaResponseAsync(
                context,
                snapshot,
                costCalculationService,
                batchSpendService,
                requestLogService,
                virtualKeyService,
                billingAuditService);
            return;
        }

        var evidence = snapshot.ProviderUsage;
        if (evidence is null && snapshot.ProviderCalls.Count == 0 && snapshot.ProviderInvocations?.Count is not > 0)
        {
            LogMissingUsageData(
                context,
                billingAuditService,
                "Controller did not publish provider usage evidence",
                "missing_typed_usage",
                snapshot.RequestedModel);
            return;
        }

        if (snapshot.VirtualKeyId is not int virtualKeyId)
        {
            LogMissingUsageData(
                context,
                billingAuditService,
                "Typed accounting evidence did not contain a Virtual Key identifier",
                "missing_virtual_key",
                evidence?.Model ?? snapshot.RequestedModel);
            return;
        }

        await FinalizeModelUsageAsync(context, snapshot, virtualKeyId, costCalculationService,
            batchSpendService, requestLogService, virtualKeyService, billingAuditService, toolCostCalculationService);
    }

    private async Task ProcessTypedMediaResponseAsync(
        HttpContext context,
        RequestAccountingSnapshot snapshot,
        ICostCalculationService costCalculationService,
        IBatchSpendUpdateService batchSpendService,
        IRequestLogRuntimeWriter requestLogService,
        IVirtualKeyRuntimeService virtualKeyService,
        IBillingAuditService billingAuditService)
    {
        if (snapshot.ProviderUsage is not { } evidence || snapshot.VirtualKeyId is not int virtualKeyId)
        {
            LogMissingUsageData(
                context,
                billingAuditService,
                "Media controller did not publish complete typed accounting evidence",
                "missing_typed_media_usage",
                snapshot.RequestedModel);
            return;
        }

        var providerType = GetProviderLabel(context);
        var usageContext = context.GetUsageContext();
        var mediaType = UsageExtractor.DetermineRequestType(context);
        var metadata = snapshot.MetadataJson ?? JsonSerializer.Serialize(
            usageContext switch
            {
                ImageUsageContext image => new MediaUsageMetadata(
                    "image",
                    ImageCount: evidence.Usage.ImageCount,
                    Quality: image.Quality,
                    Size: image.Size,
                    Style: image.Style),
                VideoUsageContext video => new MediaUsageMetadata(
                    "video",
                    DurationSeconds: evidence.Usage.VideoDurationSeconds,
                    Resolution: evidence.Usage.VideoResolution,
                    Fps: video.Fps,
                    Style: video.Style,
                    PricingParametersUsed: video.PricingParameters?.Keys.ToArray()),
                AudioUsageContext audio => new MediaUsageMetadata(
                    mediaType,
                    AudioDurationSeconds: audio.AudioDurationSeconds,
                    TtsCharacters: audio.TtsCharacters),
                _ => new MediaUsageMetadata(mediaType)
            },
            GatewayInternalJsonContext.Default.MediaUsageMetadata);

        var billingUsage = evidence.Usage.CopyForBilling();
        ProviderUsagePricing.ApplyProviderBillingPolicy(context, billingUsage);
        await ProcessMediaResponseAsync(context, new MediaProcessingContext
        {
            MediaType = mediaType,
            Model = evidence.Model,
            Usage = billingUsage,
            MetadataJson = metadata,
            ProviderType = providerType,
            VirtualKeyId = virtualKeyId,
            LogDetail = "typed accounting evidence",
            BillingDeferred = snapshot.Operation is RequestOperation.Video or RequestOperation.Image &&
                              context.Response.StatusCode == StatusCodes.Status202Accepted
        }, costCalculationService, batchSpendService, requestLogService, virtualKeyService, billingAuditService);
    }

    private async Task ProcessTypedFunctionResponseAsync(
        HttpContext context,
        RequestAccountingSnapshot snapshot,
        IBatchSpendUpdateService batchSpendService,
        IRequestLogRuntimeWriter requestLogService,
        IVirtualKeyRuntimeService virtualKeyService,
        IBillingAuditService billingAuditService)
    {
        if (snapshot.DirectCost is not { } directCost || snapshot.VirtualKeyId is not int virtualKeyId)
        {
            LogMissingUsageData(
                context,
                billingAuditService,
                "Function controller did not publish direct-cost evidence",
                "missing_typed_function_cost",
                snapshot.RequestedModel);
            return;
        }

        var providerType = GetProviderLabel(context);
        var usage = new Usage { PromptTokens = 0, CompletionTokens = 0, TotalTokens = 0 };
        UsageMetrics.UsageTrackingRequests.WithLabels("function", "success").Inc();
        UsageMetrics.UsageTrackingCosts.WithLabels(directCost.OperationName, providerType, "function")
            .Inc(Convert.ToDouble(directCost.ActualCost));

        if (directCost.ActualCost > 0m)
        {
            if (directCost.SpendAlreadySettled || await RecordSpendOrSettleReservationAsync(
                    context,
                    virtualKeyId,
                    directCost.ActualCost,
                    batchSpendService,
                    virtualKeyService))
            {
                LogSuccessfulBilling(
                    context,
                    directCost.OperationName,
                    usage,
                    directCost.ActualCost,
                    providerType,
                    billingAuditService);
            }
        }
        else
        {
            LogZeroCostBilling(
                context,
                directCost.OperationName,
                usage,
                0m,
                providerType,
                billingAuditService);
        }

        await LogRequestAsync(
            context,
            virtualKeyId,
            directCost.OperationName,
            usage,
            directCost.ActualCost,
            requestLogService,
            directCost.MetadataJson);
    }
}
