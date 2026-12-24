import { needsCredentialStep } from './credentialRequirements';
import { useRouter } from 'next/navigation';
import { notify } from '@/lib/notifications';
import { withAdminClient } from '@/lib/client/adminClient';
import {
  ApiKeyTestResult,
  type ProviderConfigurationDefinition,
  type ProviderSettingField,
  type ProviderType
} from '@/lib/admin-api';
import type { ProviderFormData, ProviderFormLogicResult } from './ProviderFormLogic';

interface UseProviderFormHandlersParams {
  mode: 'add' | 'edit';
  providerId?: number;
  logic: ProviderFormLogicResult;
}

function customEndpoint(value: string | undefined) {
  const trimmed = value?.trim();
  return trimmed === '' ? undefined : trimmed;
}

// Admin merges settings by key. Send just edited fields, including intentional
// blanks, which the adapter resolves to its defaults. Never resend hidden fields.
function collectSettings(
  values: ProviderFormData,
  fields: ProviderSettingField[],
  original?: Record<string, string>,
): Record<string, string> | undefined {
  const result: Record<string, string> = {};
  for (const field of fields) {
    const raw = values.settings[field.key]?.trim() ?? '';
    if (raw !== (original?.[field.key]?.trim() ?? '')) result[field.key] = raw;
  }
  return Object.keys(result).length > 0 ? result : undefined;
}

/**
 * Validates declared settings; returns a map of form-path -> error message.
 *
 * Required-ness is only enforced on create. An existing provider may legitimately carry no settings
 * because its identifier is embedded in a raw base URL (the dual-read path), so blocking an edit on
 * a missing value would be stricter than the backend, which decides by re-resolving the base URL.
 */
function validateSettings(
  values: ProviderFormData,
  fields: ProviderSettingField[],
  mode: 'add' | 'edit'
): Record<string, string> {
  const errors: Record<string, string> = {};
  if (fields.some(f => f.key === 'batch_admission')) {
    const models = (values.settings.batch_models ?? '').split(/[,\n\r]/).map(v => v.trim()).filter(Boolean);
    if (values.settings.batch_admission === 'enabled' && models.length === 0)
      errors['settings.batch_models'] = 'List at least one exact upstream model ID to enable new batches.';
    else if (models.some(id => /[\s*]/.test(id)))
      errors['settings.batch_models'] = 'Use exact model IDs without whitespace or wildcards.';
  }
  for (const field of fields) {
    const raw = values.settings?.[field.key]?.trim() ?? '';
    if (!raw) {
      if (field.required && mode === 'add') {
        errors[`settings.${field.key}`] = `${field.label} is required`;
      }
      continue;
    }
    if (field.validationRegexSource) {
      try {
        if (!new RegExp(field.validationRegexSource).test(raw)) {
          errors[`settings.${field.key}`] = `${field.label} is not in the expected format`;
        }
      } catch {
        // Ignore a malformed regex source rather than blocking submission.
      }
    }
  }
  return errors;
}

function validateProviderConfiguration(
  values: ProviderFormData,
  configuration: ProviderConfigurationDefinition | undefined,
  mode: 'add' | 'edit'
): Record<string, string> {
  const errors: Record<string, string> = {};
  if (mode === 'add' && !needsCredentialStep(configuration) && configuration?.requiresApiKey !== false && !values.apiKey.trim()) {
    errors.apiKey = 'API key is required';
  }
  if (configuration?.requiresEndpoint && !values.apiEndpoint?.trim()) {
    errors.apiEndpoint = 'API endpoint is required';
  }
  return errors;
}

