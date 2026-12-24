import type { components } from '@/generated/admin-api';

export type FilterType = 'whitelist' | 'blacklist';

export interface IpFilterDto {
  id: number;
  name: string;
  ipAddressOrCidr: string;
  filterType: FilterType;
  isEnabled: boolean;
  description?: string;
  createdAt: string;
  updatedAt: string;
  createdBy?: string;
  updatedBy?: string;
  virtualKeyId?: number | null;
}

export interface CreateIpFilterDto {
  name: string;
  ipAddressOrCidr: string;
  filterType: FilterType;
  isEnabled?: boolean;
  description?: string;
  virtualKeyId?: number | null;
}

export interface UpdateIpFilterDto {
  name?: string;
  ipAddressOrCidr?: string;
  filterType?: FilterType;
  isEnabled?: boolean;
  description?: string;
}

export type IpFilterSettingsDto = components['schemas']['IpFilterSettingsDto'];

export interface IpCheckResult {
  isAllowed: boolean;
  deniedReason?: string | null;
}
