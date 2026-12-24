import { GatewayClient } from '../client';
import type { VideoProgressCallbacks } from '../types';
import {
  createVideoSignalRClient,
  disconnectVideoSignalRClient,
  type VideoSignalRClient,
} from '@/lib/client/videoSignalRClient';

function json(body: unknown, status = 200): Response {
  return {
    ok: status >= 200 && status < 300,
    status,
    headers: new Headers({ 'content-type': 'application/json' }),
    text: async () => JSON.stringify(body),
  } as Response;
}

const created = (task_id = 'a') => json({ task_id, status: 'pending' }, 202);
const progress = (status: string, task_id = 'a') => json({ task_id, status, progress: 50 });
const video = { created: 2, data: [{ url: 'video.mp4' }] };
const completed = (task_id = 'a') => json({ task_id, status: 'completed', result: video });
const callbacks = () => ({
  onProgress: jest.fn(), onCompleted: jest.fn(), onFailed: jest.fn(),
  onCancelled: jest.fn(), onIndeterminate: jest.fn(),
} satisfies VideoProgressCallbacks);
const config = { apiKey: 'initial', baseURL: 'https://gateway.test', retries: 0 };
const generate = (client: GatewayClient, events: VideoProgressCallbacks) =>
  client.videos.generateWithProgress({ model: 'model', prompt: 'sunset' }, events);

function firstSubscription() {
  const hub = jest.mocked(createVideoSignalRClient).mock.results[0].value as jest.Mocked<VideoSignalRClient>;
  return hub.connect.mock.calls[0][2];
}

