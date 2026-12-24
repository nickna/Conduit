import type { VirtualKeyDto } from '@/lib/admin-api';

export function keyStatus(key: Pick<VirtualKeyDto, 'isEnabled' | 'expiresAt'>, now = Date.now()) {
  if (!key.isEnabled) return 'Disabled';
  if (key.expiresAt && Date.parse(key.expiresAt) < now) return 'Expired';
  return 'Active';
}

export function localExpiry(expiresAt?: string | null) {
  if (!expiresAt) return '';
  const date = new Date(expiresAt);
  return new Date(date.getTime() - date.getTimezoneOffset() * 60_000).toISOString().slice(0, 19);
}

export function expiryIso(value: string) {
  return value ? new Date(value).toISOString() : null;
}
