import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen } from '@testing-library/react';
import { withAdminClient } from '@/lib/client/adminClient';
import { indexPricingAliases } from '@/app/model-costs/hooks/useModelCostsApi';
import { ModelPricingDialog } from './ModelPricingDialog';

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));
jest.mock('./ModelCostEditorModal', () => ({
  ModelCostEditorModal: ({ existingCost, associationId }: { existingCost?: { id: number }; associationId: number }) =>
    <div>{existingCost ? `Edit ${existingCost.id}` : `Create for ${associationId}`}</div>,
}));
jest.mock('./ModelCostPreviewModal', () => ({
  ModelCostPreviewModal: ({ modelCost }: { modelCost: { id: number } }) => <div>Preview {modelCost.id}</div>,
}));

const getById = jest.fn();
beforeEach(() => {
  jest.clearAllMocks();
  jest.mocked(withAdminClient).mockImplementation(run => run({ modelCosts: { getById } } as never));
});

function open(mode: 'preview' | 'edit') {
  const model = {
    id: 9, name: 'Display name',
    identifiers: [
      { id: 21, identifier: 'engine-a', provider: 1, isPrimary: true, modelCostId: 301 },
      { id: 22, identifier: 'engine-b', provider: 2, isPrimary: false, modelCostId: 302 },
      { id: 23, identifier: 'engine-c', provider: 3, isPrimary: false, modelCostId: null },
    ],
  };
  render(<MantineProvider env="test"><QueryClientProvider client={new QueryClient()}>
    <ModelPricingDialog model={model} mode={mode} onClose={jest.fn()} onSuccess={jest.fn()} />
  </QueryClientProvider></MantineProvider>);
}

it.each(['preview', 'edit'] as const)('uses the selected provider price in %s', async mode => {
  getById.mockResolvedValue({ id: 302, modelProviderTypeAssociationIds: [22] });
  open(mode);
  expect(getById).not.toHaveBeenCalled();
  fireEvent.click(screen.getByText(/engine-b/));
  expect(await screen.findByText(mode === 'edit' ? 'Edit 302' : 'Preview 302')).toBeInTheDocument();
  expect(getById).toHaveBeenCalledWith(302, expect.anything());
});

it('allows creation only for an explicitly unpriced identifier', () => {
  open('edit');
  fireEvent.click(screen.getByText(/engine-c/));
  expect(screen.getByText('Create for 23')).toBeInTheDocument();
  expect(getById).not.toHaveBeenCalled();
});

it('blocks creation after a failed price read', async () => {
  getById.mockRejectedValue(new Error('Offline'));
  open('edit');
  fireEvent.click(screen.getByText(/engine-a/));
  expect(await screen.findByText('Offline')).toBeInTheDocument();
  expect(screen.queryByText(/Create for/)).toBeNull();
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
