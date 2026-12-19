import { ConduitError, isNotFoundError } from '@/lib/conduit-common';
import type { FetchBaseApiClient } from '../client/FetchBaseApiClient';
import type { components } from '@/generated/admin-api';
import type { RequestConfig } from '../client/types';
import { HttpMethod } from '../client/HttpMethod';
import type {
  SystemInfoDto,
  HealthStatusDto
} from '../models/system';

const WEBADMIN_SETTING_KEY = 'WebAdmin_VirtualKey';
const WEBADMIN_GROUP_EXTERNAL_ID = 'webadmin-internal';
let webAdminVirtualKeyPromise: Promise<string> | null = null;
export type ServiceHealthResponse = components['schemas']['ServiceHealthResponse'];

/**
 * Type-safe System service using native fetch
 */
export class FetchSystemService {
  constructor(private readonly client: FetchBaseApiClient) {}

  /**
   * Get system information
   */
  async getSystemInfo(config?: RequestConfig): Promise<SystemInfoDto> {
    return this.client.executeContractRead(
      '/v1/admin/system-metadata/info',
      (client, options) => client.GET('/v1/admin/system-metadata/info', options),
      config,
    );
  }

  /**
   * Get system health status
   */
  async getHealth(config?: RequestConfig): Promise<HealthStatusDto> {
    return this.client.executeContractRead(
      '/v1/admin/system-metadata/health',
      (client, options) => client.GET('/v1/admin/system-metadata/health', options),
      config,
    );
  }

  /**
   * Invalidates all discovery cache entries
   * @returns Promise with cache invalidation result
   */
  async invalidateDiscoveryCache(config?: RequestConfig): Promise<{ message: string; timestamp: string; note?: string }> {
    return this.client.executeContractOperation(
      '/v1/admin/system-metadata/cache/invalidate-discovery',
      HttpMethod.POST,
      (client, options) => client.POST('/v1/admin/system-metadata/cache/invalidate-discovery', options),
      config,
    );
  }

  /** Gets logical service, dependency, and per-instance health. */
  async getServiceHealth(config?: RequestConfig): Promise<ServiceHealthResponse> {
    return this.client.executeContractRead(
      '/v1/admin/health-status/services',
      (contractClient, options) => contractClient.GET('/v1/admin/health-status/services', options),
      config,
    );
  }

  /** Publishes an invalidation request for cached function tool definitions. */
  async invalidateFunctionDiscoveryCache(
    config?: RequestConfig,
  ): Promise<{ message: string; timestamp: string; note?: string }> {
    return this.client.executeContractOperation(
      '/v1/admin/system-metadata/cache/invalidate-function-discovery',
      HttpMethod.POST,
      (client, options) => client.POST('/v1/admin/system-metadata/cache/invalidate-function-discovery', options),
      config,
    );
  }

  /**
   * Gets or creates the special WebAdmin virtual key.
   * This key is stored unencrypted in GlobalSettings for WebAdmin/TUI access.
   * @returns The actual (unhashed) virtual key value
   */
  async getWebAdminVirtualKey(config?: RequestConfig): Promise<string> {
    webAdminVirtualKeyPromise ??= this.getOrCreateWebAdminVirtualKey(config);

    const currentPromise = webAdminVirtualKeyPromise;
    try {
      return await currentPromise;
    } finally {
      if (webAdminVirtualKeyPromise === currentPromise) {
        webAdminVirtualKeyPromise = null;
      }
    }
  }

  /** Read-only lookup for the operator UI. Never mint or disclose a credential. */
  async getWebAdminVirtualKeyId(config?: RequestConfig): Promise<number | null> {
    const existing = await this.readConfiguredKey(config);
    return existing?.id ?? null;
  }

