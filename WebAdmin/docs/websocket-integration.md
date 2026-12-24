# Video progress in WebAdmin

On `/videos`, SignalR supplies progress updates while authenticated Gateway
requests check the task's state. **Only the status read determines the
outcome.** [Chat](chat-features.md) uses JSON or server-sent events. The
[image page](../src/app/images/hooks/useImageStore.ts) waits for an HTTP
result and creates its own local history ID.

## Follow a task

[Video generation](../src/app/videos/hooks/useEnhancedVideoGeneration.ts)
calls the [Gateway client](../src/lib/gateway-api/client.ts). It uses three
[contract routes](../src/lib/api-transport/contract-routes.ts) with different
effects.

| Request | Effect |
| --- | --- |
| `POST /v1/conduit/videos/generations/async` | Starts a billable generation. Keep the returned `task_id`. |
| `GET /v1/conduit/videos/generations/tasks/{taskId}` | Reads the original task with a credential for its owning virtual key. |
| `DELETE /v1/conduit/videos/generations/{taskId}` | Requests cancellation. The client reads status again after success or `409 Conflict` because the worker may have finished first. |

[Tracking](../src/lib/gateway-api/video-tracking.ts) starts polling immediately.
By default, the interval grows from one to ten seconds. Polling
continues even when the hub is connected. A `401` during a status read can
trigger one credential refresh and another read.

The [SignalR client](../src/lib/client/videoSignalRClient.ts) connects to
`/hubs/public/video-generation` and calls `SubscribeToTask` with the task ID
and a short-lived Gateway key. The [hub](../../Services/ConduitLLM.Gateway/Features/Videos/PublicVideoGenerationHub.cs)
verifies that the key belongs to the task's owner. The client subscribes
again on reconnect. A failed subscription leaves polling in place.

- `taskProgress` updates the display.
- `taskCompleted` and `taskFailed` trigger a fresh status read. Gateway also
  uses `taskFailed` for cancellation.

## Recover a video task

1. **Before reloading an active task**, keep the same browser profile and
   site data. Once Gateway returns the task ID, [local history](../src/app/videos/hooks/useVideoStore.ts)
   saves it automatically without the prompt or input media. For a separate
   copy, open the browser's Network panel while tracking is active and copy
   only the ID from the end of a `GET …/tasks/{taskId}` request. Keep
   credentials and request headers private.
2. **After a reload**, live tracking stops. The [queue](../src/app/videos/components/VideoQueue.tsx)
   restores outstanding IDs under **Video outcome unknown**. The same card
   can appear without a reload after a failed read, missing result or timeout.
   Save the displayed ID and choose **Check status**. If local history is
   unavailable, use the saved ID with the authenticated `GET` above.
3. If the task is running, check again later. Stopping the monitor does
   not cancel generation. If Gateway reports `indeterminate`, follow
   [media reconciliation](../../docs/operations/indeterminate-media-tasks.md).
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
when changing this flow. Check [reload recovery](../src/app/videos/components/__tests__/VideoRecovery.test.tsx)
as well. For other hubs see [Gateway event streams](../../docs/monitoring.md#real-time-event-streams).
