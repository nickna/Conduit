'use client';

import { useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { useAdminPage } from '@/hooks/useAdminPage';
import { TablePagination } from '@/components/common/TablePagination';
import {
  Container,
  Title,
  Text,
  Button,
  Group,
  Stack,
  Table,
  Badge,
  Select,
  TextInput,
  PasswordInput,
  NumberInput,
  Checkbox,
  Modal,
  Card,
  LoadingOverlay,
  Alert,
  ActionIcon,
  Menu,
} from '@mantine/core';
import {
  IconPlus,
  IconRefresh,
  IconEdit,
  IconTrash,
  IconDots,
  IconTestPipe,
  IconKey,
} from '@tabler/icons-react';
import { notify } from '@/lib/notifications';
import { useAdminClient } from '@/lib/client/adminClient';
import {
  FunctionCredentialDto,
  CreateFunctionCredentialDto,
  UpdateFunctionCredentialDto,
  FunctionProviderType,
  getProviderTypeName,
} from '../types';
import { FunctionDeletionModal } from '../FunctionDeletionModal';
import { useFunctionProviders } from '../useFunctionProviders';

const GLOBAL_SCOPE = 'global';

interface CredentialFormState {
  providerType: FunctionProviderType;
  keyName: string;
  apiKey: string;
  baseUrl: string;
  functionConfigurationId?: number;
  functionAccountGroup: number;
  isPrimary: boolean;
  isEnabled: boolean;
}

const emptyForm: CredentialFormState = {
  providerType: FunctionProviderType.Exa,
  keyName: '',
  apiKey: '',
  baseUrl: '',
  functionConfigurationId: undefined,
  functionAccountGroup: 0,
  isPrimary: false,
  isEnabled: true,
};

export default function FunctionCredentialsPage() {
  const { executeWithAdmin } = useAdminClient();
  const page = useAdminPage(['function-credentials'], (page, pageSize, signal) =>
    executeWithAdmin(client => client.functionCredentials.listPage({ page, pageSize }, { signal })));
  const configs = useQuery({
    queryKey: ['function-configurations'],
    queryFn: ({ signal }) => executeWithAdmin(client => client.functionConfigurations.list({ signal })),
  });
  const credentials = page.data?.data ?? [];
  const configurations = configs.data ?? [];
  const loading = page.isLoading || configs.isLoading;
  const [showModal, setShowModal] = useState(false);
  const [editing, setEditing] = useState<FunctionCredentialDto | null>(null);
  const [form, setForm] = useState<CredentialFormState>(emptyForm);
  const [deleting, setDeleting] = useState<FunctionCredentialDto | null>(null);
  const [saving, setSaving] = useState(false);
  const providers = useFunctionProviders(form.providerType, !!editing);
  const [testingId, setTestingId] = useState<number | null>(null);

  const loadData = () => Promise.all([page.refetch(), configs.refetch()]);

  const configName = (id?: number | null): string => {
    if (id === null || id === undefined) return '';
    return configurations.find(c => c.id === id)?.configurationName ?? `#${id}`;
  };

  // Configurations selectable as a scope target for the currently-chosen provider type.
  const scopeConfigOptions = configurations
    .filter(c => c.providerType === form.providerType)
    .map(c => ({ value: c.id.toString(), label: c.configurationName }));

  const openCreate = () => {
    setEditing(null);
    setForm(emptyForm);
    setShowModal(true);
  };

  const openEdit = (credential: FunctionCredentialDto) => {
    setEditing(credential);
    setForm({
      providerType: credential.providerType,
      keyName: credential.keyName ?? '',
      apiKey: '', // never surface the stored secret; blank = keep unchanged
      baseUrl: credential.baseUrl ?? '',
      functionConfigurationId: credential.functionConfigurationId ?? undefined,
      functionAccountGroup: credential.functionAccountGroup,
      isPrimary: credential.isPrimary,
      isEnabled: credential.isEnabled,
    });
    setShowModal(true);
  };

  const closeModal = () => {
    setShowModal(false);
    setEditing(null);
    setForm(emptyForm);
  };

  const handleProviderChange = (value: string | null) => {
    const selected = providers.options.find(option => option.value === value);
    if (!selected || selected.value === form.providerType) return;
    setForm({ ...emptyForm, providerType: selected.value });
  };

  const handleScopeChange = (value: string | null) => {
    const functionConfigurationId = value === GLOBAL_SCOPE || value === null ? undefined : Number(value);
    if (functionConfigurationId === form.functionConfigurationId) return;
    // A credential entered for one server must never follow a scope change.
    setForm({ ...form, functionConfigurationId, apiKey: '', baseUrl: '' });
  };

  const validate = (): string | null => {
    if (!form.keyName.trim()) return 'Key name is required';
    if (!editing && !providers.selected) return 'Select a supported provider';
    if (!editing && providers.selected?.requiresApiKey && !form.apiKey.trim()) return 'API key is required';
    if (!editing && providers.selected?.requiresConfiguration && !form.functionConfigurationId) return 'Select a server configuration';
    if (!editing && form.functionConfigurationId &&
        !scopeConfigOptions.some(item => Number(item.value) === form.functionConfigurationId)) {
      return 'Select a configuration belonging to this provider';
    }
    if (!Number.isInteger(form.functionAccountGroup) || form.functionAccountGroup < 0 || form.functionAccountGroup > 32) {
      return 'Account group must be a whole number from 0 to 32';
    }
    return null;
  };

  const handleCreate = async () => {
    if (saving) return;
    const error = validate();
    if (error) {
      notify.error(new Error(error), error);
      return;
    }
    setSaving(true);
    try {
      const payload: CreateFunctionCredentialDto = {
        providerType: form.providerType,
        keyName: form.keyName.trim(),
        apiKey: form.apiKey.trim() === '' ? undefined : form.apiKey,
        baseUrl: form.baseUrl.trim() === '' ? undefined : form.baseUrl.trim(),
        functionConfigurationId: form.functionConfigurationId,
        functionAccountGroup: form.functionAccountGroup,
        isPrimary: form.isPrimary,
        isEnabled: form.isEnabled,
      };
      await executeWithAdmin(client => client.functionCredentials.create(payload));
      notify.success('Credential created successfully');
      closeModal();
      await loadData();
    } catch (err) {
      notify.error(err, 'Failed to create credential');
    } finally {
      setSaving(false);
    }
  };

  const handleUpdate = async () => {
    if (!editing || saving) return;
    const error = validate();
    if (error) {
      notify.error(new Error(error), error);
      return;
    }
    setSaving(true);
    try {
      const payload: UpdateFunctionCredentialDto = {};
      if (form.keyName.trim() !== editing.keyName) payload.keyName = form.keyName.trim();
      if (form.apiKey.trim()) payload.apiKey = form.apiKey;
      const baseUrl = form.baseUrl.trim();
      if (baseUrl !== (editing.baseUrl ?? '')) payload.baseUrl = baseUrl === '' ? null : baseUrl;
      if (form.functionAccountGroup !== editing.functionAccountGroup) payload.functionAccountGroup = form.functionAccountGroup;
      if (form.isPrimary !== editing.isPrimary) payload.isPrimary = form.isPrimary;
      if (form.isEnabled !== editing.isEnabled) payload.isEnabled = form.isEnabled;
      if (Object.keys(payload).length === 0) {
        closeModal();
        return;
      }
      await executeWithAdmin(client => client.functionCredentials.update(editing.id, payload));
      notify.success('Credential updated successfully');
      closeModal();
      await loadData();
    } catch (err) {
      notify.error(err, 'Failed to update credential');
    } finally {
      setSaving(false);
    }
  };

  const handleTest = async (credential: FunctionCredentialDto) => {
    setTestingId(credential.id);
    try {
      const result = await executeWithAdmin(client =>
        client.functionCredentials.testCredential({ credentialId: credential.id })
      );
      if (result.success) {
        notify.success(result.message ?? 'Credential is valid');
      } else {
        notify.error(new Error(result.message ?? 'Test failed'), result.message ?? 'Credential test failed');
      }
    } catch (err) {
      notify.error(err, 'Failed to test credential');
    } finally {
      setTestingId(null);
    }
  };

  const isMcp = form.providerType === FunctionProviderType.Mcp;
  const scoped = providers.selected?.requiresConfiguration ?? isMcp;
  const scopeValue = form.functionConfigurationId?.toString() ?? (scoped ? null : GLOBAL_SCOPE);

  return (
    <Container size="xl">
      <Stack gap="md">
        <Group justify="space-between" align="flex-end">
          <div>
            <Title order={2}>Function Credentials</Title>
            <Text c="dimmed" size="sm" mt={4}>
              API keys and MCP server tokens for function providers. Secrets are write-only and stored securely.
            </Text>
          </div>
          <Group gap="xs">
            <Button leftSection={<IconRefresh size={16} />} variant="subtle" onClick={() => void loadData()}>
              Refresh
            </Button>
            <Button leftSection={<IconPlus size={16} />} onClick={openCreate} disabled={!providers.options.length || providers.isError}>
              Add Credential
            </Button>
          </Group>
        </Group>

        <Card withBorder>
          <LoadingOverlay visible={loading} />
          {providers.isError && <Alert color="red">Unable to load supported providers. <Button onClick={() => void providers.refetch()}>Retry</Button></Alert>}
          {(page.error ?? configs.error) && <Alert color="red">Unable to load all credentials or configurations.</Alert>}
          <Table striped highlightOnHover>
            <Table.Thead>
              <Table.Tr>
                <Table.Th>Key Name</Table.Th>
                <Table.Th>Provider</Table.Th>
                <Table.Th>Scope</Table.Th>
                <Table.Th>Primary</Table.Th>
                <Table.Th>Status</Table.Th>
                <Table.Th>Group</Table.Th>
                <Table.Th>Actions</Table.Th>
              </Table.Tr>
            </Table.Thead>
            <Table.Tbody>
              {credentials.length === 0 ? (
                <Table.Tr>
                  <Table.Td colSpan={7}>
                    <Text ta="center" c="dimmed" py="xl">
                      No credentials found
                    </Text>
                  </Table.Td>
                </Table.Tr>
              ) : (
                credentials.map((credential) => (
                  <Table.Tr key={credential.id}>
                    <Table.Td>
                      <Group gap="xs">
                        <IconKey size={14} />
                        <Text fw={500}>{credential.keyName ?? `Credential #${credential.id}`}</Text>
                      </Group>
                    </Table.Td>
                    <Table.Td>{credential.providerType ? getProviderTypeName(credential.providerType) : 'Provider unavailable'}</Table.Td>
                    <Table.Td>
                      {credential.functionConfigurationId ? (
                        <Badge variant="light" color="grape">{configName(credential.functionConfigurationId)}</Badge>
                      ) : (
                        <Badge variant="light" color="gray">Provider-global</Badge>
                      )}
                    </Table.Td>
                    <Table.Td>
                      {credential.isPrimary ? <Badge color="blue" variant="light">Primary</Badge> : <Text c="dimmed" size="sm">—</Text>}
                    </Table.Td>
                    <Table.Td>
                      {credential.providerType === FunctionProviderType.Mcp && !credential.functionConfigurationId
                        ? <Badge color="orange" variant="light">Requires server scope</Badge>
                        : <Badge color={credential.isEnabled ? 'green' : 'gray'} variant="light">
                          {credential.isEnabled ? 'Enabled' : 'Disabled'}
                        </Badge>}
                    </Table.Td>
                    <Table.Td><Text size="sm" c="dimmed">{credential.functionAccountGroup}</Text></Table.Td>
                    <Table.Td>
                      <Menu shadow="md" width={180}>
                        <Menu.Target>
                          <ActionIcon aria-label={`Actions for credential #${credential.id}`} variant="subtle" color="gray" loading={testingId === credential.id}>
                            <IconDots size={16} />
                          </ActionIcon>
                        </Menu.Target>
                        <Menu.Dropdown>
                          <Menu.Item leftSection={<IconTestPipe size={14} />} onClick={() => void handleTest(credential)}
                            disabled={!providers.data?.some(p => p.providerType === credential.providerType &&
                              (!p.requiresConfiguration || !!credential.functionConfigurationId))}>
                            Test
                          </Menu.Item>
                          <Menu.Item leftSection={<IconEdit size={14} />} onClick={() => openEdit(credential)} disabled={!credential.providerType}>
                            Edit
                          </Menu.Item>
                          <Menu.Item leftSection={<IconTrash size={14} />} color="red" onClick={() => setDeleting(credential)}>
                            Delete
                          </Menu.Item>
                        </Menu.Dropdown>
                      </Menu>
                    </Table.Td>
                  </Table.Tr>
                ))
              )}
            </Table.Tbody>
          </Table>
          {page.pagination.total > 0 && <TablePagination {...page.pagination} />}
        </Card>
      </Stack>

      {deleting && <FunctionDeletionModal target={{ credential: deleting }} close={() => setDeleting(null)} reload={loadData} />}
      <Modal opened={showModal} onClose={() => { if (!saving) closeModal(); }} title={editing ? 'Edit Credential' : 'Add Credential'} size="lg">
        <Stack gap="md">
          <Select
            label="Provider Type"
            value={form.providerType}
            onChange={handleProviderChange}
            data={providers.options}
            disabled={!!editing}
            required
          />

          {editing ? (
            <TextInput
              label="Scope"
              value={editing.functionConfigurationId ? configName(editing.functionConfigurationId) : 'Provider-global'}
              description="Scope is fixed when the credential is created"
              disabled
            />
          ) : (
            <>
              <Select
                label="Scope"
                value={scopeValue}
                onChange={handleScopeChange}
                data={scoped ? scopeConfigOptions : [
                  { value: GLOBAL_SCOPE, label: 'Provider-global (shared by all configurations)' },
                  ...scopeConfigOptions,
                ]}
                allowDeselect={false}
                required={scoped}
                description={scoped ? 'Select the server that owns this credential.' : 'Global credentials are shared across configurations of this provider.'}
              />
              {scoped && !scopeConfigOptions.length && <Alert color="yellow">Create a server configuration first.</Alert>}
            </>
          )}

          <TextInput
            label="Key Name"
            placeholder="e.g., Acme MCP token"
            value={form.keyName}
            onChange={(e) => setForm({ ...form, keyName: e.target.value })}
            required
          />

          <PasswordInput
            label={isMcp ? 'Server Token' : 'API Key'}
            placeholder={editing ? '•••••••• (leave blank to keep current)' : 'Enter the secret'}
            value={form.apiKey}
            onChange={(e) => setForm({ ...form, apiKey: e.target.value })}
            description={editing ? 'Leave blank to keep the existing secret.' : undefined}
            required={!editing && providers.selected?.requiresApiKey}
          />

          <TextInput
            label="Base URL override (optional)"
            placeholder="Overrides the configuration's URL for this credential"
            value={form.baseUrl}
            onChange={(e) => setForm({ ...form, baseUrl: e.target.value })}
          />

          <NumberInput
            label="Account Group"
            description="0–32, groups credentials that share an upstream account/quota"
            value={form.functionAccountGroup}
            onChange={(value) => setForm({ ...form, functionAccountGroup: Number(value) })}
            min={0}
            max={32}
          />

          <Group gap="xl">
            <Checkbox
              label="Primary"
              checked={form.isPrimary}
              onChange={(e) => setForm({ ...form, isPrimary: e.currentTarget.checked })}
            />
            <Checkbox
              label="Enabled"
              checked={form.isEnabled}
              onChange={(e) => setForm({ ...form, isEnabled: e.currentTarget.checked })}
            />
          </Group>

          {isMcp && (
            <Alert color="blue" variant="light">
              {editing && !editing.functionConfigurationId
                ? 'Global MCP credentials are inactive. Create a separate credential for each server.'
                : 'Each MCP server needs a scoped credential. For an open server, leave the token blank when creating it.'}
            </Alert>
          )}

          <Group justify="flex-end" mt="md">
            <Button variant="subtle" onClick={closeModal} disabled={saving}>Cancel</Button>
            <Button loading={saving} disabled={!editing && (!providers.selected || (scoped && !form.functionConfigurationId))}
              onClick={() => void (editing ? handleUpdate() : handleCreate())}>
              {editing ? 'Update' : 'Create'}
            </Button>
          </Group>
        </Stack>
      </Modal>
    </Container>
  );
}
