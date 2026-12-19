jest.unmock('./videoSignalRClient');

import { HubConnectionBuilder, type HubConnection } from '@microsoft/signalr';
import { EphemeralKeyClient, ephemeralKeyClient } from './ephemeralKeyClient';
import {
  VideoSignalRClient,
  createVideoSignalRClient,
  disconnectVideoSignalRClient,
} from './videoSignalRClient';

describe('task-scoped video SignalR clients', () => {
  afterEach(() => {
    jest.restoreAllMocks();
  });

  it('shares one replacement key across simultaneous rejections of an expired key', async () => {
    const client = new EphemeralKeyClient();
    const mock = jest.spyOn(global, 'fetch');
    mock.mockClear();
    const keyResponse = (key: string) => ({
      ok: true,
      json: async () => ({
        ephemeralKey: key,
        expiresAt: new Date(Date.now() + 900000).toISOString(),
        expiresInSeconds: 900,
        coreApiUrl: 'https://gateway.test',
      }),
    } as Response);
    mock.mockResolvedValueOnce(keyResponse('first')).mockResolvedValueOnce(keyResponse('renewed'));
    await client.getKey();
    const keys = await Promise.all([client.refreshRejectedKey('first'), client.refreshRejectedKey('first')]);
    expect(keys.map(item => item.key)).toEqual(['renewed', 'renewed']);
    expect((await client.refreshRejectedKey('first')).key).toBe('renewed');
    expect(mock).toHaveBeenCalledTimes(2);
  });

  it('subscribes again using the current credential, with only one refresh on expiry', async () => {
    const gatewayApiUrl = 'https://gateway.test';
    jest.spyOn(ephemeralKeyClient, 'getKey')
      .mockResolvedValueOnce({ key: 'initial', gatewayApiUrl })
      .mockResolvedValueOnce({ key: 'stale', gatewayApiUrl });
    const refresh = jest.spyOn(ephemeralKeyClient, 'refreshRejectedKey')
      .mockResolvedValueOnce({ key: 'renewed', gatewayApiUrl });
    const invoke = jest.fn().mockResolvedValueOnce(undefined)
      .mockRejectedValueOnce(new Error('Ephemeral key has expired'))
      .mockResolvedValueOnce(undefined);
    const reconnect = jest.fn<void, [() => void]>();
    const stop = jest.fn().mockResolvedValue(undefined);
    jest.spyOn(HubConnectionBuilder.prototype, 'build').mockReturnValue({
      start: jest.fn().mockResolvedValue(undefined), stop, invoke,
      on: jest.fn(), onreconnecting: jest.fn(), onreconnected: reconnect, onclose: jest.fn(),
    } as unknown as HubConnection);
    const client = new VideoSignalRClient();
    await client.connect('task');
    reconnect.mock.calls[0][0]();
    await new Promise(resolve => setTimeout(resolve, 0));
    expect(invoke.mock.calls).toEqual([
      ['SubscribeToTask', 'task', 'initial'],
      ['SubscribeToTask', 'task', 'stale'],
      ['SubscribeToTask', 'task', 'renewed'],
    ]);
    expect(refresh).toHaveBeenCalledTimes(1);
    await client.disconnect();
    expect(stop).toHaveBeenCalledTimes(1);
  });

  it('does not start a subscription if the task finished during key lookup', async () => {
    jest.spyOn(ephemeralKeyClient, 'getKey').mockResolvedValue({
      key: 'token', gatewayApiUrl: 'https://gateway.test',
    });
    const build = jest.spyOn(HubConnectionBuilder.prototype, 'build');
    const client = new VideoSignalRClient();
    const connecting = client.connect('task');
    await client.disconnect();
    await connecting;
    expect(build).not.toHaveBeenCalled();
  });

  it('disconnects one task without affecting another task client', async () => {
    const disconnect = jest
      .spyOn(VideoSignalRClient.prototype, 'disconnect')
      .mockResolvedValue(undefined);
    const firstClient = createVideoSignalRClient('task-one');
    const secondClient = createVideoSignalRClient('task-two');

    expect(firstClient).not.toBe(secondClient);

    await disconnectVideoSignalRClient('task-one');

    expect(disconnect).toHaveBeenCalledTimes(1);
    expect(disconnect.mock.instances[0]).toBe(firstClient);

    await disconnectVideoSignalRClient('task-two');
    expect(disconnect).toHaveBeenCalledTimes(2);
    expect(disconnect.mock.instances[1]).toBe(secondClient);
  });

  it('does not let stale cleanup disconnect a replacement for the same task', async () => {
    const disconnect = jest
      .spyOn(VideoSignalRClient.prototype, 'disconnect')
      .mockResolvedValue(undefined);
    const staleClient = createVideoSignalRClient('reused-task');
    const replacementClient = createVideoSignalRClient('reused-task');
    disconnect.mockClear();

    await disconnectVideoSignalRClient('reused-task', staleClient);

    expect(disconnect).toHaveBeenCalledTimes(1);
    expect(disconnect.mock.instances[0]).toBe(staleClient);

    await disconnectVideoSignalRClient('reused-task');
    expect(disconnect.mock.instances[1]).toBe(replacementClient);
  });
});
