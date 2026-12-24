import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MantineProvider } from '@mantine/core';
import ProviderKeysPage from './page';

const mockProviders = {
  getById: jest.fn(), listKeys: jest.fn(), getConfigurationSchema: jest.fn(),
  createKey: jest.fn(), updateKey: jest.fn(),
};
jest.mock('next/navigation', () => ({ useParams: () => ({ id: '12' }), useRouter: () => ({}) }));
jest.mock('@/lib/client/adminClient', () => ({
  withAdminClient: (run: (client: { providers: typeof mockProviders }) => unknown) =>
    run({ providers: mockProviders }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn() } }));

beforeEach(() => {
  jest.clearAllMocks();
  mockProviders.getById.mockResolvedValue({ id: 12, providerType: 'bedrock', providerName: 'Demo' });
  mockProviders.listKeys.mockResolvedValue([{ id: 8, keyName: 'Sample', createdAt: '2026-01-01T00:00:00Z' }]);
  mockProviders.getConfigurationSchema.mockResolvedValue({ bedrock: {
    requiresApiKey: true, settings: [
      { key: 'secret_access_key', label: 'Secret access key', secret: true },
      { key: 'session_token', label: 'Session token', secret: true },
    ],
  } });
  render(<MantineProvider env="test"><ProviderKeysPage /></MantineProvider>);
});

const change = (label: RegExp, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } });

it('clears cancelled credentials and discards hidden secrets on a switch to bearer', async () => {
  const add = screen.getByText('Add New Credential').closest('button');
  await waitFor(() => expect(add).toBeEnabled());
  fireEvent.click(screen.getByText('Add New Credential'));
  change(/^API Key/, 'AKIA-example');
  change(/^Secret access key/, 'dummy');
  fireEvent.click(screen.getByText('Cancel'));
  fireEvent.click(screen.getByText('Add New Credential'));
  change(/^API Key/, 'AKIA-example');
  expect(screen.getByLabelText(/^Secret access key/)).toHaveValue('');
  expect(screen.getByRole('button', { name: 'Add Credential' })).toBeDisabled();
  change(/^Secret access key/, 'dummy');
  change(/^API Key/, 'bearer-example');
  fireEvent.click(screen.getByText('Add Credential'));
  expect(mockProviders.createKey).toHaveBeenCalledWith(12, expect.objectContaining({
    apiKey: 'bearer-example', secretSettings: undefined,
  }));
});

it('repairs the existing credential and requires both temporary session fields', async () => {
  const manage = await screen.findByRole('button', { name: 'Manage credential #8' });
  await waitFor(() => expect(screen.getByText('Add New Credential').closest('button')).toBeEnabled());
  fireEvent.click(manage);
  fireEvent.click(await screen.findByText('Repair IAM credential'));
  change(/^IAM access key ID/, 'ASIA-example');
  change(/^Secret access key/, 'dummy');
  expect(screen.getByRole('button', { name: 'Save IAM credential' })).toBeDisabled();
  change(/^Session token/, 'temporary');
  fireEvent.click(screen.getByText('Save IAM credential'));
  expect(mockProviders.updateKey).toHaveBeenCalledWith(12, 8, {
    apiKey: 'ASIA-example', secretSettings: { secret_access_key: 'dummy', session_token: 'temporary' },
  });
  expect(mockProviders.createKey).not.toHaveBeenCalled();
});
