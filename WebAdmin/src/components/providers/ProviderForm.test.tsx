import { requiresCredentialField } from './credentialRequirements';
import { MantineProvider } from '@mantine/core';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { notify } from '@/lib/notifications';
import { ProviderForm } from './ProviderForm';

const mockRouter = { push: jest.fn() };
const mockProviders = {
  getConfigurationSchema: jest.fn(), getById: jest.fn(), create: jest.fn(), createKey: jest.fn(),
  testConfig: jest.fn(), testConnectionById: jest.fn(), update: jest.fn(),
};
jest.mock('next/navigation', () => ({ useRouter: () => mockRouter }));
jest.mock('@/lib/client/adminClient', () => ({
  withAdminClient: (run: (client: { providers: typeof mockProviders }) => unknown) => run({ providers: mockProviders }),
}));
jest.mock('@/lib/notifications', () => ({ notify: { success: jest.fn(), error: jest.fn(), warning: jest.fn() } }));

// JSDOM omits the browser method Mantine uses when reopening a select.
beforeAll(() => { HTMLElement.prototype.scrollIntoView = jest.fn(); });

beforeEach(() => {
  jest.clearAllMocks();
  mockProviders.getConfigurationSchema.mockResolvedValue({
    openAICompatible: {
      providerType: 'openAICompatible', displayName: 'Compatible', requiresEndpoint: true, requiresApiKey: true,
      settings: [{ key: 'organization', label: 'Organization', required: false }],
    },
    vertex: {
      providerType: 'vertex', displayName: 'Vertex', requiresEndpoint: false, requiresApiKey: false,
      settings: [{ key: 'service_account_json', label: 'Service account', secret: true, required: true }],
    },
  });
  mockProviders.create.mockResolvedValue({ id: 42 });
  mockProviders.testConfig.mockResolvedValue({ result: 'success', message: 'Draft tested' });
});

async function selectType(label: string) {
  const field = await screen.findByPlaceholderText('Select a provider');
  fireEvent.click(field);
  fireEvent.click(await screen.findByRole('option', { name: label }));
}

it('rejects malformed URLs and tests a valid custom endpoint before creating a provider', async () => {
  render(<MantineProvider env="test"><ProviderForm mode="add" /></MantineProvider>);
  await selectType('Compatible');
  fireEvent.change(screen.getByPlaceholderText('Enter API key'), { target: { value: 'fixture' } });
  const endpoint = screen.getByPlaceholderText('https://api.example.com');
  fireEvent.change(endpoint, { target: { value: 'invalid' } });
  fireEvent.click(screen.getByRole('button', { name: 'Test Connection' }));
  expect(await screen.findByText('Must be a valid URL')).toBeInTheDocument();
  expect(mockProviders.testConfig).not.toHaveBeenCalled();
  fireEvent.change(endpoint, { target: { value: 'https://example.com/v1' } });
  fireEvent.click(screen.getByRole('button', { name: 'Test Connection' }));
  expect(await screen.findByText('Draft tested')).toBeInTheDocument();
  expect(mockProviders.testConfig).toHaveBeenCalledWith(expect.objectContaining({ baseUrl: 'https://example.com/v1' }));
  fireEvent.click(screen.getByRole('button', { name: 'Create Provider' }));
  await waitFor(() => expect(mockProviders.createKey).toHaveBeenCalledWith(42, expect.objectContaining({ apiKey: 'fixture' })));
});

it('makes the saved test unavailable after editing a connection', async () => {
  mockProviders.getById.mockResolvedValue({
    providerType: 'openAICompatible', providerName: 'Custom', baseUrl: 'https://example.com/v1', isEnabled: true,
  });
  mockProviders.testConnectionById.mockResolvedValue({ result: 'success', message: 'Saved connection tested' });
  render(<MantineProvider env="test"><ProviderForm mode="edit" providerId={42} /></MantineProvider>);
  const endpoint = await screen.findByDisplayValue('https://example.com/v1');
  const testButton = screen.getByRole('button', { name: 'Test saved connection' });
  fireEvent.click(testButton);
  expect(await screen.findByText('Saved connection tested')).toBeInTheDocument();
  expect(mockProviders.testConnectionById).toHaveBeenCalledWith(42);
  fireEvent.change(endpoint, { target: { value: 'https://example.com/v2' } });
  expect(testButton).toBeDisabled();
  expect(screen.queryByText('Saved connection tested')).not.toBeInTheDocument();
});

