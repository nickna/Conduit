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
While work continues, the interval grows from one to ten seconds. Polling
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

1. Save the task ID before dismissing **Video outcome unknown** in the
   [queue](../src/app/videos/components/VideoQueue.tsx). The [local history](../src/app/videos/hooks/useVideoStore.ts)
   persists completed, failed and indeterminate tasks. Reloading the page
   loses active tracking.
2. Check the same task with the authenticated `GET` above. A failed read,
   missing result or ten-minute tracking timeout can all leave WebAdmin
   uncertain while Gateway still has a definitive outcome. Stopping the
   monitor does not cancel generation.
3. If the task is still running, keep checking its status. If Gateway reports
   `indeterminate`, follow [media reconciliation](../../docs/operations/indeterminate-media-tasks.md).
   **Never repeat the generation request to recover a status read.**
   The provider may already have accepted the work.

When changing this flow, check [reconnection](../src/lib/client/videoSignalRClient.test.ts)
and [status and cancellation races](../src/lib/gateway-api/__tests__/video-tracking.test.ts).
For other hubs see [Gateway event streams](../../docs/monitoring.md#real-time-event-streams).
