import { keyStatus, localExpiry, expiryIso } from './keyStatus';
import { MantineProvider } from '@mantine/core';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import type { ReactNode } from 'react';
import { QueryProvider } from '@/lib/providers/QueryProvider';
import { CreateVirtualKeyModal } from './CreateVirtualKeyModal';
import { EditVirtualKeyModal } from './EditVirtualKeyModal';
import { EditVirtualKeyGroupModal } from './EditVirtualKeyGroupModal';
import { ViewVirtualKeyModal } from './ViewVirtualKeyModal';
import { WebAdminKeyAccess } from './WebAdminKeyAccess';

const mockAdmin = {
  virtualKeys: { get: jest.fn(), create: jest.fn<Promise<unknown>, [unknown]>(), update: jest.fn() },
  virtualKeyGroups: { listAll: jest.fn(), update: jest.fn() },
  modelMappings: { list: jest.fn() },
  functionConfigurations: { list: jest.fn() },
};
jest.mock('@/lib/client/adminClient', () => ({
  withAdminClient: (action: (client: typeof mockAdmin) => unknown) => action(mockAdmin),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));

const dates = { createdAt: '2026-12-01T00:00:00Z', updatedAt: '2026-12-01T00:00:00Z' };
const key = {
  id: 8, keyName: 'Test key', keyPrefix: 'prefix', virtualKeyGroupId: 7, isEnabled: true,
  functionConfigurationIds: [1, 2], rateLimitRpm: 50, rateLimitRpd: 3000, ...dates,
};
const group = {
  id: 7, groupName: 'Test group', balance: 10, lifetimeCreditsAdded: 10, lifetimeSpent: 0,
  rateLimitTpm: 100, maxParallelRequests: 5, virtualKeyCount: 1, ...dates,
};
function Wrapper({ children }: {children: ReactNode}) {
  return <MantineProvider env="test"><QueryProvider>{children}</QueryProvider></MantineProvider>;
}

beforeEach(() => {
  jest.clearAllMocks();
  mockAdmin.virtualKeys.get.mockResolvedValue(key);
  mockAdmin.virtualKeyGroups.listAll.mockResolvedValue([group]);
  mockAdmin.modelMappings.list.mockResolvedValue([]);
  mockAdmin.functionConfigurations.list.mockResolvedValue([
    { id: 1, configurationName: 'Search', isEnabled: true },
    { id: 2, configurationName: 'Legacy', isEnabled: false },
    { id: 3, configurationName: 'Index', isEnabled: true },
  ]);
});

it('opens the verified WebAdmin parent by ID without provisioning a key', async () => {
  (fetch as jest.Mock).mockResolvedValueOnce({ ok: true, json: async () => ({ virtualKeyId: 8 }) });
  const edit = jest.fn();
  render(<WebAdminKeyAccess onEdit={edit} />, { wrapper: Wrapper });
  fireEvent.click(screen.getByRole('button', { name: 'Edit WebAdmin key' }));
  await waitFor(() => expect(edit).toHaveBeenCalledWith(key));
  expect(mockAdmin.virtualKeys.get).toHaveBeenCalledWith('8');
  expect(mockAdmin.virtualKeys.create).not.toHaveBeenCalled();
});

it('sends only the explicitly cleared limit and preserves existing grants', async () => {
  render(<EditVirtualKeyModal opened virtualKey={key} onClose={jest.fn()} />, { wrapper: Wrapper });
  fireEvent.change(screen.getByLabelText('Requests per minute'), { target: { value: '' } });
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.virtualKeys.update).toHaveBeenCalledWith('8', { rateLimitRpm: null }));
});

