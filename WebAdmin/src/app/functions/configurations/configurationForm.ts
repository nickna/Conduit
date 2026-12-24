import { jsonMergePatch, parseJsonObject } from '@/lib/utils/jsonMergePatch';
import {
  FunctionExecutionMode, FunctionProviderType, FunctionPurpose,
  type FunctionConfigurationDto, type CreateFunctionConfigurationDto, type UpdateFunctionConfigurationDto,
} from '../types';

export function initialConfiguration(providerType: FunctionProviderType = FunctionProviderType.Exa): CreateFunctionConfigurationDto {
  return {
    configurationName: '',
    providerType,
    purpose: FunctionPurpose.Search,
    description: '',
    defaultExecutionMode: FunctionExecutionMode.Synchronous,
    timeoutSeconds: 30,
    isEnabled: true,
    baseUrl: '',
    providerSettings: '',
    parameterSchema: '',
  };
}

export function validateConfiguration(draft: CreateFunctionConfigurationDto, requiresUrl: boolean) {
  if (!draft.configurationName.trim()) return 'Enter a configuration name.';
  if (requiresUrl) {
    const url = draft.baseUrl?.trim() ?? '';
    if (!URL.canParse(url) || !['https:', 'http:'].includes(new URL(url).protocol)) {
      return 'Enter an HTTP or HTTPS server URL.';
    }
  }
  if (draft.timeoutSeconds !== undefined &&
      (!Number.isInteger(draft.timeoutSeconds) || draft.timeoutSeconds < 1 || draft.timeoutSeconds > 3600)) {
    return 'Enter a whole number of seconds between 1 and 3600.';
  }
  for (const key of ['providerSettings', 'parameterSchema'] as const) {
    try {
      parseJsonObject(draft[key] ?? '');
    } catch {
      return key === 'providerSettings' ? 'Provider settings must be a JSON object.' : 'Parameter schema must be a JSON object.';
    }
  }
  return null;
}

export function configurationChanges(
  original: FunctionConfigurationDto, draft: CreateFunctionConfigurationDto,
): UpdateFunctionConfigurationDto {
  const patch: UpdateFunctionConfigurationDto = {};
  if (draft.configurationName !== original.configurationName) patch.configurationName = draft.configurationName.trim();
  if (draft.purpose !== original.purpose) patch.purpose = draft.purpose;
  if (draft.description !== (original.description ?? '')) patch.description = draft.description;
  if (draft.timeoutSeconds !== (original.timeoutSeconds ?? undefined)) patch.timeoutSeconds = draft.timeoutSeconds;
  if (draft.isEnabled !== original.isEnabled) patch.isEnabled = draft.isEnabled;
  if (draft.defaultExecutionMode !== original.defaultExecutionMode) patch.defaultExecutionMode = draft.defaultExecutionMode;
  if (draft.baseUrl !== (original.baseUrl ?? '')) patch.baseUrl = draft.baseUrl?.trim();
  for (const key of ['providerSettings', 'parameterSchema'] as const) {
    const changes = jsonMergePatch(parseJsonObject(original[key] ?? ''), parseJsonObject(draft[key] ?? ''));
    if (Object.keys(changes).length) patch[key] = JSON.stringify(changes);
  }
  return patch;
}
