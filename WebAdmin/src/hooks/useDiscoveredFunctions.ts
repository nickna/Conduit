import { useQuery } from '@tanstack/react-query';
import { getBrowserGatewayClient } from '@/lib/client/browserGatewayClient';

/** Browser grants come from the Gateway parent key, independent of Admin catalog visibility. */
export function useDiscoveredFunctions(enabled: boolean) {
  return useQuery({
    queryKey: ['gateway-discovery-functions'],
    queryFn: async () => (await getBrowserGatewayClient()).discovery.getFunctions(),
    enabled,
    retry: false,
    staleTime: 0,
    gcTime: 0,
    refetchOnWindowFocus: true,
  });
}