it('preserves a literal asterisk unless an operator explicitly grants all models', async () => {
  const legacy = { ...key, allowedModels: ['*'] };
  const view = render(<EditVirtualKeyModal opened virtualKey={legacy} onClose={jest.fn()} />, { wrapper: Wrapper });
  expect(screen.getByText(/The saved \* is a literal value/)).toBeInTheDocument();
  expect(screen.getByRole('radio', { name: 'Selected models only' })).toBeChecked();
  fireEvent.change(screen.getByLabelText(/Key Name/), { target: { value: 'New name' } });
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.virtualKeys.update).toHaveBeenCalledWith('8', { keyName: 'New name' }));
  view.unmount();
  render(<EditVirtualKeyModal opened virtualKey={legacy} onClose={jest.fn()} />, { wrapper: Wrapper });
  fireEvent.click(screen.getByRole('radio', { name: 'All models' }));
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.virtualKeys.update).toHaveBeenLastCalledWith('8', { allowedModels: null }));
});

it('requires an explicit selection when restricting a key and sends only the chosen alias', async () => {
  mockAdmin.modelMappings.list.mockResolvedValue([{ modelAlias: 'a' }, { modelAlias: 'b' }]);
  render(<EditVirtualKeyModal opened virtualKey={key} onClose={jest.fn()} />, { wrapper: Wrapper });
  fireEvent.click(screen.getByRole('radio', { name: 'Selected models only' }));
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  expect(await screen.findByText(/Select at least one model/)).toBeInTheDocument();
  expect(mockAdmin.virtualKeys.update).not.toHaveBeenCalled();
  const aliases = screen.getByPlaceholderText('Select model aliases');
  await waitFor(() => expect(aliases).toBeEnabled());
  fireEvent.click(aliases);
  fireEvent.click(await screen.findByRole('option', { name: 'a' }));
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.virtualKeys.update).toHaveBeenCalledWith('8', { allowedModels: ['a'] }));
});

it('sends null for each deliberately cleared group limit', async () => {
  render(<EditVirtualKeyGroupModal opened group={group} onClose={jest.fn()} />, { wrapper: Wrapper });
  fireEvent.change(screen.getByLabelText('Tokens per minute'), { target: { value: '' } });
  fireEvent.change(screen.getByLabelText('Max parallel requests'), { target: { value: '' } });
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.virtualKeyGroups.update).toHaveBeenCalledWith(7, {
    rateLimitTpm: null, maxParallelRequests: null,
  }));
});

it('creates a selected-only key without adding a wildcard or widening access after a lookup failure', async () => {
  mockAdmin.virtualKeys.create.mockResolvedValue({ virtualKey: 'fixture', keyInfo: key });
  mockAdmin.modelMappings.list.mockRejectedValueOnce(new Error('Offline'))
    .mockResolvedValue([{ modelAlias: 'a' }, { modelAlias: 'b' }, { modelAlias: '*' }]);
  render(<CreateVirtualKeyModal opened onClose={jest.fn()} />, { wrapper: Wrapper });
  fireEvent.change(screen.getByLabelText(/Key Name/), { target: { value: key.keyName } });
  fireEvent.click(await screen.findByPlaceholderText('Select a group'));
  fireEvent.click(await screen.findByRole('option', { name: /Test group/ }));
  fireEvent.click(screen.getByRole('radio', { name: 'Selected models only' }));
  expect(await screen.findByText(/Could not load model aliases/)).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Create Key' }));
  expect(mockAdmin.virtualKeys.create).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
  const aliases = screen.getByPlaceholderText('Select model aliases');
  await waitFor(() => expect(aliases).toBeEnabled());
  fireEvent.click(aliases);
  fireEvent.click(await screen.findByRole('option', { name: 'b' }));
  expect(screen.queryByRole('option', { name: '*' })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Create Key' }));
  await waitFor(() => expect(mockAdmin.virtualKeys.create).toHaveBeenCalledWith(expect.objectContaining({ allowedModels: ['b'] })));
});

it.each([
  ['{"team":"a","settings":{"keep":2}}', { settings: { removed: null } }],
  ['', { team: null, settings: null }],
] as const)('sends a merge patch for removed metadata when the editor contains %s', async (edited, expected) => {
  const metadata = { team: 'a', settings: { keep: 2, removed: 3 } };
  render(<EditVirtualKeyModal opened virtualKey={{ ...key, metadata }} onClose={jest.fn()} />, { wrapper: Wrapper });
  fireEvent.change(screen.getByLabelText('Metadata'), { target: { value: edited } });
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.virtualKeys.update).toHaveBeenCalledWith('8', { metadata: expected }));
});

