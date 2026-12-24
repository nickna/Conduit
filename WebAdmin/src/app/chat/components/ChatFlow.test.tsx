import { MantineProvider } from '@mantine/core';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { RateLimitError } from '@/lib/conduit-common';
import type { ChatMessage } from '../types';
import { ChatInterface } from './ChatInterface';

const mockComplete = jest.fn<Promise<unknown>, [{ messages: unknown[] }]>();
const mockStream = jest.fn();
const mockModel = jest.fn<unknown, []>();

beforeAll(() => { HTMLElement.prototype.scrollIntoView = jest.fn(); });

jest.mock('uuid', () => ({ v4: () => crypto.randomUUID() }));
jest.mock('next/navigation', () => ({ useRouter: () => ({ push: jest.fn() }) }));
jest.mock('@/lib/client/browserGatewayClient', () => ({
  getBrowserGatewayClient: async () => ({ chat: { complete: mockComplete, create: mockStream } }),
}));
jest.mock('../hooks/useDiscoveryModels', () => ({ useDiscoveryModels: () => mockModel() }));
jest.mock('../hooks/useChatStore', () => ({
  useChatStore: () => ({ activeSessionId: 'test', getActiveSession: () => null }),
}));
jest.mock('../hooks/useChatLayout', () => ({ useChatLayout: () => ({ compactMode: false }) }));
jest.mock('./ModelSelector', () => ({
  ModelSelector: ({ onChange }: { onChange: (model: string) => void }) =>
    <button onClick={() => onChange('text')}>Text only</button>,
}));
jest.mock('./ChatSettings', () => ({ ChatSettings: () => null }));
jest.mock('@/components/parameters/DynamicParameters', () => ({ DynamicParameters: () => null }));
jest.mock('./ChatMessages', () => ({
  ChatMessages: ({ messages, onRetryMessage }: { messages: ChatMessage[]; onRetryMessage: (id: string) => void }) =>
    messages.map(message => message.error?.recoverable
      ? <button key={message.id} onClick={() => onRetryMessage(message.id)}>Retry</button>
      : <div key={message.id}>{message.content}
          {message.metadata?.requestPreview && <pre data-testid="preview">{JSON.stringify(message.metadata.requestPreview)}</pre>}
        </div>),
}));

beforeEach(() => jest.clearAllMocks());

function renderChat(stream: boolean, pdfOnly = false) {
  mockModel.mockReturnValue({ data: { data: [
    { id: 'chat', capabilities: { image_input: !pdfOnly, pdf_input: pdfOnly, chat_stream: stream } },
    { id: 'text', capabilities: { chat_stream: stream } },
  ] } });
  render(
    <QueryClientProvider client={new QueryClient()}>
      <MantineProvider env="test"><ChatInterface /></MantineProvider>
    </QueryClientProvider>,
  );
  return screen.getByPlaceholderText('Type your message...');
}

function send(textarea: HTMLElement, text: string) {
  fireEvent.change(textarea, { target: { value: text } });
  fireEvent.keyDown(textarea, { key: 'Enter' });
}

const url = 'https://example.test/test.png';
function attachImage(value = url) {
  fireEvent.click(screen.getByRole('button', { name: 'URL' }));
  fireEvent.change(screen.getByLabelText('HTTPS URL'), { target: { value } });
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Attach' }));
}

it('keeps a second draft and its attachments while Stop cancels the pending stream', async () => {
  const aborted = jest.fn();
  mockStream.mockImplementationOnce((body, { signal }: { signal: AbortSignal }) =>
    new Promise((resolve, reject) => signal.addEventListener('abort', () => {
      aborted();
      reject(new DOMException('Stopped', 'AbortError'));
    })));
  const input = renderChat(true);
  send(input, 'first');
  await waitFor(() => expect(mockStream).toHaveBeenCalledTimes(1));
  attachImage();
  send(input, 'second');
  expect(input).toHaveValue('second');
  expect(screen.getByText('test.png')).toBeInTheDocument();
  expect(mockStream).toHaveBeenCalledTimes(1);
  fireEvent.click(screen.getByRole('button', { name: 'Stop' }));
  await waitFor(() => expect(aborted).toHaveBeenCalledTimes(1));
  expect(await screen.findByRole('button', { name: 'Send' })).toBeEnabled();
  expect(input).toHaveValue('second');
  expect(screen.getByText('test.png')).toBeInTheDocument();
});

