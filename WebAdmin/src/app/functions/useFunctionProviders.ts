import { useQuery } from '@tanstack/react-query';
import { useAdminClient } from '@/lib/client/adminClient';
import { getFunctionProviderMetadata, type FunctionProviderType } from './types';

/** Keep legacy providers readable, but only offer implemented clients for new resources. */
export function useFunctionProviders(providerType: FunctionProviderType, editing: boolean) {
  const { executeWithAdmin } = useAdminClient();
  const query = useQuery({
    queryKey: ['function-providers'],
    queryFn: ({ signal }) => executeWithAdmin(client => client.functionConfigurations.getSupportedProviders({ signal })),
  });
  const selected = query.data?.find(p => p.providerType === providerType);
  const options = (query.data ?? []).flatMap(provider => {
    const metadata = provider.providerType && getFunctionProviderMetadata(provider.providerType);
    return metadata ? [{ value: metadata.value, label: metadata.label }] : [];
  });
  if (editing && !selected) {
    options.push({ value: providerType, label: getFunctionProviderMetadata(providerType)?.label ?? providerType });
  }
  return { ...query, options, selected };
}
