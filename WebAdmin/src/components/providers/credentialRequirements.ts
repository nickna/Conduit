import type { ProviderConfigurationDefinition, ProviderSettingField } from '@/lib/admin-api';

export function needsCredentialStep(schema?: ProviderConfigurationDefinition) {
  return schema?.settings.some(field => field.secret) ?? false;
}

export function requiresCredentialField(field: ProviderSettingField, apiKey: string) {
  if (field.required) return true;
  // Bedrock also supports bearer tokens. IAM IDs require the matching secret.
  if (field.key === 'secret_access_key') return /^(AKIA|ASIA)/.test(apiKey.trim());
  if (field.key === 'session_token') return apiKey.trim().startsWith('ASIA');
  return false;
}
