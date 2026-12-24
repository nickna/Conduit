import { createVideoSignalRClient, disconnectVideoSignalRClient } from '@/lib/client/videoSignalRClient';
import type { VideoGenerationResponse, VideoProgressCallbacks, VideoTaskResponse } from './types';

function pollingOptions() {
  const defaults = { initial: 1000, maximum: 10_000, timeout: 600_000 };
  const initial = Number(process.env.NEXT_PUBLIC_VIDEO_POLLING_INTERVAL_MS ?? defaults.initial);
  const maximum = Number(process.env.NEXT_PUBLIC_VIDEO_MAX_POLLING_INTERVAL_MS ?? defaults.maximum);
  const timeout = Number(process.env.NEXT_PUBLIC_VIDEO_POLLING_TIMEOUT_MS ?? defaults.timeout);
  // Browsers convert timeout values to a signed 32-bit integer.
  if (![initial, maximum, timeout].every(ms => Number.isInteger(ms) && ms > 0 && ms <= 2_147_483_647)
    || initial > maximum || initial >= timeout) return defaults;
  return { initial, maximum, timeout };
}

// The cancel button and the prompt can have different client instances after token renewal.
const activeReads = new Map<string, () => Promise<void>>();

export function getVideoReconciler(baseURL: string, taskId: string) {
  return activeReads.get(`${baseURL}/${taskId}`);
}

export function trackVideoTask(
  baseURL: string,
  taskId: string,
  read: (signal: AbortSignal) => Promise<VideoTaskResponse>,
  callbacks: VideoProgressCallbacks,
  signal?: AbortSignal,
): Promise<VideoGenerationResponse | undefined> {
  const key = `${baseURL}/${taskId}`;
  const hub = createVideoSignalRClient(taskId);

  return new Promise((resolve, reject) => {
    let settled = false;
    let reading: AbortController | undefined;
    let timer: ReturnType<typeof setTimeout> | undefined;
    const polling = pollingOptions();
    let delay = polling.initial;
    const deadline = setTimeout(() => unavailable(new Error('Video tracking timed out')), polling.timeout);

    function finish() {
      settled = true;
      if (activeReads.get(key) === poll) activeReads.delete(key);
      clearTimeout(timer);
      clearTimeout(deadline);
      reading?.abort();
      signal?.removeEventListener('abort', abort);
      void disconnectVideoSignalRClient(taskId, hub);
    }

    function unavailable(error: unknown) {
      if (settled) return;
      finish();
      const cause = error instanceof Error ? error : new Error('Video status unavailable');
      reject(cause);
      callbacks.onIndeterminate?.(cause.message);
    }

    function abort() {
      unavailable(new DOMException('Video tracking stopped', 'AbortError'));
    }

    // Only an authenticated status read can decide the outcome. The public hub
    // also uses taskFailed to announce cancellations and cannot disambiguate them.
    function apply(status: VideoTaskResponse) {
      switch (status.status.toLowerCase()) {
        case 'completed':
          if (!status.result) {
            unavailable(new Error('The Gateway returned a completed video without its result.'));
            return;
          }
          finish();
          resolve(status.result);
          callbacks.onCompleted?.(status.result);
          return;
        case 'cancelled':
          finish();
          resolve(undefined);
          callbacks.onCancelled?.();
          return;
        case 'indeterminate':
          finish();
          resolve(undefined);
          callbacks.onIndeterminate?.(status.error ?? 'Provider outcome unknown');
          return;
        case 'failed':
        case 'error':
        case 'timedout':
        case 'timed_out': {
          const message = status.error ?? `Video task ${status.status}`;
          finish();
          reject(new Error(message));
          callbacks.onFailed?.(message, false);
          return;
        }
        case 'queued':
        case 'pending':
        case 'started':
        case 'processing':
        case 'generating':
        case 'running':
          callbacks.onProgress?.({
            percentage: status.progress, status: status.status, message: status.message,
          });
          timer = setTimeout(() => void poll(), delay);
          delay = Math.min(delay * 2, polling.maximum);
          return;
        default:
          unavailable(new Error(`Unrecognized Gateway video status: ${status.status}`));
      }
    }

    async function poll() {
      if (settled) return;
      clearTimeout(timer);
      reading?.abort();
      const current = new AbortController();
      reading = current;
      try {
        const status = await read(current.signal);
        if (!settled && !current.signal.aborted) apply(status);
      } catch (error) {
        // The HTTP layer has already retried transient read failures.
        if (!current.signal.aborted) unavailable(error);
      }
    }

    activeReads.set(key, poll);
    if (signal?.aborted) return abort();
    signal?.addEventListener('abort', abort, { once: true });
    void hub.connect(taskId, undefined, {
      onProgress: update => {
        if (settled) return;
        callbacks.onProgress?.({
          percentage: update.progress ?? 0,
          status: 'processing',
          message: update.message,
        });
      },
      onCompleted: () => void poll(),
      onFailed: () => void poll(),
    }).catch(() => {
      // SignalR is optional. The owned HTTP status read remains authoritative.
    });
    void poll();
  });
}
