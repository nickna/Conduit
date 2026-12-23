import { useState, useCallback, useRef } from 'react';
import { useSecurityApi, type IpStats } from '@/hooks/useSecurityApi';
import type { IpFilterDto, IpFilterSettingsDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { notify } from '@/lib/notifications';

export function useIpFilteringData() {
  const [isLoading, setIsLoading] = useState(true);
  const [rules, setRules] = useState<IpFilterDto[]>([]);
  const [stats, setStats] = useState<IpStats | null>(null);
  const [settings, setSettings] = useState<IpFilterSettingsDto | null>(null);
  const latest = useRef(0);
  const { getIpRules } = useSecurityApi();

  const fetchIpRules = useCallback(async () => {
    const request = ++latest.current;
    try {
      setIsLoading(true);
      const [fetchedRules, saved] = await Promise.all([
        getIpRules(),
        withAdminClient(client => client.ipFilters.getSettings()),
      ]);
      if (request !== latest.current) return;
      setRules(fetchedRules);
      setSettings(saved);
      
      // Calculate statistics from the rules data
      const calculatedStats: IpStats = {
        totalRules: fetchedRules.length,
        allowRules: fetchedRules.filter(r => r.filterType === 'whitelist').length,
        blockRules: fetchedRules.filter(r => r.filterType === 'blacklist').length,
        activeRules: fetchedRules.filter(r => r.isEnabled).length,
      };
      setStats(calculatedStats);
    } catch {
      if (request !== latest.current) return;
      setSettings(null);
      setStats(null);
      setRules([]);
      notify.error('Failed to load IP policy and rules');
    } finally {
      if (request === latest.current) setIsLoading(false);
    }
  }, [getIpRules]);

  return {
    isLoading,
    rules,
    settings,
    stats,
    fetchIpRules,
  };
}
