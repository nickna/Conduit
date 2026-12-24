import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { withAdminClient } from '@/lib/client/adminClient';
import { indexPricingAliases } from '@/app/model-costs/hooks/useModelCostsApi';
import { ModelPricingDialog } from './ModelPricingDialog';
import { ModelCostsTable } from '@/app/model-costs/components/ModelCostsTable';

jest.mock('next/navigation', () => ({ useRouter: () => ({}), useSearchParams: () => new URLSearchParams() }));
jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));
jest.mock('@/app/model-costs/components/ModelMappingSelector', () => ({
  ModelMappingSelector: ({ value }: { value: number[] }) => <div>Identifiers {value.join(', ')}</div>,
}));
jest.mock('./ModelCostPreviewModal', () => ({
  ModelCostPreviewModal: ({ modelCost }: { modelCost: { id: number } }) => <div>Preview {modelCost.id}</div>,
}));

const getById = jest.fn();
const update = jest.fn();
const list = jest.fn();
beforeEach(() => {
  jest.clearAllMocks();
  const admin = { modelCosts: { getById, update, list }, modelMappings: { list: jest.fn().mockResolvedValue([]) } };
  jest.mocked(withAdminClient).mockImplementation(run => run(admin as never));
});

function open(mode: 'preview' | 'edit') {
  const client = new QueryClient();
  const model = {
    id: 9, name: 'Display name',
    identifiers: [
      { id: 21, identifier: 'engine-a', provider: 1, isPrimary: true, modelCostId: 301 },
      { id: 22, identifier: 'engine-b', provider: 2, isPrimary: false, modelCostId: 302 },
      { id: 23, identifier: 'engine-c', provider: 3, isPrimary: false, modelCostId: null },
    ],
  };
  render(<MantineProvider env="test"><QueryClientProvider client={client}>
    <ModelPricingDialog model={model} mode={mode} onClose={jest.fn()} onSuccess={jest.fn()} />
  </QueryClientProvider></MantineProvider>);
  return client;
}

it.each(['preview', 'edit'] as const)('uses the selected provider price in %s', async mode => {
  getById.mockResolvedValue({
    id: 302, modelProviderTypeAssociationIds: [22], costName: 'Existing price', modelType: 'chat',
    pricingModel: 'standard', isActive: true, priority: 1, inputCostPerMillionTokens: 98765432.12345678,
    outputCostPerMillionTokens: 1, batchProcessingMultiplier: 1, supportsBatchProcessing: false,
  });
  open(mode);
  expect(getById).not.toHaveBeenCalled();
  fireEvent.click(screen.getByText(/engine-b/));
  expect(await screen.findByText(mode === 'edit' ? 'Identifiers 22' : 'Preview 302')).toBeInTheDocument();
  expect(getById).toHaveBeenCalledWith(302, expect.anything());
  if (mode === 'edit') {
    fireEvent.change(screen.getByDisplayValue('Existing price'), { target: { value: 'Renamed' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
    await waitFor(() => expect(update).toHaveBeenCalledWith(302, { costName: 'Renamed' }));
  }
});

it('allows creation only for an explicitly unpriced identifier', () => {
  open('edit');
  fireEvent.click(screen.getByText(/engine-c/));
  expect(screen.getByText('Identifiers 23')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Create Pricing' })).toBeInTheDocument();
  expect(getById).not.toHaveBeenCalled();
});

it('keeps the original pricing baseline after a background refresh while editing', async () => {
  const original = {
    id: 302, modelProviderTypeAssociationIds: [22], costName: 'Initial', modelType: 'chat',
    pricingModel: 'standard', isActive: true, priority: 1, inputCostPerMillionTokens: 10,
    outputCostPerMillionTokens: 1, supportsBatchProcessing: false,
  };
  getById.mockResolvedValueOnce(original).mockResolvedValue({ ...original, inputCostPerMillionTokens: 20 });
  const client = open('edit');
  fireEvent.click(screen.getByText(/engine-b/));
  fireEvent.change(await screen.findByDisplayValue('Initial'), { target: { value: 'My draft' } });
  await act(async () => { await client.invalidateQueries({ queryKey: ['model-costs'] }); });
  expect(getById).toHaveBeenCalledTimes(2);
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(update).toHaveBeenCalledWith(302, { costName: 'My draft' }));
});

it('saves a zero rate through Model Pricing and refreshes the list without resending historical rates', async () => {
  const price = {
    id: 302, modelProviderTypeAssociationIds: [22], associatedModelAliases: ['engine-b'],
    costName: 'Original', modelType: 'chat', pricingModel: 'standard', isActive: true,
    priority: 1, inputCostPerMillionTokens: 98765432.12345678, outputCostPerMillionTokens: 1,
    batchProcessingMultiplier: 1, supportsBatchProcessing: false, embeddingCostPerMillionTokens: 3,
    updatedAt: '2026-01-01T00:00:00Z',
  };
  const saved = { ...price, costName: 'Updated', embeddingCostPerMillionTokens: 0 };
  list.mockResolvedValueOnce({ items: [price], totalCount: 1, totalPages: 1 })
    .mockResolvedValue({ items: [saved], totalCount: 1, totalPages: 1 });
  update.mockResolvedValue(saved);
  render(<MantineProvider env="test"><QueryClientProvider client={new QueryClient()}>
    <ModelCostsTable />
  </QueryClientProvider></MantineProvider>);
  fireEvent.click(await screen.findByRole('button', { name: 'Actions for Original' }));
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Edit' }));
  fireEvent.change(screen.getByDisplayValue('Original'), { target: { value: 'Updated' } });
  fireEvent.change(screen.getByLabelText('Embedding Cost'), { target: { value: '0' } });
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(update).toHaveBeenCalledWith(302, { costName: 'Updated', embeddingCostPerMillionTokens: 0 }));
  expect(await screen.findByRole('button', { name: 'Actions for Updated' })).toBeInTheDocument();
});

it('blocks creation after a failed price read', async () => {
  getById.mockRejectedValue(new Error('Offline'));
  open('edit');
  fireEvent.click(screen.getByText(/engine-a/));
  expect(await screen.findByText('Offline')).toBeInTheDocument();
  expect(screen.queryByRole('button', { name: 'Create Pricing' })).toBeNull();
});

it('flags a shared pricing alias only when the associations differ', () => {
  const aliases = indexPricingAliases([
    { modelAlias: 'Shared', providerModelId: 'A', modelProviderTypeAssociationId: 1 },
    { modelAlias: 'shared', providerModelId: 'B', modelProviderTypeAssociationId: 2 },
    { modelAlias: 'Unique', providerModelId: 'A', modelProviderTypeAssociationId: 1 },
  ]);
  expect(aliases.get('shared')).toBeNull();
  expect(aliases.get('a')).toBe(1);
  expect(aliases.get('unique')).toBe(1);
});
