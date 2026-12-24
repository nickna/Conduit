import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { ModelType, PricingModel, type ModelCostDto } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { ModelPricingDialog } from '@/components/models/ModelPricingDialog';
import presets from '../utils/pricingPresets.json';
import { ModelCostsTable } from './ModelCostsTable';
import { PriceSummary } from './PriceSummary';

jest.mock('next/navigation', () => ({ useRouter: () => ({}), useSearchParams: () => new URLSearchParams() }));
jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));

const video: ModelCostDto = {
  id: 4, costName: 'Video', pricingModel: PricingModel.PerSecondVideo, modelType: ModelType.Video,
  pricingConfiguration: JSON.stringify(presets.perSecondVideo), inputCostPerMillionTokens: 0,
  outputCostPerMillionTokens: 0, modelProviderTypeAssociationIds: [23], associatedModelAliases: ['video'],
  createdAt: '2026-02-01', updatedAt: '2026-02-01', effectiveDate: '2026-02-01',
  isActive: true, supportsBatchProcessing: false, priority: 0,
};

it('shows the same base rate and multipliers on the table and both pricing dialogs', async () => {
  const admin = {
    modelCosts: { list: async () => ({ items: [video], totalCount: 1, totalPages: 1 }), getById: async () => video },
    modelMappings: { list: async () => [] },
  };
  jest.mocked(withAdminClient).mockImplementation(run => run(admin as never));
  const client = new QueryClient();
  const { unmount } = render(<MantineProvider env="test"><QueryClientProvider client={client}>
    <ModelCostsTable />
  </QueryClientProvider></MantineProvider>);
  expect(await screen.findByText('Base rate · $0.09/s')).toBeVisible();
  expect(screen.queryByText(/\$0\/1M/)).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Actions for Video' }));
  fireEvent.click(await screen.findByRole('menuitem', { name: 'View Details' }));
  const view = within(await screen.findByRole('dialog', { name: 'Model Pricing Details' }));
  expect(view.getByText('$0.09/s')).toBeVisible();
  expect(view.getByText('×0.5')).toBeVisible();
  unmount();

  const model = { name: 'Movie', identifiers: [{ id: 23, identifier: 'video', provider: 1, isPrimary: true, modelCostId: 4 }] };
  render(<MantineProvider env="test"><QueryClientProvider client={client}>
    <ModelPricingDialog model={model} mode="preview" onClose={jest.fn()} onSuccess={jest.fn()} />
  </QueryClientProvider></MantineProvider>);
  expect(await screen.findByText('$0.09/s')).toBeVisible();
  expect(screen.getByText('×0.5')).toBeVisible();
  expect(screen.queryByText(/\$0\/1M/)).not.toBeInTheDocument();
});

it.each([
  [PricingModel.PerVideo, '$0.28/video'],
  [PricingModel.PerSecondVideo, '$0.09/s'],
  [PricingModel.PerImage, '$0.04/image'],
  [PricingModel.InferenceSteps, '$0.00035/step'],
  [PricingModel.TieredTokens, 'In $400/1M · Out $2,200/1M'],
  [PricingModel.RulesBased, '$0.04/unit'],
] as const)('summarizes %s in its actual units', (pricingModel, expected) => {
  const price = { ...video, pricingModel, pricingConfiguration: JSON.stringify(presets[pricingModel]) };
  render(<MantineProvider env="test"><PriceSummary price={price} /></MantineProvider>);
  expect(screen.getByText(expected)).toBeInTheDocument();
  expect(screen.queryByText(/\$0\/1M/)).not.toBeInTheDocument();
});

it('distinguishes explicit zero, missing and small fractional rates', () => {
  const price = { ...video, modelType: ModelType.Chat, pricingModel: PricingModel.Standard,
    inputCostPerMillionTokens: 0.0000000001, audioCostPerMinute: 0.07,
    embeddingCostPerMillionTokens: 0.99, reasoningCostPerMillionTokens: 0.18, costPerSearchUnit: 0 };
  render(<MantineProvider env="test"><PriceSummary price={price} /></MantineProvider>);
  for (const value of ['$0.0000000001/1M tokens', '$0.07/min', '$0.99/1M tokens', '$0.18/1M tokens', '$0/1K units']) {
    expect(screen.getByText(value)).toBeInTheDocument();
  }
  expect(screen.queryByText('Cache write')).not.toBeInTheDocument();
});

it('does not fall back to free token pricing for invalid stored JSON', () => {
  render(<MantineProvider env="test"><PriceSummary price={{ ...video, pricingConfiguration: '{' }} /></MantineProvider>);
  expect(screen.getByText('Pricing unavailable')).toBeInTheDocument();
  expect(screen.queryByText(/\$0/)).not.toBeInTheDocument();
});