it('can revoke all grants, including disabled configurations', async () => {
  render(<EditVirtualKeyModal opened virtualKey={key} onClose={jest.fn()} />, { wrapper: Wrapper });
  expect((await screen.findAllByText(/Legacy.*disabled/i)).length).toBeGreaterThan(0);
  fireEvent.click(screen.getByRole('button', { name: 'Revoke all functions' }));
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.virtualKeys.update).toHaveBeenCalledWith('8', { functionConfigurationIds: [] }));
});

it('shows the new secret once, then only the prefix and grants on the saved key', async () => {
  mockAdmin.virtualKeys.create.mockResolvedValue({ virtualKey: 'only-visible-once', keyInfo: key });
  const close = jest.fn();
  const { rerender } = render(<CreateVirtualKeyModal opened onClose={close} />, { wrapper: Wrapper });
  fireEvent.change(screen.getByLabelText(/Key Name/), { target: { value: key.keyName } });
  fireEvent.click(await screen.findByPlaceholderText('Select a group'));
  fireEvent.click(await screen.findByRole('option', { name: /Test group/ }));
  fireEvent.click(screen.getByPlaceholderText('No functions granted'));
  expect(screen.queryByRole('option', { name: /Legacy/ })).not.toBeInTheDocument();
  fireEvent.click(await screen.findByRole('option', { name: /Index/ }));
  fireEvent.click(screen.getByRole('button', { name: 'Create Key' }));
  expect(await screen.findByDisplayValue('only-visible-once')).toBeInTheDocument();
  expect(mockAdmin.virtualKeys.create).toHaveBeenCalledWith(expect.objectContaining({ functionConfigurationIds: [3] }));
  expect(mockAdmin.virtualKeys.create.mock.calls[0][0]).not.toHaveProperty('allowedModels');
  expect(close).not.toHaveBeenCalled();
  expect(screen.getByRole('button', { name: 'Copy key' })).toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Done' }));
  expect(close).toHaveBeenCalled();
  expect(screen.queryByDisplayValue('only-visible-once')).not.toBeInTheDocument();
  rerender(<ViewVirtualKeyModal opened virtualKey={key} onClose={close} />);
  expect(screen.getByText('prefix')).toBeInTheDocument();
  expect(screen.getByText('#1, #2')).toBeInTheDocument();
  expect(screen.queryByDisplayValue('only-visible-once')).not.toBeInTheDocument();
});

it('distinguishes expiration from enabling and round-trips a local time', () => {
  const expiresAt = '2025-05-10T07:00:00.000Z';
  const boundary = Date.parse(expiresAt);
  expect(keyStatus({ ...key, expiresAt }, boundary - 1)).toBe('Active');
  expect(keyStatus({ ...key, expiresAt }, boundary)).toBe('Active');
  expect(keyStatus({ ...key, expiresAt }, boundary + 1)).toBe('Expired');
  expect(keyStatus({ ...key, expiresAt, isEnabled: false }, boundary + 1)).toBe('Disabled');
  expect(expiryIso(localExpiry(expiresAt))).toBe(expiresAt);
});

it('explicitly clears an existing key expiry', async () => {
  render(<EditVirtualKeyModal opened virtualKey={{ ...key, expiresAt: '2026-05-07T10:00:00Z' }}
    onClose={jest.fn()} />, { wrapper: Wrapper });
  fireEvent.change(screen.getByLabelText('Expires at (local time)'), { target: { value: '' } });
  fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
  await waitFor(() => expect(mockAdmin.virtualKeys.update).toHaveBeenCalledWith('8', { expiresAt: null }));
});
