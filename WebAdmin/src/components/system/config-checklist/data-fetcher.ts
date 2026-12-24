import { withAdminClient } from '@/lib/client/adminClient';
import { fetchAllModelCosts } from '@/app/model-costs/hooks/useModelCostsApi';
import { enabledRoutes } from './check-functions';
import type { ConfigData } from './types';

// Standalone data fetch function
export async function fetchConfigData(): Promise<ConfigData> {
  // Fetch all required data in parallel
  const [providers, modelMappings, modelCosts] = await Promise.all([
    withAdminClient(client => client.providers.listAll()),
    withAdminClient(client => client.modelMappings.list()),
    fetchAllModelCosts(),
  ]);

  const routedIds = [...new Set(enabledRoutes({ modelMappings, providers }).map(route => route.providerId))];
  const providersWithCredentials = new Set<number>();
  // Limit simultaneous requests for single-use Admin credentials. Gateway requires an
  // enabled credential record even for OAuth providers with no API key value.
  const concurrency = 5;
  for (let index = 0; index < routedIds.length; index += concurrency) {
    await Promise.all(routedIds.slice(index, index + concurrency).map(async providerId => {
      const credentials = await withAdminClient(client => client.providers.listKeys(providerId));
      if (credentials.some(key => key.providerId === providerId && key.isEnabled)) {
        providersWithCredentials.add(providerId);
      }
    }));
  }

  return {
    providers,
    providersWithCredentials,
    modelMappings,
    modelCosts,
  };
}
