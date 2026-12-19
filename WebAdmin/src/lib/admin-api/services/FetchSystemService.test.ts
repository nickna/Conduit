import type { FetchBaseApiClient } from '../client/FetchBaseApiClient';
import { FetchSystemService } from './FetchSystemService';
import { NotFoundError } from '@/lib/conduit-common';

const mockGetGlobalSetting = jest.fn();
const mockUpdateGlobalSetting = jest.fn();
const mockValidateVirtualKey = jest.fn();
const mockCreateVirtualKey = jest.fn();
const mockDeleteVirtualKey = jest.fn();
const mockListGroups = jest.fn();
const mockCreateGroup = jest.fn();
const mockDeleteGroup = jest.fn();

jest.mock('./FetchSettingsService', () => ({
  FetchSettingsService: jest.fn(() => ({
    getGlobalSetting: mockGetGlobalSetting,
    updateGlobalSetting: mockUpdateGlobalSetting,
  })),
}));

jest.mock('./FetchVirtualKeyService', () => ({
  FetchVirtualKeyService: jest.fn(() => ({
    validate: mockValidateVirtualKey,
    create: mockCreateVirtualKey,
    delete: mockDeleteVirtualKey,
  })),
}));

jest.mock('./FetchVirtualKeyGroupService', () => ({
  FetchVirtualKeyGroupService: jest.fn(() => ({
    listAll: mockListGroups,
    create: mockCreateGroup,
    delete: mockDeleteGroup,
  })),
}));

describe('FetchSystemService.getWebAdminVirtualKey', () => {
  beforeEach(() => {
    jest.clearAllMocks();
    mockGetGlobalSetting.mockRejectedValue(new NotFoundError('not found', { code: 'not_found' }));
    mockListGroups.mockResolvedValue([]);
    mockCreateGroup.mockResolvedValue({ id: 7, externalGroupId: 'webadmin-internal' });
    mockCreateVirtualKey.mockResolvedValue({
      virtualKey: 'vk_webadmin',
      keyInfo: { id: 11 },
    });
    mockUpdateGlobalSetting.mockResolvedValue(undefined);
  });

  it.each(['Budget depleted', 'Key is disabled', 'Key has expired', 'Key not found', 'Internal error'])(
    'preserves the configured key after negative validation (%s)', async errorMessage => {
      mockGetGlobalSetting.mockResolvedValueOnce({ value: 'existing' });
      mockValidateVirtualKey.mockResolvedValueOnce({ isValid: false, errorMessage });
      const service = new FetchSystemService({} as FetchBaseApiClient);
      await expect(service.getWebAdminVirtualKey()).rejects.toThrow();
      expect(mockListGroups).not.toHaveBeenCalled();
      expect(mockCreateVirtualKey).not.toHaveBeenCalled();
      expect(mockUpdateGlobalSetting).not.toHaveBeenCalled();
    }
  );

  it.each(['setting', 'validation', 'groups'])('does not provision when %s lookup fails', async failure => {
    const unavailable = new Error('unavailable');
    if (failure === 'setting') mockGetGlobalSetting.mockRejectedValueOnce(unavailable);
    if (failure === 'validation') {
      mockGetGlobalSetting.mockResolvedValueOnce({ value: 'existing' });
      mockValidateVirtualKey.mockRejectedValueOnce(unavailable);
    }
    if (failure === 'groups') mockListGroups.mockRejectedValueOnce(unavailable);
    const service = new FetchSystemService({} as FetchBaseApiClient);
    await expect(service.getWebAdminVirtualKey()).rejects.toBe(unavailable);
    expect(mockCreateGroup).not.toHaveBeenCalled();
    expect(mockCreateVirtualKey).not.toHaveBeenCalled();
    expect(mockUpdateGlobalSetting).not.toHaveBeenCalled();
  });

  it.each([null, {}, { value: '  ' }])('does not bootstrap on malformed successful lookup %j', async setting => {
    mockGetGlobalSetting.mockResolvedValueOnce(setting);
    const service = new FetchSystemService({} as FetchBaseApiClient);
    await expect(service.getWebAdminVirtualKey()).rejects.toMatchObject({ statusCode: 409 });
    expect(mockListGroups).not.toHaveBeenCalled();
    expect(mockCreateVirtualKey).not.toHaveBeenCalled();
    expect(mockUpdateGlobalSetting).not.toHaveBeenCalled();
  });

  it('shares one cold-start bootstrap across concurrent service instances', async () => {
    const client = {} as FetchBaseApiClient;
    const firstService = new FetchSystemService(client);
    const secondService = new FetchSystemService(client);

    const [firstKey, secondKey] = await Promise.all([
      firstService.getWebAdminVirtualKey(),
      secondService.getWebAdminVirtualKey(),
    ]);

    expect(firstKey).toBe('vk_webadmin');
    expect(secondKey).toBe('vk_webadmin');
    expect(mockCreateGroup).toHaveBeenCalledTimes(1);
    expect(mockCreateVirtualKey).toHaveBeenCalledTimes(1);
    expect(mockUpdateGlobalSetting).toHaveBeenCalledTimes(1);
  });

  it('reuses an existing internal group instead of funding another one', async () => {
    mockListGroups.mockResolvedValue([{ id: 42, externalGroupId: 'webadmin-internal' }]);
    const service = new FetchSystemService({} as FetchBaseApiClient);

    await service.getWebAdminVirtualKey();

    expect(mockCreateGroup).not.toHaveBeenCalled();
    expect(mockCreateVirtualKey).toHaveBeenCalledWith(
      expect.objectContaining({ virtualKeyGroupId: 42 }),
      undefined
    );
  });

  it('looks up the parent ID without bootstrapping an absent key', async () => {
    const service = new FetchSystemService({} as FetchBaseApiClient);
    await expect(service.getWebAdminVirtualKeyId()).resolves.toBeNull();
    mockGetGlobalSetting.mockResolvedValueOnce({ value: 'configured' });
    mockValidateVirtualKey.mockResolvedValueOnce({ isValid: true, virtualKeyId: 42 });
    await expect(service.getWebAdminVirtualKeyId()).resolves.toBe(42);
    expect(mockCreateGroup).not.toHaveBeenCalled();
    expect(mockCreateVirtualKey).not.toHaveBeenCalled();
    expect(mockUpdateGlobalSetting).not.toHaveBeenCalled();
  });

  it('keeps a successfully persisted key after a lost acknowledgement', async () => {
    mockGetGlobalSetting.mockRejectedValueOnce(new NotFoundError('not found', { code: 'not_found' }))
      .mockResolvedValueOnce({ value: 'vk_webadmin' });
    mockUpdateGlobalSetting.mockRejectedValueOnce(new Error('connection reset'));
    const service = new FetchSystemService({} as FetchBaseApiClient);
    await expect(service.getWebAdminVirtualKey()).resolves.toBe('vk_webadmin');
    expect(mockDeleteVirtualKey).not.toHaveBeenCalled();
    expect(mockDeleteGroup).not.toHaveBeenCalled();
  });

  it('loads the winning key and cleans up resources after a settings race', async () => {
    mockGetGlobalSetting
      .mockRejectedValueOnce(new NotFoundError('not found', { code: 'not_found' }))
      .mockResolvedValueOnce({ value: 'vk_winner' });
    mockUpdateGlobalSetting.mockRejectedValueOnce(new Error('setting already exists'));
    mockValidateVirtualKey.mockResolvedValueOnce({ isValid: true });
    const service = new FetchSystemService({} as FetchBaseApiClient);

    const key = await service.getWebAdminVirtualKey();

    expect(key).toBe('vk_winner');
    expect(mockDeleteVirtualKey).toHaveBeenCalledWith('11', undefined);
    expect(mockDeleteGroup).toHaveBeenCalledWith(7, undefined);
  });
});

