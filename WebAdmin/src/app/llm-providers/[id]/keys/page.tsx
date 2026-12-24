'use client';

import { useParams, useRouter } from 'next/navigation';
import { useState, useEffect, useCallback } from 'react';
import {
  Container,
  Title,
  Text,
  Stack,
  Group,
  Button,
  Badge,
  ActionIcon,
  TextInput,
  PasswordInput,
  NumberInput,
  Switch,
  Card,
  Menu,
  Modal,
  Tooltip,
  rem,
  Alert,
  LoadingOverlay,
  Breadcrumbs,
  Anchor,
  Paper,
} from '@mantine/core';
import {
  IconKey,
  IconPlus,
  IconTrash,
  IconStar,
  IconStarFilled,
  IconDotsVertical,
  IconAlertCircle,
  IconTestPipe,
  IconArrowLeft,
  IconUsersGroup,
} from '@tabler/icons-react';
import { notify } from '@/lib/notifications';
import { modals } from '@mantine/modals';
import type {
  ProviderDto,
  ProviderKeyCredentialDto,
  CreateProviderKeyCredentialDto,
  ProviderSettingField,
} from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { formatters } from '@/lib/utils/formatters';
import { getProviderDisplayName } from '@/lib/utils/providerTypeUtils';
import Link from 'next/link';
import { requiresCredentialField } from '@/components/providers/credentialRequirements';

const emptyKey: CreateProviderKeyCredentialDto = {
  apiKey: '', keyName: '', isPrimary: false, isEnabled: true, providerAccountGroup: 0, baseUrl: '',
};

export default function ProviderKeysPage() {
  const params = useParams();
  const providerId = Number(params.id);
  return <ProviderKeys key={providerId} providerId={providerId} />;
}

