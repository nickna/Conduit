using ConduitLLM.Configuration.Messaging.Wolverine;
using ConduitLLM.Core.Events;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.EventHandlers;

using Wolverine;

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

        // Recovery and progress notifications use the default queue.
        options.AddEventSubscription<IndeterminateMediaTaskRetryRequested, IndeterminateMediaTaskRetryRequestedHandler>();
        options.AddEventSubscription<IndeterminateMediaTaskRecoveryRequested,
            IndeterminateMediaTaskRecoveryRequestedHandler>();
        options.AddEventSubscription<ImageGenerationProgress, ImageGenerationProgressHandler>();
        options.AddEventSubscription<ImageGenerationCompleted, ImageGenerationCompletedHandler>();
        options.AddEventSubscription<ImageGenerationFailed, ImageGenerationFailedHandler>();
        options.AddEventSubscription<VideoGenerationProgress, VideoGenerationProgressHandler>();
        options.AddEventSubscription<VideoGenerationCompleted, VideoGenerationCompletedHandler>();
        options.AddEventSubscription<VideoGenerationFailed, VideoGenerationFailedHandler>();
    }
}
