using System.Threading.Channels;

using Microsoft.Extensions.Logging;

using StackExchange.Redis;

namespace ConduitLLM.Configuration.Services;

public partial class GlobalSettingsCacheService
{
    // A single reader owns subscription changes after startup. A later outage
    // during a catch-up read must still leave a signal for the next pass.
    private readonly Channel<bool> _reconnects = Channel.CreateBounded<bool>(1);
    private Task _subscriptionRecovery = Task.CompletedTask;
    // Version zero covers a database load made without a confirmed subscription.
    private long _connectionVersion = 1;

    private void OnReload(RedisChannel channel, RedisValue value)
    {
        _ = HandleReloadBroadcastAsync(value.ToString());
    }

    private void OnConnectionFailed(object? sender, ConnectionFailedEventArgs args)
    {
        Interlocked.Increment(ref _connectionVersion);
        // Redis dispatches failure and restore independently. The worker may
        // already have consumed the restore while the versions still matched.
        _reconnects.Writer.TryWrite(true);
    }

    private void OnConnectionRestored(object? sender, ConnectionFailedEventArgs args)
    {
        _reconnects.Writer.TryWrite(true);
    }

    private async Task SubscribeAsync(CancellationToken token)
    {
        // The multiplexer can retain our delegate even when SUBSCRIBE fails.
        // Remove only our callback, then await registration before reading SQL.
        if (_subscriber != null)
            await _subscriber.UnsubscribeAsync(ReloadChannel, OnReload);

        token.ThrowIfCancellationRequested();
        _subscriber = _redis!.GetSubscriber();
        var version = Volatile.Read(ref _connectionVersion);
        await _subscriber.SubscribeAsync(ReloadChannel, OnReload);
        Volatile.Write(ref _subscriptionVersion, version);
    }

    private async Task RecoverSubscriptionAsync()
    {
        var token = _stopping.Token;
        try
        {
            while (true)
            {
                await _reconnects.Reader.ReadAsync(token);
                // Interactive and subscriber sockets can both report restoration.
                // A restore during SUBSCRIBE is covered by its acknowledgement,
                // unless another connection failed in the meantime.
                if (_subscriptionVersion == Volatile.Read(ref _connectionVersion))
                    continue;

                var delay = TimeSpan.FromSeconds(1);
                while (true)
                {
                    await Task.Delay(delay, _timeProvider, token);
                    try
                    {
                        // A failed SQL read alone does not require a new callback.
                        if (_subscriptionVersion != Volatile.Read(ref _connectionVersion))
                            await SubscribeAsync(token);
                        await LoadAllSettingsAsync(token, recoveryOnly: true);
                    }
                    // As in startup recovery, keep the worker alive across provider-specific
                    // failures, but never retry a fatal runtime failure.
                    catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                    {
                        token.ThrowIfCancellationRequested();
                        _logger.LogWarning(ex, "Global settings subscription recovery failed - retrying with bounded backoff");
                        delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 30));
                        continue;
                    }
                    _logger.LogInformation("Global settings reload subscription and snapshot recovered");
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // StopAsync drains this worker before removing the final callback.
        }
    }
}