it('routes Vertex to credential setup without reusing a previous API key or claiming it was saved', async () => {
  render(<MantineProvider env="test"><ProviderForm mode="add" /></MantineProvider>);
  await selectType('Compatible');
  fireEvent.change(screen.getByPlaceholderText('Enter API key'), { target: { value: 'fixture' } });
  await selectType('Vertex');
  expect(screen.queryByRole('button', { name: 'Test Connection' })).not.toBeInTheDocument();
  fireEvent.click(screen.getByRole('button', { name: 'Create Provider' }));
  await waitFor(() => expect(mockRouter.push).toHaveBeenCalledWith('/llm-providers/42/keys'));
  expect(mockProviders.createKey).not.toHaveBeenCalled();
  expect(notify.success).toHaveBeenCalledWith(expect.stringMatching(/Add the required credential/));
});

it('sends operators to the created provider to inspect an uncertain key write without retrying it', async () => {
  mockProviders.createKey.mockRejectedValueOnce(new Error('Offline'));
  render(<MantineProvider env="test"><ProviderForm mode="add" /></MantineProvider>);
  await selectType('Compatible');
  fireEvent.change(screen.getByPlaceholderText('Enter API key'), { target: { value: 'fixture' } });
  fireEvent.change(screen.getByPlaceholderText('https://api.example.com'), { target: { value: 'https://example.com' } });
  fireEvent.click(screen.getByRole('button', { name: 'Create Provider' }));
  await waitFor(() => expect(mockRouter.push).toHaveBeenCalledWith('/llm-providers/42/keys'));
  expect(mockProviders.createKey).toHaveBeenCalledTimes(1);
  expect(notify.warning).toHaveBeenCalledWith(expect.stringMatching(/verify whether the API key was saved/));
  expect(notify.success).not.toHaveBeenCalled();
});

it('discards a late connection result and clears only the edited setting in the patch', async () => {
  mockProviders.getById.mockResolvedValue({
    providerType: 'openAICompatible', providerName: 'Custom', baseUrl: 'https://example.com/v1', isEnabled: true,
    settings: { organization: 'original', other: 'unmanaged' },
  });
  let complete!: (result: { result: string; message: string }) => void;
  mockProviders.testConnectionById.mockReturnValue(new Promise(resolve => { complete = resolve; }));
  render(<MantineProvider env="test"><ProviderForm mode="edit" providerId={42} /></MantineProvider>);
  const setting = await screen.findByDisplayValue('original');
  fireEvent.click(screen.getByRole('button', { name: 'Test saved connection' }));
  expect(mockProviders.testConnectionById).toHaveBeenCalledWith(42);
  fireEvent.change(setting, { target: { value: '' } });
  await act(async () => { complete({ result: 'success', message: 'Old settings worked' }); });
  expect(screen.queryByText('Old settings worked')).not.toBeInTheDocument();
  expect(screen.getByRole('button', { name: 'Test saved connection' })).toBeDisabled();
  fireEvent.click(screen.getByRole('button', { name: 'Save Provider' }));
  await waitFor(() => expect(mockProviders.update).toHaveBeenCalledWith(42, { settings: { organization: '' } }));
});

it('defers optional-secret Bedrock setup to the credential step', async () => {
  mockProviders.getConfigurationSchema.mockResolvedValue({
    bedrock: { providerType: 'bedrock', displayName: 'Bedrock', requiresEndpoint: false, requiresApiKey: true,
      settings: [{ key: 'secret_access_key', label: 'IAM secret', secret: true, required: false }] },
  });
  render(<MantineProvider env="test"><ProviderForm mode="add" /></MantineProvider>);
  await selectType('Bedrock');
  expect(screen.queryByPlaceholderText('Enter API key')).toBeNull();
  fireEvent.click(screen.getByRole('button', { name: 'Create Provider' }));
  await waitFor(() => expect(mockRouter.push).toHaveBeenCalledWith('/llm-providers/42/keys'));
  expect(mockProviders.createKey).not.toHaveBeenCalled();
});

it.each([['bearer-example', false, false], ['AKIA-example', true, false], ['ASIA-example', true, true]] as const)(
  'validates credential requirements for %s', (apiKey, secret, session) => {
    const field = { label: 'Secret', required: false };
    expect(requiresCredentialField({ ...field, key: 'secret_access_key' }, apiKey)).toBe(secret);
    expect(requiresCredentialField({ ...field, key: 'session_token' }, apiKey)).toBe(session);
  },
);
