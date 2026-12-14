import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';

import { withAdminClient } from '@/lib/client/adminClient';
import { CatalogUpdateButton } from './CatalogUpdateButton';

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn() } }));

const models = {
  getCatalogManifest: jest.fn(),
  previewCatalog: jest.fn(),
  applyCatalog: jest.fn(),
};
const manifest = {
  catalogVersion: '2026.12.13.1',
  publishedAt: '2026-12-13T10:00:00Z',
  providers: [{ id: 'groq', name: 'Groq', modelCount: 2 }, { id: 'meta', name: 'Meta', modelCount: 1 }],
};
const preview = {
  catalogVersion: manifest.catalogVersion,
  token: 'reviewed',
  items: [
    {
      provider: 'groq', identifier: 'model', modelAction: 'create', priceAction: 'create',
      proposed: { inputPerMillionTokens: 1, outputPerMillionTokens: 3 },
    },
    {
      provider: 'meta', identifier: 'model', modelAction: 'unchanged', priceAction: 'local',
      current: { inputPerMillionTokens: 2, outputPerMillionTokens: 3 },
      proposed: { inputPerMillionTokens: 1, outputPerMillionTokens: 6 },
    },
    {
      provider: 'groq', identifier: 'audio', modelAction: 'unchanged', priceAction: 'shared',
      proposed: { audioPerMinute: 0.003 },
    },
  ],
};

function setup(initialMode: 'all' | 'pricing') {
  const queryClient = new QueryClient();
  const onApplied = jest.fn();
  const invalidate = jest.spyOn(queryClient, 'invalidateQueries');
  render(
    <MantineProvider env="test">
      <QueryClientProvider client={queryClient}>
        <CatalogUpdateButton initialMode={initialMode} onApplied={onApplied} />
      </QueryClientProvider>
    </MantineProvider>,
  );
  return { onApplied, invalidate };
}

beforeEach(() => {
  jest.clearAllMocks();
  jest.mocked(withAdminClient).mockImplementation(operation => operation({ models } as never));
  models.getCatalogManifest.mockResolvedValue(manifest);
  models.previewCatalog.mockResolvedValue(preview);
  models.applyCatalog.mockResolvedValue({ modelsCreated: 1, modelsUpdated: 0, pricesCreated: 1, pricesUpdated: 1, skipped: 1 });
});

it('only checks on request and keeps local and shared prices out of bulk selection', async () => {
  const { onApplied, invalidate } = setup('all');
  expect(models.getCatalogManifest).not.toHaveBeenCalled();
  fireEvent.click(screen.getByText('Check for catalog updates'));
  fireEvent.click(await screen.findByText('Preview changes'));
  const local = await screen.findByLabelText('Price meta model');
  const shared = screen.getByLabelText('Price groq audio');
  expect(models.previewCatalog).toHaveBeenCalledWith({ providers: ['groq', 'meta'], mode: 'all' });
  expect(models.applyCatalog).not.toHaveBeenCalled();
  expect(screen.getByText(/Input .*-50%/)).toBeInTheDocument();
  expect(screen.getByText(/Output .*\+100%/)).toBeInTheDocument();
  expect(local).not.toBeChecked();
  expect(shared).not.toBeChecked();

  fireEvent.click(screen.getByLabelText('Model groq model'));
  expect(screen.getByLabelText('Price groq model')).toBeDisabled();
  expect(screen.getByLabelText('Price groq model')).not.toBeChecked();
  expect(screen.getByText('Apply selected changes').closest('button')).toBeDisabled();
  fireEvent.click(screen.getByText('Select changes'));
  expect(local).not.toBeChecked();
  expect(shared).not.toBeChecked();
  fireEvent.change(screen.getByLabelText('Search provider or model'), { target: { value: 'meta' } });
  expect(screen.queryByLabelText('Price groq model')).not.toBeInTheDocument();
  fireEvent.click(screen.getByLabelText('Price meta model'));
  fireEvent.click(screen.getByText('Apply selected changes'));
  await waitFor(() => expect(onApplied).toHaveBeenCalledTimes(1));
  expect(models.applyCatalog).toHaveBeenCalledWith({
    token: 'reviewed', mode: 'all', providers: ['groq', 'meta'],
    selections: [
      { provider: 'groq', identifier: 'model', price: true, model: true },
      { provider: 'meta', identifier: 'model', price: true, model: false },
    ],
  });
  expect(invalidate).toHaveBeenCalledWith({ queryKey: ['model-costs'] });
});

it('previews the chosen provider, keeps non-billable statuses read-only and discards a stale review', async () => {
  models.previewCatalog.mockResolvedValue({
    ...preview,
    items: ['free', 'unavailable', 'dynamic', 'conflict', 'update'].map(priceAction => ({
      provider: 'groq', identifier: priceAction, modelAction: 'skip', priceAction,
      proposed: priceAction === 'update' ? { embeddingPerMillionTokens: 0.001 } : null,
    })),
  });
  models.applyCatalog.mockRejectedValue(new Error('Review a new preview.'));
  const { onApplied } = setup('pricing');
  fireEvent.click(screen.getByText('Check for pricing updates'));
  fireEvent.click(await screen.findByLabelText('Meta (1)'));
  fireEvent.click(screen.getByText('Preview changes'));
  expect(await screen.findByLabelText('Price groq update')).toBeChecked();
  expect(screen.getByText(/keep any existing price active/)).toBeInTheDocument();
  expect(models.previewCatalog).toHaveBeenCalledWith({ providers: ['groq'], mode: 'pricing' });
  expect(screen.queryAllByRole('checkbox')).toHaveLength(1);
  fireEvent.click(screen.getByText('Apply selected changes'));
  expect(await screen.findByText('Review a new preview.')).toBeInTheDocument();
  expect(screen.queryByText('Apply selected changes')).not.toBeInTheDocument();
  expect(onApplied).not.toHaveBeenCalled();
  expect(models.applyCatalog).toHaveBeenCalledTimes(1);
});

it('keeps the models-only review free of price actions and discards selections on back', async () => {
  models.previewCatalog.mockResolvedValue({
    ...preview,
    items: [{ provider: 'groq', identifier: 'model', modelAction: 'update', priceAction: 'skip' }],
  });
  setup('all');
  fireEvent.click(screen.getByText('Check for catalog updates'));
  fireEvent.click(await screen.findByLabelText('Models only'));
  fireEvent.click(screen.getByText('Preview changes'));
  expect(await screen.findByLabelText('Model groq model')).toBeChecked();
  expect(screen.queryByLabelText('Price groq model')).not.toBeInTheDocument();
  expect(models.previewCatalog).toHaveBeenCalledWith({ providers: ['groq', 'meta'], mode: 'models' });
  fireEvent.click(screen.getByText('Back'));
  const previewButton = await screen.findByRole('button', { name: 'Preview changes' });
  fireEvent.click(screen.getByText('Clear selection'));
  expect(previewButton).toBeDisabled();
  expect(models.applyCatalog).not.toHaveBeenCalled();
});