describe('owned Gateway video tasks', () => {
  const fetchMock = jest.mocked(global.fetch);
  beforeEach(() => {
    jest.useFakeTimers();
    jest.clearAllMocks();
    fetchMock.mockReset();
  });
  afterEach(() => {
    jest.useRealTimers();
  });

  it.each([
    { interval: '500', max: '800', timeout: '2500', expected: [500, 800, 800], deadline: 2500 },
    { interval: 'bad', max: '0', timeout: '1', expected: [1000, 2000], deadline: 600_000 },
    { interval: '500', max: '300', timeout: '100', expected: [1000, 2000], deadline: 600_000 },
  ])('uses validated polling options ($interval, $max, $timeout) for reads only',
    async ({ interval, max, timeout, expected, deadline }) => {
      const env = jest.replaceProperty(process, 'env', {
        ...process.env,
        NEXT_PUBLIC_VIDEO_POLLING_INTERVAL_MS: interval,
        NEXT_PUBLIC_VIDEO_MAX_POLLING_INTERVAL_MS: max,
        NEXT_PUBLIC_VIDEO_POLLING_TIMEOUT_MS: timeout,
      });
      try {
        fetchMock.mockResolvedValueOnce(created()).mockResolvedValue(progress('processing'));
        const events = callbacks();
        const { result } = await generate(new GatewayClient(config), events);
        const rejected = expect(result).rejects.toThrow('Video tracking timed out');
        await jest.advanceTimersByTimeAsync(0);
        let elapsed = 0;
        for (const [index, delay] of expected.entries()) {
          await jest.advanceTimersByTimeAsync(delay - 1);
          expect(events.onProgress).toHaveBeenCalledTimes(index + 1);
          await jest.advanceTimersByTimeAsync(1);
          expect(events.onProgress).toHaveBeenCalledTimes(index + 2);
          elapsed += delay;
        }
        await jest.advanceTimersByTimeAsync(deadline - elapsed - 1);
        expect(events.onIndeterminate).not.toHaveBeenCalled();
        await jest.advanceTimersByTimeAsync(1);
        await rejected;
        expect(events.onIndeterminate).toHaveBeenCalledTimes(1);
        expect(fetchMock.mock.calls.filter(([request]) => (request as Request).method === 'POST')).toHaveLength(1);
        expect(jest.getTimerCount()).toBe(0);
      } finally {
        env.restore();
      }
    });

  it.each([204, 409])('reconciles DELETE %i, ignoring obsolete reads and notifications', async (status) => {
    let release!: (response: Response) => void;
    const oldRead = new Promise<Response>(resolve => { release = resolve; });
    fetchMock.mockResolvedValueOnce(created()).mockReturnValueOnce(oldRead)
      .mockResolvedValueOnce(json({}, status))
      .mockResolvedValueOnce(status === 204 ? progress('cancelled') : completed());
    const events = callbacks();
    const { result } = await generate(new GatewayClient(config), events);
    const handlers = firstSubscription();

    // A different browser client can issue DELETE after a credential refresh.
    await new GatewayClient(config).videos.cancelTask('a');
    await expect(result).resolves.toEqual(status === 204 ? undefined : video);
    release(progress('processing'));
    handlers?.onProgress?.({ taskId: 'a', status: 'started' });
    handlers?.onFailed?.('late');
    await jest.advanceTimersByTimeAsync(10_000);
    expect(events.onCancelled).toHaveBeenCalledTimes(status === 204 ? 1 : 0);
    expect(events.onCompleted).toHaveBeenCalledTimes(status === 409 ? 1 : 0);
    expect(events.onProgress).not.toHaveBeenCalled();
    expect(events.onFailed).not.toHaveBeenCalled();
    expect(fetchMock.mock.calls.map(([r]) => (r as Request).method)).toEqual(['POST', 'GET', 'DELETE', 'GET']);
    expect(disconnectVideoSignalRClient).toHaveBeenCalledTimes(1);
    expect(jest.getTimerCount()).toBe(0);
  });

  it('confirms a pushed failure through the owner endpoint and stops on an indeterminate outcome', async () => {
    fetchMock.mockResolvedValueOnce(created()).mockResolvedValueOnce(progress('processing'))
      .mockResolvedValueOnce(json({ task_id: 'a', status: 'indeterminate', error: 'Provider outcome unknown' }));
    const events = callbacks();
    const { result } = await generate(new GatewayClient(config), events);
    await jest.advanceTimersByTimeAsync(0);
    firstSubscription()?.onFailed?.('Cancelled by user');
    await expect(result).resolves.toBeUndefined();
    expect(events.onIndeterminate).toHaveBeenCalledWith('Provider outcome unknown');
    expect(events.onFailed).not.toHaveBeenCalled();
    expect(events.onCancelled).not.toHaveBeenCalled();
    expect(jest.getTimerCount()).toBe(0);
  });

  it('recovers from an expired key once while polling without SignalR', async () => {
    jest.mocked(createVideoSignalRClient).mockReturnValueOnce({
      connect: jest.fn().mockRejectedValue(new Error('offline')),
    } as unknown as VideoSignalRClient);
    const refreshApiKey = jest.fn().mockResolvedValue('renewed');
    const client = new GatewayClient({ ...config, refreshApiKey });
    fetchMock.mockResolvedValueOnce(created()).mockResolvedValueOnce(json({}, 401))
      .mockResolvedValueOnce(progress('processing')).mockResolvedValueOnce(completed());
    const events = callbacks();
    const { result } = await generate(client, events);
    await jest.advanceTimersByTimeAsync(1_000);
    await expect(result).resolves.toEqual(video);
    expect(refreshApiKey).toHaveBeenCalledTimes(1);
    expect(fetchMock.mock.calls.map(([r]) => (r as Request).headers.get('authorization'))).toEqual([
      'Bearer initial', 'Bearer initial', 'Bearer renewed', 'Bearer renewed',
    ]);
    expect(events.onProgress).toHaveBeenCalledTimes(1);
    expect(events.onCompleted).toHaveBeenCalledTimes(1);
    expect(disconnectVideoSignalRClient).toHaveBeenCalledTimes(1);
  });

  it.each([401, 403, 404])('stops after persistent HTTP %i without resubmitting', async (status) => {
    const refreshApiKey = jest.fn().mockResolvedValue('renewed');
    const client = new GatewayClient({ ...config, refreshApiKey });
    fetchMock.mockResolvedValueOnce(created()).mockResolvedValue(json({ error: 'unavailable' }, status));
    const events = callbacks();
    const { result } = await generate(client, events);
    await expect(result).rejects.toMatchObject({ statusCode: status });
    expect(refreshApiKey).toHaveBeenCalledTimes(status === 401 ? 1 : 0);
    expect(fetchMock).toHaveBeenCalledTimes(status === 401 ? 3 : 2);
    expect(events.onIndeterminate).toHaveBeenCalledTimes(1);
    expect(jest.getTimerCount()).toBe(0);
  });

  it('settles independent tasks once and never repeats generation', async () => {
    const client = new GatewayClient(config);
    fetchMock.mockResolvedValueOnce(created()).mockResolvedValueOnce(progress('queued'))
      .mockResolvedValueOnce(created('b')).mockResolvedValueOnce(progress('processing', 'b'))
      .mockResolvedValueOnce(progress('failed')).mockResolvedValueOnce(completed('b'));
    const a = callbacks();
    const b = callbacks();
    const first = await generate(client, a);
    const second = await generate(client, b);
    const failure = expect(first.result).rejects.toThrow('failed');
    await jest.advanceTimersByTimeAsync(1_000);
    await failure;
    await expect(second.result).resolves.toEqual(video);
    expect(a.onFailed).toHaveBeenCalledTimes(1);
    expect(b.onCompleted).toHaveBeenCalledTimes(1);
    expect(disconnectVideoSignalRClient).toHaveBeenCalledTimes(2);
    expect(fetchMock.mock.calls.filter(([r]) => (r as Request).method === 'POST')).toHaveLength(2);
    expect(jest.getTimerCount()).toBe(0);
  });

  it('cleans up an aborted monitor without pretending the provider cancelled', async () => {
    const abort = new AbortController();
    const events = callbacks();
    const client = new GatewayClient(config);
    fetchMock.mockResolvedValueOnce(created()).mockResolvedValueOnce(progress('started'));
    const { result } = await client.videos.generateWithProgress(
      { model: 'model', prompt: 'sunset' }, events, { signal: abort.signal },
    );
    await jest.advanceTimersByTimeAsync(0);
    abort.abort();
    await expect(result).rejects.toMatchObject({ name: 'AbortError' });
    expect(events.onIndeterminate).toHaveBeenCalledTimes(1);
    expect(events.onCancelled).not.toHaveBeenCalled();
    expect(disconnectVideoSignalRClient).toHaveBeenCalledTimes(1);
    expect(jest.getTimerCount()).toBe(0);
  });
});
