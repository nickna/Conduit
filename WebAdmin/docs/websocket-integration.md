# Video progress in WebAdmin

WebAdmin uses SignalR for video progress. [Chat](chat-features.md) uses
the Gateway's JSON and server-sent event responses. For other hubs, see the
[Gateway endpoint map](../../Services/ConduitLLM.Gateway/Program.Endpoints.cs)
and [monitoring guide](../../docs/monitoring.md#real-time-event-streams).

## Follow a task

1. [useEnhancedVideoGeneration](../src/app/videos/hooks/useEnhancedVideoGeneration.ts)
   submits an asynchronous generation through the [Gateway client](GATEWAY_API_BOUNDARY.md).
2. [VideoSignalRClient](../src/lib/client/videoSignalRClient.ts) connects to
   `/hubs/public/video-generation` and calls `SubscribeToTask` with the task ID
   and a short-lived Gateway key. After reconnecting it subscribes again.
3. [Video tracking](../src/lib/gateway-api/video-tracking.ts) polls the
   authenticated status endpoint even when SignalR is connected.
   `taskProgress` updates the display. `taskCompleted` and `taskFailed`
   trigger another status read because cancellation can also produce
   `taskFailed`.
4. Only the authenticated status determines the outcome. If tracking times
   out, a read fails or the result is indeterminate, retain the task ID and
   [reconcile the operation](../../docs/operations/indeterminate-media-tasks.md).
   Never resubmit generation to recover a status read.

**Check status** reads the original task. If the outcome remains unknown,
the card keeps the latest message and lists earlier manual checks for the
current page session.

The tracker reads status immediately, then doubles the delay up to its
maximum. WebAdmin accepts these build-time settings in milliseconds.

| Variable | Default |
| --- | ---: |
| `NEXT_PUBLIC_VIDEO_POLLING_INTERVAL_MS` | 1000 |
| `NEXT_PUBLIC_VIDEO_MAX_POLLING_INTERVAL_MS` | 10000 |
| `NEXT_PUBLIC_VIDEO_POLLING_TIMEOUT_MS` | 600000 |

Use positive integers within the browser timer limit of 2,147,483,647.
The initial delay must be at most the maximum and shorter than the timeout.
Invalid combinations use all three defaults. The timeout ends tracking and
leaves the original task available to check.

Test [reconnection](../src/lib/client/videoSignalRClient.test.ts) and
[status reconciliation](../src/lib/gateway-api/__tests__/video-tracking.test.ts)
when changing this flow.
