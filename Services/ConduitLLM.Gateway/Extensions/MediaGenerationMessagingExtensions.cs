using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.EventHandlers;

using JasperFx;
using JasperFx.CodeGeneration;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace ConduitLLM.Gateway.Extensions;

/// <summary>Media orchestration and notifications consumed by Gateway.</summary>
public static class MediaGenerationMessagingExtensions
{
    public static void AddMediaGenerationSubscriptions(this WolverineOptions options)
    {
        // Requests and cancellations use the tuned image and video queues.
        options.AddEventSubscription<ImageGenerationRequested, ImageGenerationOrchestrator>();
        options.AddEventSubscription<ImageGenerationCancelled, ImageGenerationOrchestrator>();
        options.AddEventSubscription<VideoGenerationRequested, VideoGenerationOrchestrator>();
        options.AddEventSubscription<VideoGenerationCancelled, VideoGenerationOrchestrator>();

        options.Policies.Add(new MediaExecutionPolicy());

        // Recovery and progress notifications use the default queue.
        options.AddEventSubscription<IndeterminateMediaTaskRetryRequested, IndeterminateMediaTaskRetryRequestedHandler>();
        options.AddEventSubscription<IndeterminateMediaTaskRecoveryRequested,
            IndeterminateMediaTaskRecoveryRequestedHandler>();
        options.AddEventSubscription<ImageGenerationProgress, ImageGenerationProgressHandler>();
        options.AddEventSubscription<ImageGenerationCompleted, ImageGenerationCompletedHandler>();
        options.AddEventSubscription<MediaRequestCostRequested, MediaRequestCostRequestedHandler>();
        options.AddEventSubscription<ImageGenerationFailed, ImageGenerationFailedHandler>();
        options.AddEventSubscription<VideoGenerationProgress, VideoGenerationProgressHandler>();
        options.AddEventSubscription<VideoGenerationCompleted, VideoGenerationCompletedHandler>();
        options.AddEventSubscription<VideoGenerationFailed, VideoGenerationFailedHandler>();
    }

    private sealed class MediaExecutionPolicy : IHandlerPolicy
    {
        public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
        {
            // Provider polling can take ten minutes. Leave time to store the result
            // within the 15-minute task lease. Keep the default for cancellation
            // and notification handlers that share these queues.
            foreach (var chain in chains.Where(c => c.MessageType == typeof(ImageGenerationRequested) ||
                                                    c.MessageType == typeof(VideoGenerationRequested)))
                chain.ExecutionTimeoutInSeconds = 12 * 60;

            foreach (var chain in chains.Where(c => c.MessageType == typeof(MediaRequestCostRequested)))
            {
                chain.OnException<Exception>().ScheduleRetry(
                    TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(1),
                    TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15));
            }
        }
    }
}
