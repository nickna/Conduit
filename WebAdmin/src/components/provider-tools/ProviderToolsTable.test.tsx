import { MantineProvider } from '@mantine/core';
import { ModalsProvider } from '@mantine/modals';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { withAdminClient } from '@/lib/client/adminClient';
import ProviderToolsPage from '@/app/provider-tools/page';

jest.mock('@/lib/client/adminClient', () => ({
  withAdminClient: jest.fn(),
  useAdminClient: () => ({ executeWithAdmin: withAdminClient }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));

const api = {
  getProviderTools: jest.fn(),
  getToolProviders: jest.fn(),
  getBillingUnits: jest.fn(),
  deleteProviderTool: jest.fn(),
  updateProviderTool: jest.fn(),
  createProviderTool: jest.fn(),
};

beforeEach(() => {
  jest.clearAllMocks();
  jest.mocked(withAdminClient).mockImplementation(run => run({ providerTools: api } as never));
  const tool = { id: 1, toolName: 'Search', isActive: true, provider: 'openAI', updatedAt: '2026-01-01T00:00:00Z' };
  api.getProviderTools.mockResolvedValue([
    { ...tool, costPerUnit: null },
    { ...tool, id: 2, toolName: 'Browse', costPerUnit: 0, billingUnit: 'request' },
  ]);
  api.getToolProviders.mockResolvedValue([{ name: 'OpenAI', value: 1 }]);
  api.getBillingUnits.mockResolvedValue(['request']);
  render(<MantineProvider env="test"><ModalsProvider>
    <QueryClientProvider client={new QueryClient()}><ProviderToolsPage /></QueryClientProvider>
  </ModalsProvider></MantineProvider>);
});

const click = async (name: string) => {
  const button = await screen.findByRole('button', { name });
  await act(async () => { fireEvent.click(button); });
};

it('does not reset edits, price an unconfigured tool, or duplicate reads', async () => {
  await click('Edit Search');
  expect(screen.getByText('Not configured')).toBeInTheDocument();
  expect(screen.getByText('$0 per request')).toBeInTheDocument();
  const description = screen.getByLabelText('Cost Description');
  fireEvent.change(description, { target: { value: 'New draft' } });
  await waitFor(() => expect(api.getBillingUnits).toHaveBeenCalledTimes(1));
  expect(description).toHaveValue('New draft');
  expect(screen.getByLabelText('Cost Per Unit')).toHaveValue('');
  await click('Update Tool');
  await waitFor(() => expect(api.getProviderTools).toHaveBeenCalledTimes(2));
  expect(api.updateProviderTool).toHaveBeenCalledWith(1, { costDescription: 'New draft' });
  expect(api.getBillingUnits).toHaveBeenCalledTimes(1);
});

it.each([
  ['Search', 1, '0', 0],
  ['Browse', 2, '', null],
])('can explicitly change the price for %s', async (name, id, value, costPerUnit) => {
  await click(`Edit ${name}`);
  fireEvent.change(screen.getByLabelText('Cost Per Unit'), { target: { value } });
  await click('Update Tool');
  await waitFor(() => expect(api.updateProviderTool).toHaveBeenCalledWith(id, { costPerUnit }));
});

it('rejects a cost that would round down to free', async () => {
  await click('Edit Search');
  fireEvent.change(screen.getByLabelText('Cost Per Unit'), { target: { value: '0.0000001' } });
  await click('Update Tool');
  expect(await screen.findByText(/at most six decimal places/)).toBeVisible();
  expect(api.updateProviderTool).not.toHaveBeenCalled();
});

it('refreshes only once on delete', async () => {
  await click('Delete Search');
  await click('Delete');
  await waitFor(() => expect(api.getProviderTools).toHaveBeenCalledTimes(2));
  expect(api.deleteProviderTool).toHaveBeenCalledWith(1);
});

it('creates an unpriced tool with a provider selected from the Admin options', async () => {
  await click('Add Tool');
  const provider = screen.getByPlaceholderText('Select a provider');
  fireEvent.click(provider);
  fireEvent.click(await screen.findByRole('option', { name: 'OpenAI' }));
  expect(provider).toHaveValue('OpenAI');
  fireEvent.change(screen.getByPlaceholderText(/code_execution/), { target: { value: 'Translate' } });
  await click('Create Tool');
  await waitFor(() => expect(api.createProviderTool).toHaveBeenCalledWith(expect.objectContaining({
    provider: 'openAI', toolName: 'Translate', costPerUnit: null,
  })));
  expect(api.getProviderTools).toHaveBeenCalledTimes(2);
});
