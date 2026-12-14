import type {
  ProviderDto,
  ProviderKeyCredentialDto,
  ModelProviderMappingDto,
  ModelCostDto,
  GlobalSettingDto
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
  allProviderKeys: ProviderKeyCredentialDto[];
  modelMappings: ModelProviderMappingDto[];
  modelCosts: ModelCostDto[];
  settings: GlobalSettingDto[];
}
