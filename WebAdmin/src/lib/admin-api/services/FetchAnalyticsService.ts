import type { FetchBaseApiClient } from '../client/FetchBaseApiClient';
import type { RequestConfig } from '../client/types';
import { readAllPages } from '../client/pagination';
import type {
  RequestLogParams,
} from '../models/analytics';
import type { components } from '@/generated/admin-api';

type RequestLogPage = components['schemas']['PagedResultOfLogRequestDto'];

/**
 * Type-safe Analytics service using the Admin contract transport.
 */
export class FetchAnalyticsService {
  constructor(private readonly client: FetchBaseApiClient) {}

  /**
   * Get paginated request logs
   */
  async getRequestLogs(params?: RequestLogParams, config?: RequestConfig): Promise<RequestLogPage> {
    const query = {
      page: params?.page,
      pageSize: params?.pageSize,
      startDate: params?.startDate,
      endDate: params?.endDate,
      model: params?.model,
      exactModel: params?.model ? true : undefined,
      virtualKeyId: params?.virtualKeyId ? Number(params.virtualKeyId) : undefined,
      status: params?.statusCode,
      statusGroup: params?.statusGroup,
    };

    return this.client.executeContractRead(
      '/v1/admin/analytics/logs',
      (contractClient, options) => contractClient.GET('/v1/admin/analytics/logs', {
        ...options,
        params: { query },
      }),
      config,
    );
  }

  getDistinctModels(config?: RequestConfig): Promise<string[]> {
    return readAllPages<string>(query => this.client.executeContractRead(
      '/v1/admin/analytics/logs/models',
      (client, options) => client.GET('/v1/admin/analytics/logs/models', { ...options, params: { query } }),
      config,
    ), config?.signal);
  }
}