describe('FetchSystemService diagnostics contracts', () => {
  it('reads expanded service health from the health-status endpoint', async () => {
    const health = {
      overallStatus: 'degraded',
      timestamp: '2026-07-23T18:00:00Z',
      summary: { healthy: 5, degraded: 1, unhealthy: 0, unknown: 0, total: 6 },
      services: [{
        id: 'core-api',
        name: 'Gateway API',
        status: 'degraded',
        instances: [{
          instanceId: 'gateway-a',
          status: 'healthy',
          version: '3.0.0',
          commitSha: 'abc123',
          buildTimestamp: '2026-07-23T17:00:00Z',
        }],
      }],
    };
    const executeContractRead = jest.fn().mockResolvedValue(health);
    const service = new FetchSystemService({
      executeContractRead,
    } as unknown as FetchBaseApiClient);

    await expect(service.getServiceHealth()).resolves.toEqual(health);
    expect(executeContractRead).toHaveBeenCalledWith(
      '/v1/admin/health-status/services',
      expect.any(Function),
      undefined,
    );
  });

  it('invalidates function discovery through the system metadata endpoint', async () => {
    const result = {
      message: 'accepted',
      timestamp: '2026-07-23T18:00:00Z',
    };
    const executeContractOperation = jest.fn().mockResolvedValue(result);
    const service = new FetchSystemService({
      executeContractOperation,
    } as unknown as FetchBaseApiClient);

    await expect(service.invalidateFunctionDiscoveryCache()).resolves.toEqual(result);
    expect(executeContractOperation).toHaveBeenCalledWith(
      '/v1/admin/system-metadata/cache/invalidate-function-discovery',
      'POST',
      expect.any(Function),
      undefined,
    );
  });
});