export function useProviderFormHandlers({ mode, providerId, logic }: UseProviderFormHandlersParams) {
  const router = useRouter();
  const {
    form,
    setIsSubmitting,
    setIsTesting,
    setTestResult,
    availableProviders,
    settingFields,
    providerConfiguration,
  } = logic;
  const setupInKeys = mode === 'add' && needsCredentialStep(providerConfiguration);
  const savedConnectionChanged = mode === 'edit' && (form.isDirty('apiEndpoint') || form.isDirty('settings'));

  const handleSubmit = async (values: ProviderFormData) => {
    setIsSubmitting(true);
    try {
      const errors = {
        ...validateProviderConfiguration(values, providerConfiguration, mode),
        ...validateSettings(values, settingFields, mode),
      };
      if (Object.keys(errors).length > 0) {
        Object.entries(errors).forEach(([path, message]) => form.setFieldError(path, message));
        return;
      }

      if (mode === 'add') {
        let providerName = values.providerName.trim();
        if (!providerName) {
          const selectedProvider = availableProviders.find(p => p.value === values.providerType);
          providerName = selectedProvider?.label ?? 'Unknown Provider';
        }

        // First create the provider without the API key
        const providerPayload = {
          providerType: values.providerType as ProviderType,
          providerName: providerName,
          baseUrl: customEndpoint(values.apiEndpoint),
          settings: collectSettings(values, settingFields),
          isEnabled: values.isEnabled,
          trustProviderReportedCosts: values.trustProviderReportedCosts,
          providerCostMarkupMultiplier: values.providerCostMarkupMultiplier,
        };

        const createdProvider = await withAdminClient(client => 
          client.providers.create(providerPayload)
        );

        if (setupInKeys) {
          notify.success('Provider created. Add the required credential in Manage Keys to finish setup.');
          router.push(`/llm-providers/${createdProvider.id}/keys`);
          return;
        }

        if (providerConfiguration?.requiresApiKey !== false && values.apiKey) {
          try {
            await withAdminClient(client =>
              client.providers.createKey(createdProvider.id, {
                apiKey: values.apiKey,
                keyName: 'Primary Key',
                isPrimary: true,
                isEnabled: true,
              })
            );
          } catch {
            notify.warning('Provider created. Check Manage Keys to verify whether the API key was saved before adding another.');
            router.push(`/llm-providers/${createdProvider.id}/keys`);
            return;
          }
          notify.success('Provider and API key created successfully');
        } else {
          notify.success('Provider created successfully');
        }
      } else {
        // Edit mode - Note: API keys cannot be updated here, only through the keys management page
        const settings = collectSettings(values, settingFields, logic.initialFormValues.settings);
        const payload = {
          ...(form.isDirty('providerName') && { providerName: values.providerName.trim() }),
          ...(form.isDirty('apiEndpoint') && { baseUrl: customEndpoint(values.apiEndpoint) ?? null }),
          ...(settings && { settings }),
          ...(form.isDirty('isEnabled') && { isEnabled: values.isEnabled }),
          ...(form.isDirty('trustProviderReportedCosts') && { trustProviderReportedCosts: values.trustProviderReportedCosts }),
          ...(form.isDirty('providerCostMarkupMultiplier') && { providerCostMarkupMultiplier: values.providerCostMarkupMultiplier }),
        };

        await withAdminClient(client => 
          client.providers.update(providerId as number, payload)
        );

        notify.success('Provider updated successfully');
      }
      
      router.push('/llm-providers');
    } catch (error) {
      const errorMessage = error instanceof Error ? error.message : `Failed to ${mode} provider`;
      
      notify.error(errorMessage);
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleTestConnection = async () => {
    if (setupInKeys || savedConnectionChanged) return;
    const testedValues = form.getValues();
    const validation = form.validate();
    if (validation.hasErrors) {
      return;
    }

    const errors = {
      ...validateProviderConfiguration(form.values, providerConfiguration, mode),
      ...validateSettings(form.values, settingFields, mode),
    };
    if (Object.keys(errors).length > 0) {
      Object.entries(errors).forEach(([path, message]) => form.setFieldError(path, message));
      return;
    }

    setIsTesting(true);
    setTestResult(null);

    try {
      let result;

      if (mode === 'add') {
        result = await withAdminClient(client =>
          client.providers.testConfig({
            providerType: form.values.providerType as ProviderType,
            apiKey: form.values.apiKey,
            baseUrl: customEndpoint(form.values.apiEndpoint),
            settings: collectSettings(form.values, settingFields),
          })
        );
      } else {
        result = await withAdminClient(client => 
          client.providers.testConnectionById(providerId as number)
        );
      }
      
      // Handle response format with proper enum comparison
      const isSuccess = result.result === ApiKeyTestResult.SUCCESS;

      if (testedValues !== form.getValues()) return;
      setTestResult({
        success: isSuccess,
        message: result.message ?? (isSuccess ? 'Connection successful' : 'Connection failed'),
      });
    } catch {
      if (testedValues !== form.getValues()) return;
      setTestResult({
        success: false,
        message: 'Failed to test connection',
      });
    } finally {
      setIsTesting(false);
    }
  };

  const handleBack = () => {
    router.push('/llm-providers');
  };

  const handleCancel = () => {
    router.push('/llm-providers');
  };

  return {
    setupInKeys,
    savedConnectionChanged,
    handleSubmit,
    handleTestConnection,
    handleBack,
    handleCancel,
  };
}
