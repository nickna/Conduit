import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { ChatInterface } from './ChatInterface';

const mockGetFunctions = jest.fn();
const mockModels = jest.fn<unknown, []>();
const mockChat = jest.fn();
jest.mock('next/navigation', () => ({ useRouter: () => ({ push: jest.fn() }) }));
jest.mock('@/lib/client/browserGatewayClient', () => ({
  getBrowserGatewayClient: async () => ({ discovery: { getFunctions: mockGetFunctions } }),
}));
jest.mock('../hooks/useDiscoveryModels', () => ({ useDiscoveryModels: () => mockModels() }));
jest.mock('../hooks/useChatStore', () => ({ useChatStore: () => ({ activeSessionId: 'session', getActiveSession: () => null }) }));
jest.mock('../hooks/usePerformanceSettings', () => ({ usePerformanceSettings: () => ({}) }));
jest.mock('../hooks/useChatLayout', () => ({ useChatLayout: () => ({ compactMode: false }) }));
jest.mock('@/components/parameters/DynamicParameters', () => ({ DynamicParameters: () => null }));
jest.mock('@/components/parameters/hooks/useParameterState', () => ({
  useParameterState: () => ({ getSubmitValues: () => ({}) }),
}));
jest.mock('./ChatStreamingLogic', () => ({
  useChatStreamingLogic: (params: unknown) => {
    mockChat(params);
    return { abortMessage: jest.fn(), sendMessage: jest.fn(), retryMessage: jest.fn() };
  },
}));
jest.mock('./ModelSelector', () => ({ ModelSelector: () => null }));
jest.mock('./ChatMessages', () => ({ ChatMessages: () => null }));
jest.mock('./TokenCounter', () => ({ TokenCounter: () => null }));
jest.mock('./ChatInput', () => ({
  ChatInput: ({ disabled }: { disabled: boolean }) => <button disabled={disabled}>Send</button>,
}));
jest.mock('./ChatSettings', () => ({
  ChatSettings: ({ onFunctionIdsChange }: { onFunctionIdsChange: (ids: number[]) => void }) => (
    <button onClick={() => onFunctionIdsChange([2, 99])}>Select functions</button>
  ),
}));

const grant = { id: 2, configurationName: 'Search', providerType: 'Exa', isEnabled: true };
function renderChat() {
  const client = new QueryClient();
  render(<QueryClientProvider client={client}><MantineProvider env="test"><ChatInterface /></MantineProvider></QueryClientProvider>);
  return client;
}

beforeEach(() => {
  jest.clearAllMocks();
  mockModels.mockReturnValue({ data: { data: [{ id: 'chat', capabilities: { function_calling: true } }] } });
  mockGetFunctions.mockResolvedValue([grant]);
});

it('filters stale selections, removes revoked grants, and keeps ordinary chat usable', async () => {
  const client = renderChat();
  await waitFor(() => expect(mockChat).toHaveBeenLastCalledWith(expect.objectContaining({ availableFunctions: [grant] })));
  fireEvent.click(screen.getByLabelText('Open chat settings'));
  fireEvent.click(screen.getByRole('button', { name: 'Select functions' }));
  expect(mockChat).toHaveBeenLastCalledWith(expect.objectContaining({ functionConfigurationIds: [2] }));
  mockGetFunctions.mockResolvedValue([]);
  await act(async () => { await client.invalidateQueries(); });
  expect(await screen.findByText(/No functions are available/)).toBeInTheDocument();
  expect(mockChat).toHaveBeenLastCalledWith(expect.objectContaining({ functionConfigurationIds: undefined }));
  mockGetFunctions.mockResolvedValue([grant]);
  await act(async () => { await client.invalidateQueries(); });
  await waitFor(() => expect(mockChat).toHaveBeenLastCalledWith(expect.objectContaining({
    availableFunctions: [grant], functionConfigurationIds: undefined,
  })));
  expect(screen.getByText('Send')).toBeEnabled();
});

it('respects models without streaming or tool support', async () => {
  mockModels.mockReturnValue({ data: { data: [{ id: 'chat', capabilities: { chat_stream: false } }] } });
  renderChat();
  await waitFor(() => expect(mockChat).toHaveBeenLastCalledWith(expect.objectContaining({
    selectedModel: 'chat', supportsStreaming: false, functionConfigurationIds: undefined, availableFunctions: [],
  })));
  expect(mockGetFunctions).not.toHaveBeenCalled();
});

it('distinguishes a failed model lookup from an empty list', () => {
  mockModels.mockReturnValue({ error: new Error('Gateway unavailable') });
  renderChat();
  expect(screen.getByText('Could not load chat models')).toBeInTheDocument();
  expect(screen.queryByText('No models available')).not.toBeInTheDocument();
});
