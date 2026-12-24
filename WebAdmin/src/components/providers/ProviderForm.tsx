'use client';

import {
  Container,
  Paper,
  Title,
  Text,
  TextInput,
  Textarea,
  Button,
  Group,
  Select,
  PasswordInput,
  Alert,
  Anchor,
  Divider,
  Stack,
  Card,
  Badge,
  LoadingOverlay,
  ThemeIcon,
  Switch,
  NumberInput,
} from '@mantine/core';
import { IconAlertCircle, IconInfoCircle, IconCircleCheck, IconArrowLeft, IconServer, IconSparkles, IconEdit } from '@tabler/icons-react';
import { useProviderFormLogic } from './ProviderFormLogic';
import { useProviderFormHandlers } from './ProviderFormHandlers';

interface ProviderFormProps {
  mode: 'add' | 'edit';
  providerId?: number;
}

export function ProviderForm({ mode, providerId }: ProviderFormProps) {
  // Use split logic hooks
  const logic = useProviderFormLogic(mode, providerId);
  const handlers = useProviderFormHandlers({ mode, providerId, logic });

  const {
    form,
    isSubmitting,
    isTesting,
    testResult,
    availableProviders,
    isLoadingProviders,
    providerDisplayName,
    isLoading,
    settingFields,
    providerConfiguration,
  } = logic;

  const {
    handleSubmit,
    handleTestConnection,
    handleBack,
    handleCancel,
    setupInKeys,
    savedConnectionChanged,
  } = handlers;

  const providerHelp = providerConfiguration?.helpText ? (
    <Alert icon={<IconInfoCircle size={16} />} color="blue" variant="light">
      <Text size="sm">{providerConfiguration.helpText}</Text>
      {providerConfiguration.helpUrl && (
        <Anchor
          href={providerConfiguration.helpUrl}
          target="_blank"
          rel="noreferrer"
          size="sm"
        >
          Provider documentation
        </Anchor>
      )}
    </Alert>
  ) : null;

  return (
    <Container size="md" py="xl">
      <Stack gap="xl">
        <Group justify="space-between" mb="xl">
          <div>
            <Group mb="xs">
              <Button
                variant="subtle"
                leftSection={<IconArrowLeft size={16} />}
                onClick={handleBack}
              >
                Back to Providers
              </Button>
            </Group>
            <Title order={1}>{mode === 'add' ? 'Add' : 'Edit'} LLM Provider</Title>
            <Text c="dimmed" size="lg" mt="xs">
              {mode === 'add' 
                ? 'Configure a new language model provider for your application'
                : 'Update the configuration for this language model provider'
              }
            </Text>
          </div>
          <ThemeIcon size={60} radius="md" variant="light" color="blue">
            {mode === 'add' ? <IconSparkles size={35} /> : <IconEdit size={35} />}
          </ThemeIcon>
        </Group>

        <Paper shadow="sm" p="xl" radius="md" withBorder>
          <form onSubmit={form.onSubmit(handleSubmit)}>
            <Stack gap="lg">
              <LoadingOverlay visible={isLoading} overlayProps={{ radius: 'sm', blur: 2 }} />
              
              <Card withBorder p="md">
                <Group gap="xs" mb="xs">
                  <ThemeIcon size="sm" variant="light" color="gray">
                    <IconServer size={14} />
                  </ThemeIcon>
                  <Text size="sm" fw={600} c="dimmed">PROVIDER CONFIGURATION</Text>
                </Group>
                
                <Stack gap="md">
                  {mode === 'add' ? (
                    <Select
                      label="Provider Type"
                      placeholder={isLoadingProviders ? "Loading available providers..." : "Select a provider"}
                      data={availableProviders}
                      required
                      disabled={isLoadingProviders || availableProviders.length === 0}
                      {...form.getInputProps('providerType')}
                      onChange={(providerType: string | null) => {
                        if (providerType !== form.values.providerType) {
                          form.setValues({ providerType: providerType ?? '', apiKey: '', apiEndpoint: '', settings: {} });
                        }
                      }}
                      size="md"
                    />
                  ) : (
                    <Stack gap="xs">
                      <Group justify="space-between">
                        <Text size="sm" c="dimmed">Provider Type</Text>
                        <Badge size="lg">{providerDisplayName}</Badge>
                      </Group>
                    </Stack>
                  )}

                  <TextInput
                    label={`Provider Name ${mode === 'add' ? '(Optional)' : ''}`}
                    placeholder={mode === 'add' ? "Leave empty to use provider type name" : "Enter a friendly name for this provider"}
                    description="A friendly name to identify this provider (e.g., 'Production OpenAI', 'Dev Ollama')"
                    autoComplete="off"
                    aria-autocomplete="none"
                    list="autocompleteOff"
                    data-form-type="other"
                    {...form.getInputProps('providerName')}
                    size="md"
                  />
                </Stack>
              </Card>

              <Card withBorder p="md">
                <Group gap="xs" mb="xs">
                  <ThemeIcon size="sm" variant="light" color="gray">
                    <IconAlertCircle size={14} />
                  </ThemeIcon>
                  <Text size="sm" fw={600} c="dimmed">AUTHENTICATION</Text>
                </Group>
                
                <Stack gap="md">
                  {mode === 'edit' && providerConfiguration?.requiresApiKey !== false && (
                    <Alert icon={<IconInfoCircle size={16} />} color="blue" variant="light">
                      <Text size="sm">
                        API keys cannot be updated here. To manage API keys, use the <Text component="span" fw={600}>Manage Keys</Text> button on the providers list page.
                      </Text>
                    </Alert>
                  )}
                  {mode === 'add' && !setupInKeys && providerConfiguration?.requiresApiKey !== false && (
                    <PasswordInput
                      label="API Key"
                      placeholder="Enter API key"
                      required
                      autoComplete="off"
                      aria-autocomplete="none"
                      list="autocompleteOff"
                      data-form-type="other"
                      data-lpignore="true"
                      {...form.getInputProps('apiKey')}
                      size="md"
                    />
                  )}

                  {/* Structured settings are declared by the backend provider registry and served by
                      the Admin API, so this form never mirrors the field list. They render in both
                      modes: these identify the provider account (for example a Cloudflare Account
                      ID) and must stay editable after creation. Secret-valued settings are excluded
                      upstream - they live on a key credential, and the key editor renders them. */}
                  {settingFields.map((field) => {
                    if (field.key === 'batch_admission') return (
                      <Select key={field.key} label={field.label} description={field.helpText}
                        data={[{ value: 'inherit', label: 'Use deployment settings (off by default)' },
                          { value: 'enabled', label: 'Enable listed models' }, { value: 'disabled', label: 'Stop new batches' }]}
                        allowDeselect={false} value={form.values.settings[field.key] ?? 'inherit'}
                        onChange={v => form.setFieldValue(`settings.${field.key}`, v ?? 'inherit')} />
                    );
                    if (field.key === 'batch_models') return (
                      <Textarea key={field.key} label={field.label} description={field.helpText}
                        {...form.getInputProps(`settings.${field.key}`)} />
                    );
                    return (
                      <TextInput
                        key={field.key}
                        label={field.label}
                        placeholder={field.placeholder ?? ''}
                        description={field.helpText}
                        required={mode === 'add' && field.required}
                        autoComplete="off"
                        aria-autocomplete="none"
                        list="autocompleteOff"
                        data-form-type="other"
                        {...form.getInputProps(`settings.${field.key}`)}
                        size="md"
                      />
                    );
                  })}

                  {providerConfiguration
                    && (providerConfiguration.requiresEndpoint
                      || providerConfiguration.supportsCustomEndpoint) && (
                    <TextInput
                      label={providerConfiguration.requiresEndpoint ? "API Endpoint" : "Custom API Endpoint"}
                      placeholder={providerConfiguration.requiresEndpoint ? "https://api.example.com" : "https://api.example.com (optional)"}
                      required={providerConfiguration.requiresEndpoint}
                      autoComplete="off"
                      aria-autocomplete="none"
                      list="autocompleteOff"
                      data-form-type="other"
                      {...form.getInputProps('apiEndpoint')}
                      size="md"
                    />
                  )}

                  <Switch
                    label="Enable provider"
                    description="Whether this provider should be active and available for use"
                    {...form.getInputProps('isEnabled', { type: 'checkbox' })}
                    size="md"
                  />

                  <Switch
                    label="Trust provider-reported cost"
                    description="Bill from the cost this provider reports per request (e.g. OpenRouter usage.cost) instead of the configured ModelCost. Falls back to ModelCost when no cost is reported."
                    {...form.getInputProps('trustProviderReportedCosts', { type: 'checkbox' })}
                    size="md"
                  />

                  {form.values.trustProviderReportedCosts && (
                    <NumberInput
                      label="Cost markup multiplier"
                      description="Multiplier applied to the provider-reported cost when billing (1.0 = pass-through)."
                      min={0}
                      step={0.05}
                      decimalScale={4}
                      {...form.getInputProps('providerCostMarkupMultiplier')}
                      size="md"
                    />
                  )}
                </Stack>
              </Card>

              {providerHelp}

              {setupInKeys && (
                <Alert icon={<IconInfoCircle size={16} />} color="blue" variant="light">
                  <Text size="sm">
                    Next, add the required credential in Manage Keys. You can test it there after saving.
                  </Text>
                </Alert>
              )}
              {savedConnectionChanged && (
                <Text size="sm" c="dimmed">Save your changes before testing the updated connection.</Text>
              )}

              {testResult && (
                <Alert
                  icon={testResult.success ? <IconCircleCheck size={16} /> : <IconAlertCircle size={16} />}
                  color={testResult.success ? 'green' : 'red'}
                  variant="light"
                >
                  <Text size="sm">{testResult.message}</Text>
                </Alert>
              )}

              <Divider />

              <Group justify={setupInKeys ? 'flex-end' : 'space-between'}>
                {!setupInKeys && (
                  <Button
                    variant="subtle"
                    onClick={() => void handleTestConnection()}
                    loading={isTesting}
                    disabled={isSubmitting || isLoading || savedConnectionChanged}
                    size="md"
                  >
                    {mode === 'edit' ? 'Test saved connection' : 'Test Connection'}
                  </Button>
                )}
                <Group>
                  <Button 
                    variant="light" 
                    onClick={handleCancel}
                    size="md"
                  >
                    Cancel
                  </Button>
                  <Button 
                    type="submit" 
                    loading={isSubmitting}
                    size="md"
                  >
                    {mode === 'add' ? 'Create' : 'Save'} Provider
                  </Button>
                </Group>
              </Group>
            </Stack>
          </form>
        </Paper>
      </Stack>
    </Container>
  );
}
