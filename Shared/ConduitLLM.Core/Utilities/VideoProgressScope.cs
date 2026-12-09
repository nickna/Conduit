using ConduitLLM.Core.Interfaces;

namespace ConduitLLM.Core.Utilities;

/// <summary>Flows one video job's callback through decorators, polling and credential retries.</summary>
internal sealed class VideoProgressScope : IDisposable
{
    private static readonly AsyncLocal<VideoProgressScope?> Current = new();
    private readonly VideoProgressScope? _previous;
    private volatile Func<string, string, int, Task>? _callback;

    public static Func<string, string, int, Task>? Callback => Current.Value?._callback;

    public VideoProgressScope(Func<string, string, int, Task> callback)
    {
        _previous = Current.Value;
        _callback = callback;
        Current.Value = this;
    }

    public static void ConfigureClient(ILLMClient client)
    {
        // A legacy provider may keep its delegate on the instance for its lifetime.
        // Route each poll in its own job context without retaining the job on that instance.
        if (Callback is not null &&
            client.FindInChain<IVideoProgressCallbackClient>() is { } progressClient and not IScopedVideoProgressClient)
            progressClient.SetProgressCallback(ReportProgressAsync);
    }

    private static Task ReportProgressAsync(string taskId, string status, int percentage) =>
        Callback?.Invoke(taskId, status, percentage) ?? Task.CompletedTask;

    public void Dispose()
    {
        // A poller may have captured this execution context before its job finished.
        _callback = null;
        Current.Value = _previous;
    }
}
