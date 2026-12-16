#!/usr/bin/env node
// Deterministic chat provider for scripts/ci/container-smoke.mjs and local SSE checks.
// Run with "node scripts/test/mock-provider.js [port] [host]".
const http = require('node:http');
const port = Number(process.argv[2] ?? 9099);
const host = process.argv[3] ?? '127.0.0.1';
const usage = { prompt_tokens: 100, completion_tokens: 50, total_tokens: 150 };
let sequence = 0;
let failureStatus = 0;

function json(response, status, body) {
  response.writeHead(status, { 'content-type': 'application/json' });
  response.end(JSON.stringify(body));
}

http.createServer(async (request, response) => {
  const path = request.url.split('?')[0];
  if (path.endsWith('/models')) {
    return json(response, 200, { object: 'list', data: [{ id: 'ci-chat', object: 'model', owned_by: 'mock' }] });
  }

  let body;
  try {
    let text = '';
    for await (const chunk of request) text += chunk;
    body = JSON.parse(text || '{}');
  } catch {
    return json(response, 400, { error: { message: 'Expected a JSON request' } });
  }

  if (request.method === 'POST' && path === '/control') {
    if (body?.failRate === 0) failureStatus = 0;
    else if (body?.failRate === 1 && Number.isInteger(body.failStatus) && body.failStatus >= 400 && body.failStatus < 600) {
      failureStatus = body.failStatus;
    } else return json(response, 400, { error: { message: 'Set failRate to 0 or 1 with an HTTP failure status' } });
    return json(response, 200, { failureStatus });
  }
  if (request.method !== 'POST' || !path.endsWith('/chat/completions')) {
    return json(response, 404, { error: { message: 'Unknown mock provider endpoint' } });
  }
  if (failureStatus) {
    return json(response, failureStatus, { error: { message: 'Injected provider failure', type: 'server_error' } });
  }

  const completion = {
    id: 'chatcmpl-mock-' + ++sequence,
    created: Math.floor(Date.now() / 1000),
    model: body?.model || 'ci-chat',
  };
  const message = { role: 'assistant', content: 'ok' };
  if (!body?.stream) {
    return json(response, 200, {
      ...completion, object: 'chat.completion', usage,
      choices: [{ index: 0, message, finish_reason: 'stop' }],
    });
  }

  response.writeHead(200, { 'content-type': 'text/event-stream' });
  for (const part of [
    { choices: [{ index: 0, delta: message, finish_reason: null }] },
    { choices: [{ index: 0, delta: {}, finish_reason: 'stop' }] },
    ...(body.stream_options?.include_usage ? [{ choices: [], usage }] : []),
  ]) {
    response.write('data: ' + JSON.stringify({ ...completion, object: 'chat.completion.chunk', ...part }) + '\n\n');
  }
  response.end('data: [DONE]\n\n');
}).listen(port, host, function () {
  console.log(`[mock-provider] listening on ${host}:${this.address().port}`);
});
