import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import type { ReactNode } from 'react';
import Configurations from './configurations/page';
import Credentials from './credentials/page';
import Executions from './executions/page';

const mockConfig = {
  id: 7, configurationName: 'Search', providerType: 'exa', purpose: 'search', defaultExecutionMode: 'synchronous',
  providerSettings: '{"nested":{"keep":1,"old":2}}', parameterSchema: '{"type":"object"}',
  isEnabled: true, timeoutSeconds: 30, createdAt: '2026-01-01T00:00:00Z',
};
const mockCredential = {
  id: 4, providerType: 'exa', functionConfigurationId: 0, keyName: 'Lookup', maskedApiKey: '********',
  isPrimary: true, isEnabled: true, functionAccountGroup: 0, baseUrl: 'https://fixture.test',
};
const mockClient = {
  functionConfigurations: {
    list: async () => [
      mockConfig,
      { ...mockConfig, id: 8, configurationName: 'Weather', providerType: 'mcp' },
      { ...mockConfig, id: 9, configurationName: 'Forecast', providerType: 'mcp' },
    ],
    getSupportedProviders: async () => [
      { providerType: 'exa', requiresConfiguration: false, requiresApiKey: true, requiresBaseUrl: false },
      { providerType: 'mcp', requiresConfiguration: true, requiresApiKey: false, requiresBaseUrl: true },
    ],
    create: jest.fn(), update: jest.fn(), deleteById: jest.fn(), previewDeletion: jest.fn(),
  },
  functionCredentials: {
    listPage: async () => ({ data: [mockCredential], pagination: { page: 1, pageSize: 50, totalItems: 1, totalPages: 1 } }),
    create: jest.fn(), update: jest.fn(), deleteById: jest.fn(),
  },
  functionExecutions: {
    getByState: async () => [],
    getByConfigurationPage: async () => ({ data: [], pagination: { totalItems: 0, page: 1, pageSize: 50, totalPages: 0 } }),
    cleanup: jest.fn(), previewCleanup: jest.fn(),
  },
};
jest.mock('@/lib/client/adminClient', () => ({
  useAdminClient: () => ({
    executeWithAdmin: (operation: (client: typeof mockClient) => Promise<unknown>) => operation(mockClient),
  }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));
jest.mock('@/components/functions/TestFunctionModal', () => ({ TestFunctionModal: () => null }));

function show(page: ReactNode) {
  render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <MantineProvider env="test">{page}</MantineProvider>
    </QueryClientProvider>,
  );
}

async function menu(kind: 'configuration' | 'credential', action: string) {
  fireEvent.click(await screen.findByRole('button', { name: `Actions for ${kind} #${kind === 'credential' ? 4 : 7}` }));
  fireEvent.click(await screen.findByRole('menuitem', { name: action }));
  return within(await screen.findByRole('dialog'));
}

async function add(name: string) {
  const button = screen.getByRole('button', { name });
  await waitFor(() => expect(button).toBeEnabled());
  fireEvent.click(button);
  return within(await screen.findByRole('dialog'));
}

async function choose(label: RegExp, name: string) {
  fireEvent.click(screen.getByRole('combobox', { name: label }));
  fireEvent.click(await screen.findByRole('option', { name }));
}

beforeAll(() => { HTMLElement.prototype.scrollIntoView = jest.fn(); });
beforeEach(() => { jest.clearAllMocks(); });

it('previews dependent records, permits cancellation and disables a configuration with history', async () => {
  const client = mockClient.functionConfigurations;
  client.previewDeletion.mockResolvedValue({ configurationName: 'Search', scopedCredentials: 2, costMappings: 1, executions: 3, callAudits: 1 });
  show(<Configurations />);
  const dialog = await menu('configuration', 'Delete');
  expect(await dialog.findByText(/Scoped credentials 2/)).toBeVisible();
  expect(dialog.queryByRole('button', { name: 'Delete configuration' })).toBeNull();
  fireEvent.click(dialog.getByRole('button', { name: 'Cancel' }));
  expect(client.deleteById).not.toHaveBeenCalled();
  const second = await menu('configuration', 'Delete');
  fireEvent.click(await second.findByRole('button', { name: 'Disable configuration' }));
  expect(client.update).toHaveBeenCalledWith(7, { isEnabled: false });
  expect(client.deleteById).not.toHaveBeenCalled();
});

it('confirms a deletion for the exact unused configuration', async () => {
  const client = mockClient.functionConfigurations;
  client.previewDeletion.mockResolvedValue({ configurationName: 'Search', scopedCredentials: 0, costMappings: 0, executions: 0, callAudits: 0 });
  show(<Configurations />);
  const dialog = await menu('configuration', 'Delete');
  expect(client.deleteById).not.toHaveBeenCalled();
  fireEvent.click(await dialog.findByRole('button', { name: 'Delete configuration' }));
  expect(client.deleteById).toHaveBeenCalledWith(7);
});

it('does not offer deletion when the impact cannot be verified', async () => {
  const client = mockClient.functionConfigurations;
  client.previewDeletion.mockRejectedValueOnce(new Error('offline'));
  show(<Configurations />);
  const dialog = await menu('configuration', 'Delete');
  expect(await dialog.findByText(/Could not verify dependent records/)).toBeVisible();
  expect(dialog.queryByRole('button', { name: 'Delete configuration' })).toBeNull();
  fireEvent.click(dialog.getByRole('button', { name: 'Cancel' }));
  expect(client.deleteById).not.toHaveBeenCalled();
});

it('confirms the credential name before deleting', async () => {
  show(<Credentials />);
  const dialog = await menu('credential', 'Delete');
  expect(dialog.getByText('Lookup (#4)')).toBeVisible();
  expect(mockClient.functionCredentials.deleteById).not.toHaveBeenCalled();
  fireEvent.click(dialog.getByRole('button', { name: 'Delete credential' }));
  expect(mockClient.functionCredentials.deleteById).toHaveBeenCalledWith(4);
});

it('sends only a changed credential name with a masked, global record', async () => {
  show(<Credentials />);
  const dialog = await menu('credential', 'Edit');
  expect(dialog.getByRole('combobox', { name: /Provider Type/ })).toHaveValue('Exa');
  expect(dialog.getByLabelText(/API Key/)).toHaveValue('');
  fireEvent.change(dialog.getByLabelText(/Key Name/), { target: { value: 'New name' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Update' }));
  expect(mockClient.functionCredentials.update).toHaveBeenCalledWith(4, { keyName: 'New name' });
});

it('discards stale credential identifiers, tokens and endpoints, and requires an explicit server', async () => {
  show(<Credentials />);
  const dialog = await add('Add Credential');
  await choose(/Scope/, 'Search');
  fireEvent.change(dialog.getByLabelText(/API Key/), { target: { value: 'fixture' } });
  fireEvent.change(dialog.getByLabelText(/Base URL/), { target: { value: 'https://old.test' } });
  await choose(/Provider Type/, 'MCP Server');
  expect(dialog.getByRole('combobox', { name: /Scope/ })).toHaveValue('');
  expect(dialog.getByLabelText(/Server Token/)).toHaveValue('');
  expect(dialog.getByLabelText(/Base URL/)).toHaveValue('');
  expect(dialog.getByRole('button', { name: 'Create' })).toBeDisabled();
  await choose(/Scope/, 'Weather');
  await choose(/Provider Type/, 'Exa');
  expect(dialog.getByRole('combobox', { name: /Scope/ })).toHaveValue('Provider-global (shared by all configurations)');
  await choose(/Provider Type/, 'MCP Server');
  expect(dialog.getByRole('button', { name: 'Create' })).toBeDisabled();
  await choose(/Scope/, 'Weather');
  fireEvent.change(dialog.getByLabelText(/Key Name/), { target: { value: 'Open' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Create' }));
  expect(mockClient.functionCredentials.create).toHaveBeenCalledWith(expect.objectContaining({
    functionConfigurationId: 8, providerType: 'mcp', apiKey: undefined, baseUrl: undefined,
  }));
});

it('offers only runnable providers and clears hidden settings on configuration changes', async () => {
  show(<Configurations />);
  const dialog = await add('Create Configuration');
  fireEvent.change(dialog.getByLabelText(/Configuration Name/), { target: { value: 'Custom' } });
  await choose(/Provider Type/, 'MCP Server');
  expect(dialog.getByRole('button', { name: 'Create' })).toBeDisabled();
  fireEvent.change(dialog.getByLabelText(/MCP Server URL/), { target: { value: 'https://mcp.test' } });
  fireEvent.change(dialog.getByLabelText(/MCP Settings/), { target: { value: '{"authHeader":"Test"}' } });
  await choose(/Provider Type/, 'Exa');
  expect(dialog.getByLabelText(/Metadata/)).toHaveValue('');
  expect(dialog.queryByLabelText(/Execution Mode/)).toBeNull();
  fireEvent.click(dialog.getByRole('button', { name: 'Create' }));
  expect(mockClient.functionConfigurations.create).toHaveBeenCalledWith(expect.objectContaining({
    providerType: 'exa', baseUrl: undefined, providerSettings: '',
  }));
});

it('never carries an existing token or URL override to a different server on the same provider', async () => {
  show(<Credentials />);
  const dialog = await add('Add Credential');
  await choose(/Provider Type/, 'MCP Server');
  await choose(/Scope/, 'Weather');
  fireEvent.change(dialog.getByLabelText(/Server Token/), { target: { value: 'fixture' } });
  fireEvent.change(dialog.getByLabelText(/Base URL/), { target: { value: 'https://old.test' } });
  await choose(/Scope/, 'Forecast');
  expect(dialog.getByLabelText(/Server Token/)).toHaveValue('');
  expect(dialog.getByLabelText(/Base URL/)).toHaveValue('');
  fireEvent.change(dialog.getByLabelText(/Key Name/), { target: { value: 'New scope' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Create' }));
  expect(mockClient.functionCredentials.create).toHaveBeenCalledWith(expect.objectContaining({
    functionConfigurationId: 9, providerType: 'mcp', apiKey: undefined, baseUrl: undefined,
  }));
});

it('merges nested JSON removals and clears the previous schema without overwriting untouched settings', async () => {
  show(<Configurations />);
  const dialog = await menu('configuration', 'Edit');
  fireEvent.change(dialog.getByLabelText(/Metadata/), { target: { value: '{"nested":{"keep":1}}' } });
  fireEvent.change(dialog.getByLabelText(/Parameter Schema/), { target: { value: '' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Update' }));
  expect(mockClient.functionConfigurations.update).toHaveBeenCalledWith(7, {
    providerSettings: '{"nested":{"old":null}}', parameterSchema: '{"type":null}',
  });
});

it('previews a selected configuration and binds deletion to the reviewed age, cutoff and count', async () => {
  const cutoff = '2026-01-01T12:00:00Z';
  const client = mockClient.functionExecutions;
  client.previewCleanup.mockResolvedValueOnce({ cutoff, affectedCount: 1 }).mockResolvedValue({ cutoff, affectedCount: 3 });
  client.cleanup.mockResolvedValue({ deletedCount: 3, message: 'Deleted 3 executions' });
  show(<Executions />);
  await choose(/^Configuration$/, 'Search');
  const dialog = await add('Cleanup Old');
  expect(dialog.getByText(/Search \(#7\)/)).toBeVisible();
  fireEvent.change(dialog.getByLabelText(/Older than/), { target: { value: '14' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Preview cleanup' }));
  expect(await dialog.findByText(/1 eligible execution\. Only requests submitted before/)).toBeVisible();
  expect(client.cleanup).not.toHaveBeenCalled();
  fireEvent.change(dialog.getByLabelText(/Older than/), { target: { value: '' } });
  expect(dialog.queryByRole('button', { name: 'Delete eligible executions' })).toBeNull();
  expect(dialog.getByRole('button', { name: 'Preview cleanup' })).toBeDisabled();
  fireEvent.change(dialog.getByLabelText(/Older than/), { target: { value: '14' } });
  fireEvent.click(dialog.getByRole('button', { name: 'Preview cleanup' }));
  expect(await dialog.findByText(/3 eligible executions/)).toBeVisible();
  fireEvent.click(dialog.getByRole('button', { name: 'Delete eligible executions' }));
  expect(client.cleanup).toHaveBeenCalledWith({ olderThanDays: 14, functionConfigurationId: 7, state: undefined, cutoff, expectedCount: 3 });
});