function ProviderKeys({ providerId }: { providerId: number }) {
  const router = useRouter();
  
  const [provider, setProvider] = useState<ProviderDto | null>(null);
  const [keys, setKeys] = useState<ProviderKeyCredentialDto[]>([]);
  const [isLoading, setIsLoading] = useState(false);
  const [isAddingKey, setIsAddingKey] = useState(false);
  const [testingKeys, setTestingKeys] = useState<Set<number>>(new Set());
  const [showAddForm, setShowAddForm] = useState(false);
  const [newKeyForm, setNewKeyForm] = useState(emptyKey);
  const [schemaReady, setSchemaReady] = useState(false);
  const [keysFailed, setKeysFailed] = useState(false);
  const [repairId, setRepairId] = useState<number | null>(null);
  // Secret-valued settings the provider type declares (for example an AWS secret access key).
  // They are held on the key credential, encrypted at rest, and never read back from the server.
  const [secretFields, setSecretFields] = useState<ProviderSettingField[]>([]);
  const [requiresApiKey, setRequiresApiKey] = useState(true);
  const [newKeySecrets, setNewKeySecrets] = useState<Record<string, string>>({});
  const [editingGroupKey, setEditingGroupKey] = useState<ProviderKeyCredentialDto | null>(null);
  const [editGroupValue, setEditGroupValue] = useState<number>(0);
  const [isSavingGroup, setIsSavingGroup] = useState(false);

  const fetchProvider = useCallback(async () => {
    try {
      const data = await withAdminClient(client => 
        client.providers.getById(providerId)
      );
      setProvider(data);
    } catch (error) {
      console.error('Error fetching provider:', error);
      notify.error(new Error('Failed to load provider details'));
    }
  }, [providerId]);

  const fetchKeys = useCallback(async () => {
    try {
      setIsLoading(true);
      const data = await withAdminClient(client => 
        client.providers.listKeys(providerId)
      );
      setKeysFailed(false);
      setKeys(data);
    } catch {
      setKeysFailed(true);
      notify.error(new Error('Failed to load provider keys'));
    } finally {
      setIsLoading(false);
    }
  }, [providerId]);

  useEffect(() => {
    void fetchProvider();
    void fetchKeys();
  }, [fetchProvider, fetchKeys]);

  useEffect(() => {
    const providerType = provider?.providerType;
    if (!providerType) return;

    const loadSecretFields = async () => {
      try {
        const schema = await withAdminClient(client => client.providers.getConfigurationSchema());
        const configuration = schema[providerType];
        if (!configuration) throw new Error('Unknown provider credential requirements');
        setRequiresApiKey(configuration.requiresApiKey);
        setSchemaReady(true);
        setSecretFields((configuration?.settings ?? []).filter(field => field.secret));
      } catch (error) {
        console.error('Error fetching provider settings schema:', error);
        notify.error(new Error('Failed to load provider credential fields'));
      }
    };

    void loadSecretFields();
  }, [provider?.providerType]);

  const closeCredential = () => {
    setShowAddForm(false);
    setRepairId(null);
    setNewKeySecrets({});
    setNewKeyForm(emptyKey);
  };
  const apiKey = newKeyForm.apiKey?.trim() ?? '';
  const isIam = /^(AKIA|ASIA)/.test(apiKey);
  const visibleSecrets = secretFields.filter(field =>
    provider?.providerType !== 'bedrock' || requiresCredentialField(field, apiKey));
  const formTitle = requiresApiKey ? 'Add New API Key' : 'Add New Credential';
  const incomplete = !schemaReady || (requiresApiKey && !apiKey) || (repairId !== null && !isIam)
    || visibleSecrets.some(field => requiresCredentialField(field, apiKey) && !newKeySecrets[field.key]?.trim());

  const handleAddKey = async () => {
    if (incomplete || isAddingKey) return;
    try {
      setIsAddingKey(true);
      const secretSettings: Record<string, string> = {};
      for (const field of visibleSecrets) {
        const value = newKeySecrets[field.key]?.trim() ?? '';
        if (value) {
          secretSettings[field.key] = value;
        }
      }

      if (repairId !== null) {
        await withAdminClient(client => client.providers.updateKey(providerId, repairId, { apiKey, secretSettings }));
        notify.success('IAM credential updated');
      } else {
        await withAdminClient(client => client.providers.createKey(providerId, {
          ...newKeyForm, apiKey,
          secretSettings: Object.keys(secretSettings).length > 0 ? secretSettings : undefined,
        }));
        notify.success('Provider key added successfully');
      }
      closeCredential();

      // Refresh keys
      void fetchKeys();
    } catch (error) {
      notify.error(error, 'Failed to save provider credential');
    } finally {
      setIsAddingKey(false);
    }
  };

  const handleSetPrimary = async (keyId: number) => {
    try {
      await withAdminClient(client => 
        client.providers.setPrimaryKey(providerId, keyId)
      );
      
      notify.success('Primary key updated');

      void fetchKeys();
    } catch (error) {
      console.error('Error setting primary key:', error);
      notify.error(new Error('Failed to set primary key'));
    }
  };

  const handleToggleKey = async (keyId: number, enabled: boolean) => {
    try {
      await withAdminClient(client => 
        client.providers.updateKey(providerId, keyId, { isEnabled: enabled })
      );
      
      notify.success(`Key ${enabled ? 'enabled' : 'disabled'} successfully`);

      void fetchKeys();
    } catch (error) {
      console.error('Error updating key:', error);
      notify.error(new Error('Failed to update key'));
    }
  };

  const handleSaveAccountGroup = async () => {
    if (!editingGroupKey) return;

    try {
      setIsSavingGroup(true);
      await withAdminClient(client =>
        client.providers.updateKey(providerId, editingGroupKey.id, { providerAccountGroup: editGroupValue })
      );

      notify.success('Account group updated');
      setEditingGroupKey(null);

      void fetchKeys();
    } catch (error) {
      console.error('Error updating account group:', error);
      notify.error(new Error('Failed to update account group'));
    } finally {
      setIsSavingGroup(false);
    }
  };

  const handleTestKey = async (keyId: number) => {
    setTestingKeys(prev => new Set(prev).add(keyId));
    try {
      const result = await withAdminClient(client => 
        client.providers.testKey(providerId, keyId)
      );
      
      // Handle new response format
      const isSuccess = (result.result as string) === 'success';
      const testResult = result.result as string;

      if (isSuccess) {
        notify.success(result.message ?? 'The API key is valid and working', 'Key Test Successful');
      } else if (testResult === 'ignored' || testResult === 'provider_down' || testResult === 'rate_limited') {
        notify.warning(result.message ?? 'The API key is invalid or not working', 'Key Test Failed');
      } else {
        notify.error(new Error(result.message ?? 'The API key is invalid or not working'), 'Key Test Failed');
      }
    } catch (error) {
      console.error('Error testing key:', error);
      notify.error(new Error('Failed to test key'));
    } finally {
      setTestingKeys(prev => {
        const newSet = new Set(prev);
        newSet.delete(keyId);
        return newSet;
      });
    }
  };

  const handleDeleteKey = (key: ProviderKeyCredentialDto) => {
    if (key.isPrimary) {
      notify.error(new Error('Please set another key as primary before deleting this one'), 'Cannot delete primary key');
      return;
    }

    modals.openConfirmModal({
      title: 'Delete Provider Key',
      children: (
        <Text size="sm">
          Are you sure you want to delete this key{key.keyName ? ` (${key.keyName})` : ''}? This action cannot be undone.
        </Text>
      ),
      labels: { confirm: 'Delete', cancel: 'Cancel' },
      confirmProps: { color: 'red' },
      onConfirm: () => {
        void (async () => {
          try {
            await withAdminClient(client => 
              client.providers.deleteKey(providerId, key.id)
            );
            
            notify.success('Key deleted successfully');

            void fetchKeys();
          } catch (error) {
            console.error('Error deleting key:', error);
            notify.error(new Error('Failed to delete key'));
          }
        })();
      },
    });
  };

  return (
    <Container size="lg" py="xl">
      <LoadingOverlay visible={isLoading} zIndex={1000} overlayProps={{ radius: "sm", blur: 2 }} />
      
      <Breadcrumbs mb="xl">
        <Anchor component={Link} href="/llm-providers">
          LLM Providers
        </Anchor>
        <Text>{provider?.providerName ?? (provider?.providerType ? getProviderDisplayName(provider.providerType) : 'Loading...')}</Text>
        <Text>API Keys</Text>
      </Breadcrumbs>

      <Group justify="space-between" mb="xl">
        <div>
          <Title order={2}>API Keys for {provider?.providerName ?? (provider?.providerType ? getProviderDisplayName(provider.providerType) : '')} {provider?.id ? `(ID: ${provider.id})` : ''}</Title>
          <Text size="sm" c="dimmed" mt={4}>
            Manage multiple API keys for load balancing and failover
          </Text>
        </div>
        
        <Group>
          <Button
            leftSection={<IconArrowLeft size={16} />}
            variant="default"
            onClick={() => void router.push('/llm-providers')}
          >
            Back to Providers
          </Button>
          <Button
            leftSection={<IconPlus size={16} />}
            onClick={() => setShowAddForm(!showAddForm)}
            disabled={showAddForm || !schemaReady || keysFailed || isLoading}
          >
            Add New Credential
          </Button>
        </Group>
      </Group>

      {showAddForm && (
        <Paper shadow="sm" p="lg" mb="xl" withBorder>
          <Title order={4} mb="md">
            {repairId !== null ? `Repair IAM credential #${repairId}` : formTitle}
          </Title>
          <Stack>
            {requiresApiKey && (
              <PasswordInput
                label={repairId === null ? 'API Key' : 'IAM access key ID'}
                description={provider?.providerType === 'bedrock' ? 'Use a Bedrock bearer key or an IAM access key ID with its matching secrets.' : undefined}
                autoComplete="off"
                placeholder="Enter API key"
                value={newKeyForm.apiKey}
                onChange={(e) => {
                  setNewKeySecrets({});
                  setNewKeyForm({ ...newKeyForm, apiKey: e.target.value });
                }}
                required
              />
            )}
            
            {repairId === null && (
              <TextInput
                label="Key Name (optional)"
                placeholder="e.g., Production Key"
                value={newKeyForm.keyName}
                onChange={(e) => setNewKeyForm({ ...newKeyForm, keyName: e.target.value })}
              />
            )}

            {visibleSecrets.map((field) => (
              <PasswordInput
                key={field.key}
                label={field.label}
                placeholder={field.placeholder ?? ''}
                description={field.helpText}
                required={requiresCredentialField(field, apiKey)}
                autoComplete="off"
                value={newKeySecrets[field.key] ?? ''}
                onChange={(e) => setNewKeySecrets({ ...newKeySecrets, [field.key]: e.target.value })}
              />
            ))}

            {repairId === null && (
              <>
                <NumberInput
                  label="Account Group"
                  description="Group 0 means ungrouped (the key is treated independently). Keys in the same group (1-32) share one provider account balance, so balance exhaustion disables and re-enables all keys in the group together."
                  min={0}
                  max={32}
                  allowDecimal={false}
                  clampBehavior="strict"
                  value={newKeyForm.providerAccountGroup ?? 0}
                  onChange={(value) => setNewKeyForm({ ...newKeyForm, providerAccountGroup: typeof value === 'number' ? value : 0 })}
                />

                <Group>
                  <Switch
                    label="Set as Primary"
                    checked={newKeyForm.isPrimary}
                    onChange={(e) => setNewKeyForm({ ...newKeyForm, isPrimary: e.currentTarget.checked })}
                  />

                  <Switch
                    label="Enable Key"
                    checked={newKeyForm.isEnabled}
                    onChange={(e) => setNewKeyForm({ ...newKeyForm, isEnabled: e.currentTarget.checked })}
                  />
                </Group>
              </>
            )}
            <Group>
              <Button
                onClick={() => void handleAddKey()}
                loading={isAddingKey}
                disabled={incomplete}
              >
                {repairId !== null ? 'Save IAM credential' : 'Add Credential'}
              </Button>
              <Button variant="default" disabled={isAddingKey} onClick={closeCredential}>Cancel</Button>
            </Group>
          </Stack>
        </Paper>
      )}

      {keysFailed && (
        <Alert color="red" title="Unable to load credentials">
          <Button variant="light" onClick={() => void fetchKeys()}>Retry</Button>
        </Alert>
      )}
      {!keysFailed && keys.length === 0 && !isLoading && (
        <Alert icon={<IconAlertCircle size={16} />} title="No API keys configured">
          Add API keys to enable multiple keys for load balancing and failover.
        </Alert>
      )}
      {!keysFailed && keys.length > 0 && (
        <Stack>
          {keys.map((key) => (
            <Card key={key.id} withBorder shadow="sm">
              <Group justify="space-between" wrap="nowrap">
                <Group>
                  <IconKey size={20} />
                  
                  <Stack gap={4}>
                    <Group gap="xs">
                      <Text fw={500}>
                        {key.keyName ?? `API Key ${key.id}`}
                      </Text>
                      {key.isPrimary && (
                        <Badge size="sm" variant="filled" leftSection={<IconStarFilled size={12} />}>
                          PRIMARY
                        </Badge>
                      )}
                      <Badge size="sm" variant={key.isEnabled ? 'light' : 'filled'} color={key.isEnabled ? 'green' : 'gray'}>
                        {key.isEnabled ? 'ENABLED' : 'DISABLED'}
                      </Badge>
                      {key.providerAccountGroup > 0 && (
                        <Tooltip label={`Shares an account balance with other group ${key.providerAccountGroup} keys — balance exhaustion disables and re-enables the whole group together`}>
                          <Badge size="sm" variant="light" color="indigo" leftSection={<IconUsersGroup size={12} />}>
                            GROUP {key.providerAccountGroup}
                          </Badge>
                        </Tooltip>
                      )}
                    </Group>
                    
                    <Group gap="xl">
                      <Text size="xs" c="dimmed">
                        API Key: {key.apiKey}
                      </Text>
                      <Text size="xs" c="dimmed">
                        Account Group: {key.providerAccountGroup > 0 ? key.providerAccountGroup : 'Ungrouped'}
                      </Text>
                      {key.configuredSecretSettings && key.configuredSecretSettings.length > 0 && (
                        <Text size="xs" c="dimmed">
                          {/* Names only - the server never returns secret values. */}
                          Secrets: {key.configuredSecretSettings.join(', ')}
                        </Text>
                      )}
                      <Text size="xs" c="dimmed">
                        Added: {formatters.date(key.createdAt)}
                      </Text>
                    </Group>
                  </Stack>
                </Group>
                
                <Group gap="xs">
                  <Switch
                    checked={key.isEnabled}
                    onChange={(e) => void handleToggleKey(key.id, e.currentTarget.checked)}
                    disabled={key.isPrimary && key.isEnabled}
                  />
                  
                  <Menu position="bottom-end" withinPortal>
                    <Menu.Target>
                      <ActionIcon variant="subtle" color="gray" aria-label={`Manage credential #${key.id}`}>
                        <IconDotsVertical style={{ width: rem(16), height: rem(16) }} />
                      </ActionIcon>
                    </Menu.Target>
                    <Menu.Dropdown>
                      {provider?.providerType === 'bedrock' && !key.configuredSecretSettings?.includes('session_token') && (
                        <Menu.Item disabled={showAddForm || !schemaReady} onClick={() => {
                          setRepairId(key.id);
                          setShowAddForm(true);
                        }}>Repair IAM credential</Menu.Item>
                      )}
                      <Menu.Item
                        leftSection={<IconTestPipe style={{ width: rem(14), height: rem(14) }} />}
                        onClick={() => void handleTestKey(key.id)}
                        disabled={testingKeys.has(key.id)}
                      >
                        {testingKeys.has(key.id) ? 'Testing...' : 'Test Key'}
                      </Menu.Item>
                      <Menu.Item
                        leftSection={<IconUsersGroup style={{ width: rem(14), height: rem(14) }} />}
                        onClick={() => {
                          setEditGroupValue(key.providerAccountGroup);
                          setEditingGroupKey(key);
                        }}
                      >
                        Change Account Group
                      </Menu.Item>
                      {!key.isPrimary && (
                        <Menu.Item
                          leftSection={<IconStar style={{ width: rem(14), height: rem(14) }} />}
                          onClick={() => void handleSetPrimary(key.id)}
                          disabled={!key.isEnabled}
                        >
                          Set as Primary
                        </Menu.Item>
                      )}
                      <Menu.Divider />
                      <Menu.Item
                        color="red"
                        leftSection={<IconTrash style={{ width: rem(14), height: rem(14) }} />}
                        onClick={() => handleDeleteKey(key)}
                        disabled={key.isPrimary}
                      >
                        Delete
                      </Menu.Item>
                    </Menu.Dropdown>
                  </Menu>
                </Group>
              </Group>
            </Card>
          ))}
        </Stack>
      )}

      <Modal
        opened={editingGroupKey !== null}
        onClose={() => setEditingGroupKey(null)}
        title={`Change Account Group${editingGroupKey?.keyName ? ` — ${editingGroupKey.keyName}` : ''}`}
      >
        <Stack>
          <NumberInput
            label="Account Group"
            description="Group 0 means ungrouped (the key is treated independently). Keys in the same group (1-32) share one provider account balance, so balance exhaustion disables and re-enables all keys in the group together."
            min={0}
            max={32}
            allowDecimal={false}
            clampBehavior="strict"
            value={editGroupValue}
            onChange={(value) => setEditGroupValue(typeof value === 'number' ? value : 0)}
          />
          <Group justify="flex-end">
            <Button variant="default" onClick={() => setEditingGroupKey(null)} disabled={isSavingGroup}>
              Cancel
            </Button>
            <Button onClick={() => void handleSaveAccountGroup()} loading={isSavingGroup}>
              Save
            </Button>
          </Group>
        </Stack>
      </Modal>
    </Container>
  );
}