it('retries a 429 using earlier history and only one copy of the failed user turn', async () => {
  const answer = (content: string) => ({ choices: [{ message: { content } }] });
  mockComplete.mockResolvedValueOnce(answer('first answer')).mockRejectedValueOnce(new RateLimitError())
    .mockResolvedValueOnce(answer('second answer'));
  const input = renderChat(false);
  send(input, 'first');
  await screen.findByText('first answer');
  attachImage();
  send(input, 'second');
  fireEvent.click(await screen.findByRole('button', { name: 'Retry' }));
  await screen.findByText('second answer');
  expect(mockComplete).toHaveBeenCalledTimes(3);
  expect(mockComplete.mock.calls[2][0].messages).toEqual([
    { role: 'user', content: 'first' },
    { role: 'assistant', content: 'first answer' },
    { role: 'user', content: [
      { type: 'text', text: 'second' },
      { type: 'image_url', image_url: { url, detail: 'auto' } },
    ] },
  ]);
  expect(screen.getAllByText('second')).toHaveLength(1);
  expect(screen.queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument();
});

it('keeps unsupported draft attachments visible and blocks Send and Enter until removed', async () => {
  mockComplete.mockResolvedValueOnce({ choices: [{ message: { content: 'ok' } }] });
  const input = renderChat(false);
  attachImage();
  fireEvent.click(screen.getByText('Text only'));
  expect(screen.getByRole('button', { name: 'Send' })).toBeDisabled();
  send(input, 'hello');
  expect(mockComplete).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'Remove test.png' }));
  fireEvent.click(screen.getByRole('button', { name: 'Send' }));
  await screen.findByText('ok');
  expect(mockComplete.mock.calls[0][0].messages).toEqual([{ role: 'user', content: 'hello' }]);
});

it('blocks incompatible history and retries while allowing a fresh text-only turn', async () => {
  mockComplete.mockRejectedValueOnce(new RateLimitError())
    .mockResolvedValueOnce({ choices: [{ message: { content: 'new answer' } }] });
  const input = renderChat(false);
  attachImage();
  send(input, 'inspect');
  await screen.findByRole('button', { name: 'Retry' });
  fireEvent.click(screen.getByText('Text only'));
  send(input, 'new question');
  expect(screen.getByText(/History contains attachments/)).toBeVisible();
  expect(mockComplete).toHaveBeenCalledTimes(1);
  fireEvent.click(screen.getByRole('button', { name: 'Send with history' }));
  fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
  expect(mockComplete).toHaveBeenCalledTimes(1);
  fireEvent.click(screen.getByRole('button', { name: 'Send' }));
  await screen.findByText('new answer');
  expect(mockComplete.mock.calls[1][0].messages).toEqual([{ role: 'user', content: 'new question' }]);
  expect(screen.getByText('~0 tokens')).toBeInTheDocument();
});

it('applies a visible parser to all PDFs for just one request and redacts the wire preview', async () => {
  const input = renderChat(false, true);
  const pdf = 'https://example.test/file.pdf?token=private';
  for (const [i, engine] of ['mistral-ocr', 'native', 'auto'].entries()) {
    mockComplete.mockResolvedValueOnce({ choices: [{ message: { content: `reply ${i}` } }] });
    attachImage(pdf);
    if (engine !== 'auto') {
      fireEvent.click(screen.getByRole('combobox', { name: 'PDF parser' }));
      fireEvent.click(screen.getByText(engine === 'native' ? 'Native model processing' : 'Mistral OCR (paid per page)'));
    }
    expect(!!screen.queryByText(/adds OpenRouter per-page charges/)).toBe(engine === 'mistral-ocr');
    send(input, 'private text');
    await screen.findByText(`reply ${i}`);
    const request = mockComplete.mock.calls[i][0];
    if (engine === 'auto') expect(request).not.toHaveProperty('plugins', expect.anything());
    else expect(request).toMatchObject({ plugins: [{ id: 'file-parser', pdf: { engine } }] });
    expect(request.messages).toHaveLength(2 * i + 1);
    const preview = screen.getAllByTestId('preview')[i];
    expect(preview).toHaveTextContent('"type":"file"');
    expect(preview).not.toHaveTextContent('private');
    if (engine !== 'auto') expect(preview).toHaveTextContent(engine);
  }
});
