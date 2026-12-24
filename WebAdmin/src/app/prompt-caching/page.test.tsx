import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MantineProvider } from '@mantine/core';
import { ModalsProvider } from '@mantine/modals';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ConflictError } from '@/lib/conduit-common';
import PromptCachingPage from './page';

const mockConfiguration = {
  getPromptCachingConfig: jest.fn(), getPromptCachingCapabilities: jest.fn(),
  getPromptCachingAnalytics: jest.fn(), updatePromptCachingConfig: jest.fn(),
};
jest.mock('@/lib/client/adminClient', () => ({
  withAdminClient: (run: (client: { configuration: typeof mockConfiguration }) => unknown) =>
    run({ configuration: mockConfiguration }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));

const route = { provider: 'OpenRouter', modelPattern: 'anthropic/*' };
const policy = { schemaVersion: 3, enabled: true, rules: [
  { ...route, name: 'Current', strategy: 'Automatic', enabled: true, injectionPoints: [] },
] };
beforeEach(() => {
  jest.clearAllMocks();
  mockConfiguration.getPromptCachingConfig.mockResolvedValue(policy);
  mockConfiguration.getPromptCachingCapabilities.mockResolvedValue([{ ...route, strategies: ['Automatic'], ttls: [] }]);
  mockConfiguration.getPromptCachingAnalytics.mockResolvedValue({ requests: 12, readEvents: 4, eligibleMisses: 2 });
  mockConfiguration.updatePromptCachingConfig.mockResolvedValue(policy);
});
function open() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  render(<MantineProvider env="test"><ModalsProvider><QueryClientProvider client={client}>
    <PromptCachingPage />
  </QueryClientProvider></ModalsProvider></MantineProvider>);
}

it('shows the hit rate and latency difference for eligible requests', async () => {
  mockConfiguration.getPromptCachingAnalytics.mockResolvedValueOnce({
    readEvents: 4, eligibleMisses: 2, hitLatencyMs: 0, missLatencyMs: 35,
  });
  open();
  expect(await screen.findByText('66.7%')).toBeInTheDocument();
  expect(screen.getByText('35 ms')).toBeInTheDocument();
});

it('leaves the hit rate and latency difference blank without enough data', async () => {
  mockConfiguration.getPromptCachingAnalytics.mockResolvedValueOnce({
    readEvents: 0, eligibleMisses: 0, hitLatencyMs: null, missLatencyMs: 35,
  });
  open();
  expect(await screen.findAllByText('—')).toHaveLength(2);
});

it('keeps the focused draft when filters change and analytics fail', async () => {
  open();
  const name = await screen.findByDisplayValue('Current');
  name.focus();
  fireEvent.change(name, { target: { value: 'Draft' } });
  expect(screen.getByDisplayValue('Draft')).toHaveFocus();
  mockConfiguration.getPromptCachingAnalytics.mockRejectedValue(new Error('offline'));
  fireEvent.change(screen.getByLabelText('Alias filter'), { target: { value: 'chat' } });
  expect(await screen.findByText('Analytics unavailable')).toBeInTheDocument();
  expect(screen.getByDisplayValue('Draft')).toBeInTheDocument();
  expect(mockConfiguration.getPromptCachingConfig).toHaveBeenCalledTimes(1);
  fireEvent.click(screen.getByText('Save policy'));
  await waitFor(() => expect(mockConfiguration.updatePromptCachingConfig).toHaveBeenCalledWith({
    ...policy, rules: [expect.objectContaining({ name: 'Draft' })],
  }));
});

it('fails closed on a transport error or an unavailable capability catalog', async () => {
  mockConfiguration.getPromptCachingCapabilities.mockRejectedValueOnce(new Error('network'));
  open();
  expect(await screen.findByText('Policy unavailable')).toBeInTheDocument();
  expect(screen.queryByText('Save policy')).toBeNull();
  fireEvent.click(screen.getByText('Retry policy'));
  expect(await screen.findByDisplayValue('Current')).toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Save policy' })).toBeDisabled();
});

it('requires a second decision before replacing an invalid stored policy', async () => {
  mockConfiguration.getPromptCachingConfig.mockRejectedValueOnce(new ConflictError());
  open();
  fireEvent.click(await screen.findByText('Save policy'));
  expect(await screen.findByText('Replace policy')).toBeInTheDocument();
  fireEvent.click(screen.getByText('Cancel'));
  expect(mockConfiguration.updatePromptCachingConfig).not.toHaveBeenCalled();
});