  private async readConfiguredKey(config?: RequestConfig) {
    const { FetchSettingsService } = await import('./FetchSettingsService');
    const { FetchVirtualKeyService } = await import('./FetchVirtualKeyService');
    const settings = new FetchSettingsService(this.client);
    let setting;
    try {
      setting = await settings.getGlobalSetting(WEBADMIN_SETTING_KEY, config);
    } catch (error) {
      // A proxy or a wrong Admin base URL can also produce a bare HTTP 404.
      if (isNotFoundError(error) && error.context?.code === 'not_found') return null;
      throw error;
    }
    if (typeof setting?.value !== 'string' || !setting.value.trim()) {
      throw new ConduitError('The WebAdmin key setting is empty or malformed. Repair it before continuing.', 409);
    }

    const validation = await new FetchVirtualKeyService(this.client).validate(setting.value, config);
    if (!validation.isValid) {
      switch (validation.errorMessage) {
        case 'Budget depleted':
          throw new ConduitError('The WebAdmin key group needs funds.', 402, 'WEBADMIN_BALANCE');
        case 'Key is disabled':
        case 'Key has expired':
        case 'Key not found':
          throw new ConduitError('The configured WebAdmin key is unavailable. Check its status in Virtual Keys.', 409, 'WEBADMIN_KEY');
        default:
          throw new ConduitError('Admin could not validate the configured WebAdmin key.', 503, 'WEBADMIN_VALIDATION');
      }
    }
    return { value: setting.value, id: validation.virtualKeyId };
  }

  private async getOrCreateWebAdminVirtualKey(config?: RequestConfig): Promise<string> {
    const existing = await this.readConfiguredKey(config);
    if (existing) return existing.value;

    const { FetchSettingsService } = await import('./FetchSettingsService');
    const { FetchVirtualKeyService } = await import('./FetchVirtualKeyService');
    const { FetchVirtualKeyGroupService } = await import('./FetchVirtualKeyGroupService');
    const settingsService = new FetchSettingsService(this.client);
    const virtualKeyService = new FetchVirtualKeyService(this.client);
    const virtualKeyGroupService = new FetchVirtualKeyGroupService(this.client);

    // A failed or incomplete search must never trigger funding a replacement group.
    const groups = await virtualKeyGroupService.listAll(config);
    let group = groups.find(item => item.externalGroupId === WEBADMIN_GROUP_EXTERNAL_ID);
    let createdGroup = false;

    if (!group) {
      group = await virtualKeyGroupService.create({
        groupName: 'WebAdmin Internal Group',
        externalGroupId: WEBADMIN_GROUP_EXTERNAL_ID,
        initialBalance: 1000.00
      }, config);
      createdGroup = true;
      console.warn(`[API] Created WebAdmin virtual key group with ID ${group.id} and $1000 balance`);
    } else {
      console.warn(`[API] Reusing WebAdmin virtual key group with ID ${group.id}`);
    }

    // Create metadata
    const metadata = {
      visibility: 'hidden',
      created: new Date().toISOString(),
      originator: 'WebAdmin API client',
      groupId: group.id
    };

    // Create the virtual key and associate it with the group
    const virtualKeyRequest = {
      keyName: 'WebAdmin Internal Key',
      metadata,
      virtualKeyGroupId: group.id
    } as components['schemas']['CreateVirtualKeyRequestDto'];

    const response = await virtualKeyService.create(virtualKeyRequest, config);

    if (!response.virtualKey) {
      throw new Error('Failed to create virtual key: No key returned');
    }

    // Store the unhashed key in GlobalSettings
    try {
      await settingsService.updateGlobalSetting(
        WEBADMIN_SETTING_KEY,
        response.virtualKey,
        'Virtual key for WebAdmin Gateway API access',
        config,
      );
    } catch (persistError) {
      try {
        const winner = await settingsService.getGlobalSetting(WEBADMIN_SETTING_KEY, config);
        // A lost response can mean our own write was committed.
        if (winner?.value === response.virtualKey) return response.virtualKey;
        if (winner?.value) {
          const validation = await virtualKeyService.validate(winner.value, config);
          if (validation?.isValid) {
            try {
              await virtualKeyService.delete(String(response.keyInfo.id), config);
              if (createdGroup) {
                await virtualKeyGroupService.delete(group.id, config);
              }
            } catch (cleanupError) {
              console.error('[API] Failed to clean up losing WebAdmin bootstrap resources', cleanupError);
            }
            return winner.value;
          }
        }
      } catch {
        // Preserve the original settings write error when no valid winner can be loaded.
      }

      throw persistError;
    }

    console.warn('[API] Created new WebAdmin virtual key and stored in GlobalSettings');
    return response.virtualKey;
  }
}
