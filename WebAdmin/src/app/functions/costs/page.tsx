'use client';

import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { usePaginatedData } from '@/hooks/usePaginatedData';
import { TablePagination } from '@/components/common/TablePagination';
import {
  Alert,
  MultiSelect,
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
  Textarea,
  NumberInput,
  Checkbox,
  Modal,
  Card,
  LoadingOverlay,
  ActionIcon,
  Menu,
  Grid
} from '@mantine/core';
import {
  IconPlus,
  IconRefresh,
  IconEdit,
  IconTrash,
  IconSearch,
  IconDots,
  IconTrashX
} from '@tabler/icons-react';
import { notify } from '@/lib/notifications';
import { modals } from '@mantine/modals';
import { useAdminClient } from '@/lib/client/adminClient';
import {
  FunctionCostDto,
  FunctionProviderType,
  FunctionPurpose,
  FunctionPricingModel,
  getProviderTypeName,
  getPurposeName,
  getPricingModelName,
  getAvailableFunctionProviders,
} from '../types';

import { getErrorStatusCode } from '@/lib/conduit-common';
import { describeRate, priceChanges, priceForm, rateUnit, supportsHybrid, template } from './priceForm';

export default function FunctionCostsPage() {
  const { executeWithAdmin } = useAdminClient();
  const { data: costs = [], error: loadError, isLoading: loading, refetch: loadCosts } = useQuery({
    queryKey: ['function-costs'],
    queryFn: ({ signal }) => executeWithAdmin(client => client.functionCosts.list({ signal })),
  });
  const [showModal, setShowModal] = useState(false);
  const [editingCost, setEditingCost] = useState<FunctionCostDto | null>(null);
  const [searchTerm, setSearchTerm] = useState('');

  const [formData, setFormData] = useState(() => priceForm());
  const [saving, setSaving] = useState(false);
  const [formError, setFormError] = useState<string>();
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const queries = useQueryClient();
  const configs = useQuery({
    queryKey: ['function-configurations'],
    queryFn: ({ signal }) => executeWithAdmin(client => client.functionConfigurations.list({ signal })),
  });
  const options = (configs.data ?? []).map(item => ({
    value: String(item.id),
    label: `${item.configurationName} (#${item.id})`,
    disabled: item.providerType !== formData.providerType || !!(formData.purpose && item.purpose !== formData.purpose),
  }));
  const effective = useQuery({
    queryKey: ['effective-function-price', selectedId],
    enabled: selectedId !== null,
    retry: false,
    queryFn: async ({ signal }) => {
      try {
        return await executeWithAdmin(client => client.functionCosts.getByConfiguration(Number(selectedId), { signal }));
      } catch (error) {
        if (getErrorStatusCode(error) === 404) return null;
        throw error;
      }
    },
  });
  const refreshPrices = async () => {
    await Promise.all([loadCosts(), queries.invalidateQueries({ queryKey: ['effective-function-price'] })]);
  };
  const rate = rateUnit(formData.pricingModel);

  const handleSave = async () => {
    if (saving) return;
    setSaving(true);
    setFormError(undefined);
    try {
      const changes = priceChanges(formData, editingCost ?? undefined);
      const saved = await executeWithAdmin(client => editingCost
        ? client.functionCosts.update(editingCost.id, changes)
        : client.functionCosts.create({
            ...changes,
            costName: formData.costName.trim(),
            providerType: formData.providerType,
            pricingModel: formData.pricingModel,
          }));
      notify.success('Function price saved');
      setSelectedId(saved.functionConfigurationIds.length ? String(saved.functionConfigurationIds[0]) : null);
      setShowModal(false);
      await refreshPrices();
    } catch (error) {
      setFormError(error instanceof Error ? error.message : 'Failed to save the function price.');
    } finally {
      setSaving(false);
    }
  };

  const handleDelete = (id: number) => {
    modals.openConfirmModal({
      title: 'Delete Cost Configuration',
      children: (
        <Text size="sm">
          Are you sure you want to delete this cost configuration? This action cannot be undone.
        </Text>
      ),
      labels: { confirm: 'Delete', cancel: 'Cancel' },
      confirmProps: { color: 'red' },
      onConfirm: () => {
        void (async () => {
          try {
            await executeWithAdmin(client =>
              client.functionCosts.deleteById(id)
            );
            notify.success('Cost configuration deleted successfully');
            await refreshPrices();
          } catch (err) {
            notify.error(err, 'Failed to delete cost');
          }
        })();
      },
    });
  };

  const handleClearCache = () => {
    modals.openConfirmModal({
      title: 'Clear Cost Calculation Cache',
      children: (
        <Text size="sm">
          Clear cached prices for future executions? Previously settled charges stay unchanged.
        </Text>
      ),
      labels: { confirm: 'Clear Cache', cancel: 'Cancel' },
      confirmProps: { color: 'orange' },
      onConfirm: () => {
        void (async () => {
          try {
            await executeWithAdmin(client =>
              client.functionCosts.clearCache()
            );
            notify.success('Cache cleared successfully');
            await refreshPrices();
          } catch (err) {
            notify.error(err, 'Failed to clear cache');
          }
        })();
      },
    });
  };

  const openModal = (cost?: FunctionCostDto) => {
    setEditingCost(cost ?? null);
    setFormData(priceForm(cost));
    setFormError(undefined);
    setShowModal(true);
  };

  const filteredCosts = costs.filter((cost) =>
    cost.costName.toLowerCase().includes(searchTerm.toLowerCase()) ||
    (cost.description ?? '').toLowerCase().includes(searchTerm.toLowerCase())
  );
  const paging = usePaginatedData(filteredCosts);

  return (
    <Container size="xl">
      <Stack gap="md">
        <Group justify="space-between" align="flex-end">
          <div>
            <Title order={2}>Function Cost Management</Title>
            <Text c="dimmed" size="sm" mt={4}>
              Configure pricing models and cost tracking for function executions
            </Text>
          </div>
          <Group gap="xs">
            <Button
              leftSection={<IconTrashX size={16} />}
              variant="subtle"
              color="orange"
              onClick={() => void handleClearCache()}
            >
              Clear Cache
            </Button>
            <Button
              leftSection={<IconRefresh size={16} />}
              variant="subtle"
              onClick={() => { void refreshPrices(); void configs.refetch(); }}
            >
              Refresh
            </Button>
            <Button
              leftSection={<IconPlus size={16} />}
              onClick={() => openModal()}
            >
              Create Cost
            </Button>
          </Group>
        </Group>

        <Card withBorder>
          <Stack gap="xs">
            <Select
              label="Effective price by function"
              description="Highest priority wins. Ties favor the most recent effective date. A provider-reported charge takes precedence."
              placeholder="Choose a configuration to check its current price"
              data={options.map(({ value, label }) => ({ value, label }))}
              searchable
              clearable
              value={selectedId}
              onChange={setSelectedId}
              disabled={configs.isLoading || configs.isError}
            />
            {configs.isError && <Text c="red">Could not load configurations. Refresh to try again.</Text>}
            {selectedId && effective.isFetching && <Text size="sm">Checking effective price…</Text>}
            {selectedId && !effective.isFetching && effective.isError && <Text c="red">Could not check the effective price.</Text>}
            {selectedId && effective.isSuccess && !effective.isFetching && (
              <Text size="sm" fw={500}>
                {effective.data
                  ? `${effective.data.costName} · ${describeRate(effective.data)} · Priority ${effective.data.priority}`
                  : 'No active price currently applies to this configuration.'}
              </Text>
            )}
          </Stack>
        </Card>
        <TextInput
          placeholder="Search costs..."
          value={searchTerm}
          onChange={(e) => { setSearchTerm(e.target.value); paging.handlePageChange(1); }}
          leftSection={<IconSearch size={16} />}
        />

        <Card withBorder>
          <LoadingOverlay visible={loading} />
          {loadError && <Text c="red">Failed to load function costs. {loadError.message}</Text>}
          <Table.ScrollContainer minWidth={900}>
            <Table striped highlightOnHover>
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>Name</Table.Th>
                  <Table.Th>Provider</Table.Th>
                  <Table.Th>Purpose</Table.Th>
                  <Table.Th>Pricing Model</Table.Th>
                  <Table.Th>Assigned functions</Table.Th>
                  <Table.Th>Priority</Table.Th>
                  <Table.Th>Status</Table.Th>
                  <Table.Th>Effective Date</Table.Th>
                  <Table.Th>Actions</Table.Th>
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {filteredCosts.length === 0 ? (
                  <Table.Tr>
                    <Table.Td colSpan={9}>
                      <Text ta="center" c="dimmed" py="xl">
                        No costs found
                      </Text>
                    </Table.Td>
                  </Table.Tr>
                ) : (
                  paging.paginatedData.map((cost) => (
                    <Table.Tr key={cost.id}>
                      <Table.Td>
                        <div>
                          <Text fw={500}>{cost.costName}</Text>
                          {cost.description && (
                            <Text size="sm" c="dimmed">{cost.description}</Text>
                          )}
                        </div>
                      </Table.Td>
                      <Table.Td>{getProviderTypeName(cost.providerType)}</Table.Td>
                      <Table.Td>{cost.purpose ? getPurposeName(cost.purpose) : '-'}</Table.Td>
                      <Table.Td>
                        {getPricingModelName(cost.pricingModel)}
                        <Text size="xs" c="dimmed">{describeRate(cost)}</Text>
                      </Table.Td>
                      <Table.Td>
                        {cost.functionConfigurationIds.length
                          ? cost.functionConfigurationIds.map(id => configs.data?.find(item => item.id === id)?.configurationName ?? `#${id}`).join(', ')
                          : <Badge color="orange">Unassigned</Badge>}
                      </Table.Td>
                      <Table.Td>{cost.priority}</Table.Td>
                      <Table.Td>
                        <Badge color={cost.isActive ? 'green' : 'gray'} variant="light">
                          {cost.isActive ? 'Active' : 'Inactive'}
                        </Badge>
                      </Table.Td>
                      <Table.Td>
                        <div>
                          <Text size="sm" c="dimmed">
                            {new Date(cost.effectiveDate).toLocaleDateString()}
                          </Text>
                          {cost.expiryDate && (
                            <Text size="xs" c="dimmed">
                              Expires: {new Date(cost.expiryDate).toLocaleDateString()}
                            </Text>
                          )}
                        </div>
                      </Table.Td>
                      <Table.Td>
                        <Menu shadow="md" width={200}>
                          <Menu.Target>
                            <ActionIcon aria-label={`Actions for ${cost.costName}`} variant="subtle" color="gray">
                              <IconDots size={16} />
                            </ActionIcon>
                          </Menu.Target>
                          <Menu.Dropdown>
                            <Menu.Item
                              leftSection={<IconEdit size={14} />}
                              onClick={() => openModal(cost)}
                            >
                              Edit
                            </Menu.Item>
                            <Menu.Item
                              leftSection={<IconTrash size={14} />}
                              color="red"
                              onClick={() => void handleDelete(cost.id)}
                            >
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
          </Table.ScrollContainer>
          {paging.totalItems > 0 && (
            <TablePagination total={paging.totalItems} page={paging.page} pageSize={paging.pageSize}
              onPageChange={paging.handlePageChange} onPageSizeChange={paging.handlePageSizeChange} />
          )}
        </Card>
      </Stack>

      <Modal
        opened={showModal}
        onClose={() => { if (!saving) setShowModal(false); }}
        title={editingCost ? 'Edit Cost Configuration' : 'Create Cost Configuration'}
        size="xl"
      >
        <Grid gap="md">
          <Grid.Col span={{ base: 12, sm: 6 }}>
            <Stack gap="md">
              <TextInput
                label="Cost Name"
                placeholder="e.g., Exa Standard Pricing"
                value={formData.costName}
                onChange={(e) => setFormData({ ...formData, costName: e.target.value })}
                required
              />

              <Select
                label="Provider Type"
                value={formData.providerType.toString()}
                disabled={!!editingCost}
                allowDeselect={false}
                onChange={(value) => {
                  if (!value) return;
                  const providerType = value as FunctionProviderType;
                  const pricingModel = formData.pricingModel === 'hybrid' && !supportsHybrid(providerType)
                    ? FunctionPricingModel.FlatRate : formData.pricingModel;
                  setFormData({ ...formData, providerType, pricingModel, functionConfigurationIds: [],
                    rate: template(pricingModel, providerType) });
                }}
                data={getAvailableFunctionProviders().map(p => ({
                  value: p.value.toString(),
                  label: p.label
                }))}
                required
              />

              <Select
                label="Purpose"
                placeholder="Any"
                value={formData.purpose?.toString() ?? ''}
                onChange={(value) => setFormData({ ...formData, purpose: value ? value as FunctionPurpose : null })}
                data={[
                  { value: '', label: 'Any' },
                  { value: FunctionPurpose.Search.toString(), label: 'Search' },
                  { value: FunctionPurpose.Answer.toString(), label: 'Answer' },
                  { value: FunctionPurpose.ContentRetrieval.toString(), label: 'Content Retrieval' },
                  { value: FunctionPurpose.RAG.toString(), label: 'RAG' },
                ]}
              />

              <Select
                label="Pricing Model"
                value={formData.pricingModel.toString()}
                allowDeselect={false}
                onChange={(value) => {
                  if (!value) return;
                  const pricingModel = value as FunctionPricingModel;
                  setFormData({ ...formData, pricingModel, rate: template(pricingModel, formData.providerType) });
                }}
                data={[
                  { value: FunctionPricingModel.FlatRate.toString(), label: 'Flat Rate' },
                  { value: FunctionPricingModel.PerResult.toString(), label: 'Per Result' },
                  { value: FunctionPricingModel.PerToken.toString(), label: 'Per Token' },
                  { value: FunctionPricingModel.TimeBased.toString(), label: 'Time Based' },
                  { value: FunctionPricingModel.Tiered.toString(), label: 'Tiered' },
                  { value: FunctionPricingModel.Hybrid.toString(), label: 'Hybrid', disabled: !supportsHybrid(formData.providerType) },
                ]}
                required
              />

              <NumberInput
                label="Priority"
                description="Higher priority = used first when multiple costs match"
                value={formData.priority}
                onChange={(value) => setFormData({ ...formData, priority: Number(value) })}
                min={0}
              />

              <TextInput
                label="Effective date (UTC)"
                type="datetime-local"
                step={1}
                value={formData.effectiveDate}
                onChange={(e) => setFormData({ ...formData, effectiveDate: e.target.value })}
                required
              />

              <TextInput
                label="Expiry date (UTC)"
                type="datetime-local"
                step={1}
                value={formData.expiryDate}
                onChange={(e) => setFormData({ ...formData, expiryDate: e.target.value })}
              />

              <Checkbox
                label="Active"
                checked={formData.isActive}
                onChange={(e) => setFormData({ ...formData, isActive: e.currentTarget.checked })}
              />

              <Textarea
                label="Description"
                placeholder="Optional description"
                value={formData.description}
                onChange={(e) => setFormData({ ...formData, description: e.target.value })}
                rows={3}
              />
            </Stack>
          </Grid.Col>

          <Grid.Col span={{ base: 12, sm: 6 }}>
            <Stack gap="md">
              <MultiSelect
                label="Assigned functions"
                description="Only these configurations can use this price. Choose the same provider and purpose."
                data={options}
                value={formData.functionConfigurationIds.map(String)}
                onChange={values => setFormData({ ...formData, functionConfigurationIds: values.map(Number) })}
                disabled={configs.isLoading || configs.isError}
                searchable
                clearable
                nothingFoundMessage="No matching functions"
              />
              {configs.isError && <Alert color="red">Could not load functions. Refresh before saving.</Alert>}
              {!formData.functionConfigurationIds.length && (
                <Alert color="orange">Unassigned prices do not apply to any executions.</Alert>
              )}
              {rate ? (
                <TextInput
                  label={`USD per ${rate.unit}`}
                  description="Up to eight decimal places. Enter 0 for a free rate."
                  type="number"
                  step="0.00000001"
                  min={0}
                  value={formData.rate}
                  onChange={event => setFormData({ ...formData, rate: event.currentTarget.value })}
                  required
                />
              ) : (
                <Textarea
                  label="Pricing configuration (JSON)"
                  description="Replace null rates with dollar amounts. Only the selected pricing model is used."
                  value={formData.rate}
                  onChange={event => setFormData({ ...formData, rate: event.currentTarget.value })}
                  rows={18}
                  styles={{ input: { fontFamily: 'monospace', fontSize: '12px' } }}
                  required
                />
              )}
              {formError && <Alert color="red">{formError}</Alert>}
            </Stack>
          </Grid.Col>
        </Grid>
        <Group justify="flex-end" mt="md">
          <Button variant="subtle" disabled={saving} onClick={() => setShowModal(false)}>Cancel</Button>
          <Button loading={saving} disabled={!configs.isSuccess} onClick={() => void handleSave()}>
            {editingCost ? 'Update' : 'Create'}
          </Button>
        </Group>
      </Modal>
    </Container>
  );
}
