import type {
  ProviderDto,
  ModelProviderMappingDto,
  ModelCostDto,
} from '@/lib/admin-api';

export interface CheckResult {
  id: string;
  title: string;
  status: 'success' | 'error' | 'warning';
  message: string;
  details?: string[];
  icon: React.ComponentType<{ size?: number }>;
}

export interface ConfigData {
  providers: ProviderDto[];
  providersWithCredentials: Set<number>;
  modelMappings: ModelProviderMappingDto[];
  modelCosts: ModelCostDto[];
}
