import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ViewModelModal } from './ViewModelModal';
import { EditModelSeriesModal } from './EditModelSeriesModal';
import { CreateModelSeriesModal } from './CreateModelSeriesModal';

const mockClient = {
  models: { getProviderMappings: jest.fn() },
  modelAuthors: { list: jest.fn() },
  modelSeries: { create: jest.fn(), update: jest.fn() },
};
jest.mock('@/lib/client/adminClient', () => ({
  withAdminClient: (run: (client: typeof mockClient) => unknown) => run(mockClient),
}));
jest.mock('@/hooks/useModelSeries', () => ({ useModelSeriesById: () => ({}) }));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));

function view() {
  render(<MantineProvider env="test"><QueryClientProvider client={new QueryClient()}>
    <ViewModelModal isOpen onClose={jest.fn()} model={{
      id: 4, name: 'Example', supportsChat: true, identifiers: [{ id: 1, identifier: 'demo', provider: 1, isPrimary: true }],
    }} />
  </QueryClientProvider></MantineProvider>);
}

it('does not turn a catalog identifier into a route', async () => {
  mockClient.models.getProviderMappings.mockResolvedValueOnce([]);
  view();
  expect(await screen.findByText('No provider mappings found')).toBeInTheDocument();
  expect(mockClient.models.getProviderMappings).toHaveBeenCalledWith(4, expect.objectContaining({ signal: expect.any(AbortSignal) as AbortSignal }));
});

it('distinguishes instances of one provider and shows disabled mappings and providers', async () => {
  mockClient.models.getProviderMappings.mockResolvedValueOnce([1, 2, 3].map(id => ({
    id, providerId: id, modelAlias: 'demo', isEnabled: id !== 2,
    provider: { displayName: 'Shared', isEnabled: id !== 3 },
  })));
  view();
  expect(await screen.findByText('Shared #1 · demo · Enabled')).toBeInTheDocument();
  expect(screen.getByText('Shared #2 · demo · Disabled')).toBeInTheDocument();
  expect(screen.getByText('Shared #3 · demo · Provider disabled')).toBeInTheDocument();
});

it('previews usable series defaults and sends only supported create fields', async () => {
  mockClient.modelAuthors.list.mockResolvedValueOnce([{ id: 3, name: 'Demo author' }]);
  render(<MantineProvider env="test">
    <CreateModelSeriesModal isOpen onSuccess={jest.fn()} onClose={jest.fn()} />
  </MantineProvider>);
  expect(screen.queryByLabelText(/Display Name|Active/)).toBeNull();
  fireEvent.click(screen.getByRole('checkbox', { name: 'Preview UI Components' }));
  expect(screen.getByRole('slider')).toBeInTheDocument();
  expect(screen.getByPlaceholderText('Enter a number...')).toHaveValue('2048');
  fireEvent.change(screen.getByPlaceholderText('e.g., GPT-4'), { target: { value: 'Demo' } });
  fireEvent.click(screen.getByPlaceholderText('Select an author'));
  fireEvent.click(await screen.findByText('Demo author'));
  fireEvent.click(screen.getByText('Create Series'));
  await waitFor(() => expect(mockClient.modelSeries.create).toHaveBeenCalledWith({
    name: 'Demo', authorId: 3, description: '',
    parameters: {
      temperature: { type: 'slider', label: 'Temperature', min: 0, max: 2, default: 1, step: 0.1 },
      max_tokens: { type: 'number', label: 'Max tokens', min: 1, max: 4096, default: 2048 },
    },
  }));
});

it.each([
  ['{"temperature":{"type":"slider"}}', { temperature: { min: null }, count: null }],
  ['', { temperature: null, count: null }],
] as const)('sends explicit removals from the series editor for %s', async (edited, expected) => {
  const series = {
    id: 3, name: 'Sample', parameters: { temperature: { type: 'slider', min: 1 }, count: { type: 'number' } },
  };
  mockClient.modelSeries.update.mockClear();
  render(<MantineProvider env="test">
    <EditModelSeriesModal isOpen series={series} onSuccess={jest.fn()} onClose={jest.fn()} />
  </MantineProvider>);
  fireEvent.change(screen.getByPlaceholderText('JSON parameters for UI generation...'), { target: { value: edited } });
  fireEvent.click(screen.getByText('Update Series'));
  await waitFor(() => expect(mockClient.modelSeries.update).toHaveBeenCalledWith(3,
    expect.objectContaining({ parameters: expected })));
});
