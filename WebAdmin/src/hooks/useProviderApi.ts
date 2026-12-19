'use client';

import { useQuery } from '@tanstack/react-query';

import { withAdminClient } from '@/lib/client/adminClient';

// React Query hook for fetching providers
export function useProviders() {
  const { data: providers, isLoading, error, refetch } = useQuery({
    queryKey: ['providers'],
    queryFn: ({ signal }) => withAdminClient(client => client.providers.listAll({ signal })),
  });

  return {
    providers: providers ?? [],
    isLoading,
    error,
    refetch,
  };
}
