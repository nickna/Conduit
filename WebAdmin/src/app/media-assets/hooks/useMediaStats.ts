import { useQuery } from '@tanstack/react-query';
import { withAdminClient } from '@/lib/client/adminClient';

export function useMediaStats() {
  return useQuery({
    queryKey: ['media-stats'],
    queryFn: () => withAdminClient(client => client.media.getMediaStats('overall')),
  });
}
