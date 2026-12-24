/** @jest-environment node */
import { GatewayClient } from '@/lib/gateway-api';
import { GatewayChatStreamingAdapter } from '../gatewayChatStreamingAdapter';
import { getBrowserGatewayClient } from '../browserGatewayClient';

jest.mock('../browserGatewayClient', () => ({ getBrowserGatewayClient: jest.fn() }));

const send = jest.mocked(global.fetch);
const options = { model: 'model', stream: true };
const callbacks = {
  onComplete: jest.fn<void, [unknown]>(), onError: jest.fn<void, [unknown]>(), onReasoning: jest.fn(), onAbort: jest.fn(),
  onToolExecuting: jest.fn(), onToolResult: jest.fn(), onContent: jest.fn(),
};

beforeEach(() => {
  jest.resetAllMocks();
  jest.mocked(getBrowserGatewayClient).mockResolvedValue(
    new GatewayClient({ apiKey: 'mock', baseURL: 'https://gateway.test' })
  );
});

it('requests JSON when streaming is off and keeps selected grants authoritative', async () => {
  const tool = { id: 'call', type: 'function', function: { name: 'example', arguments: '{}' } };
  send.mockResolvedValueOnce(Response.json({
    model: 'served', usage: { total_tokens: 12, prompt_tokens: 7, completion_tokens: 5 },
    choices: [{ message: { content: [{ type: 'text', text: 'Answer' }], reasoning: 'Notes', tool_calls: [tool] },
      finish_reason: 'stop' }],
  }));
  await new GatewayChatStreamingAdapter({}).streamMessage('hello', {
    ...options, stream: false, functionConfigurationIds: [1],
    dynamicParameters: { stream: true, function_configuration_ids: [99] },
  }, callbacks);
  expect(send).toHaveBeenCalledTimes(1);
  const request = send.mock.calls[0][0] as Request;
  expect(await request.json()).toMatchObject({ stream: false, function_configuration_ids: [1] });
  expect(callbacks.onError).not.toHaveBeenCalled();
  expect(callbacks.onReasoning).toHaveBeenCalledWith('Notes', 'Notes');
  expect(callbacks.onComplete).toHaveBeenCalledWith({
    content: 'Answer', metadata: {
      model: 'served', finishReason: 'stop', streaming: false, tokensUsed: 12,
      completionTokens: 5, promptTokens: 7, toolCalls: [tool],
    },
  });
});

it('ignores a saved paid parser when Auto is selected and previews the outgoing request only', async () => {
  const preview = jest.fn<void, [Record<string, unknown>]>();
  send.mockResolvedValueOnce(Response.json({ choices: [{ message: { content: 'done' } }] }));
  await new GatewayChatStreamingAdapter({}).streamMessage('private question', {
    ...options, stream: false, systemPrompt: 'private instruction', pdfParser: 'auto',
    messages: [{
      role: 'user', content: 'private history',
      attachments: [{ kind: 'pdf', parser: 'mistral-ocr', name: 'private.pdf', url: 'https://example.test/private.pdf',
        size: 0, mimeType: 'application/pdf' }],
    }],
    dynamicParameters: { model: 'override', messages: [], plugins: [
      { id: 'file-parser', pdf: { engine: 'mistral-ocr' } }, { id: 'other', token: 'private' },
    ] },
  }, { ...callbacks, onRequestPreview: preview });
  const request = send.mock.calls[0][0] as Request;
  const body: unknown = await request.json();
  expect(body).toMatchObject({ model: 'model', plugins: [{ id: 'other', token: 'private' }], messages: [
    { role: 'system' }, { role: 'user', content: [{ type: 'text' }, { type: 'file' }] }, { role: 'user' },
  ] });
  expect(preview).toHaveBeenCalledTimes(1);
  expect(preview.mock.calls[0][0]).toMatchObject({ model: 'model', plugins: ['[redacted]'], messages: [
    { role: 'system' }, { role: 'user', content: [{ type: 'text' }, { type: 'file' }] }, { role: 'user' },
  ] });
  expect(JSON.stringify(preview.mock.calls[0][0])).not.toContain('private');
});

it('keeps the enhanced SSE events and finishes once using final metrics', async () => {
  send.mockResolvedValueOnce(new Response([
    'event: reasoning\ndata: {"content":"Notes"}',
    'event: tool-executing\ndata: {"tool_call_id":"a","function_name":"lookup","status":"executing"}',
    'event: tool-result\ndata: {"tool_call_id":"a","result":"done"}',
    'data: {"object":"chat.completion.chunk","choices":[{"delta":{"content":"ok"},"finish_reason":"stop"}]}',
    'event: metrics-final\ndata: {"completion_tokens":2,"total_tokens":6}',
    'data: [DONE]', '',
  ].join('\n\n')));
  await new GatewayChatStreamingAdapter({}).streamMessage('hello', options, callbacks);
  expect(JSON.parse((send.mock.calls[0][1]?.body as string))).toMatchObject({ stream: true });
  expect(callbacks.onReasoning).toHaveBeenCalledWith('Notes', 'Notes');
  expect(callbacks.onToolExecuting).toHaveBeenCalledWith(expect.objectContaining({ tool_call_id: 'a' }));
  expect(callbacks.onToolResult).toHaveBeenCalledWith(expect.objectContaining({ result: 'done' }));
  expect(callbacks.onContent).toHaveBeenCalledWith('ok', 'ok');
  expect(callbacks.onComplete).toHaveBeenCalledTimes(1);
  expect(callbacks.onComplete.mock.calls[0][0]).toMatchObject({
    content: 'ok', metadata: { streaming: true, tokensUsed: 6, completionTokens: 2 },
  });
});

it.each([true, false])('retains HTTP denial and retry guidance with stream=%s', async stream => {
  send.mockResolvedValueOnce(Response.json({ error: { message: 'Denied', code: 'function_not_allowed' } }, { status: 403 }))
    .mockResolvedValueOnce(Response.json({ error: { message: 'Slow down' } }, {
      status: 429, headers: [['Retry-After', '17']],
    }));
  const adapter = new GatewayChatStreamingAdapter({});
  await adapter.streamMessage('hello', { ...options, stream }, callbacks);
  expect(callbacks.onError.mock.calls[0][0]).toMatchObject({
    status: 403, code: 'function_not_allowed', retryable: false, cause: { statusCode: 403 },
  });
  await adapter.streamMessage('hello', { ...options, stream }, callbacks);
  expect(callbacks.onError.mock.calls[1][0]).toMatchObject({ status: 429, retryable: true, retryAfter: 17 });
  expect(callbacks.onComplete).not.toHaveBeenCalled();
  expect(send).toHaveBeenCalledTimes(2);
});

it('never reports completion after an in-stream error', async () => {
  send.mockResolvedValueOnce(new Response('event: error\ndata: {"error":"stopped"}\n\n'));
  await new GatewayChatStreamingAdapter({}).streamMessage('hello', options, callbacks);
  expect(callbacks.onError.mock.calls[0][0]).toMatchObject({ code: 'provider_error', context: 'stopped' });
  expect(callbacks.onComplete).not.toHaveBeenCalled();
});

it('honors cancellation while waiting for a credential', async () => {
  const adapter = new GatewayChatStreamingAdapter({});
  const started = adapter.streamMessage('hello', options, callbacks);
  adapter.abort();
  await started;
  expect(callbacks.onAbort).toHaveBeenCalledTimes(1);
  expect(send).not.toHaveBeenCalled();
});
