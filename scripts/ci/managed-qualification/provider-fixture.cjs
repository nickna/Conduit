const http = require('node:http');
const { createHash } = require('node:crypto');
let credential = 'phase2-provider-v10';
const stats = { completed: 0, streamed: 0, rejectedCredentials: 0, observedCredentialHashes: {} };
const hash = (value) => createHash('sha256').update(value).digest('hex');
const json = (response, status, body) => {
  response.writeHead(status, { 'content-type': 'application/json' });
  response.end(JSON.stringify(body));
};
http
  .createServer(async (request, response) => {
    let text = '';
    for await (const chunk of request) text += chunk;
    if (request.url === '/control' && request.method === 'POST') {
      credential = JSON.parse(text).credential;
      return json(response, 200, { credentialHash: hash(credential) });
    }
    if (request.url === '/stats') return json(response, 200, stats);
    const authorization = request.headers.authorization ?? '';
    if (authorization !== `Bearer ${credential}`) {
      stats.rejectedCredentials++;
      return json(response, 401, {
        error: { message: 'Isolated provider credential mismatch', type: 'authentication_error' },
      });
    }
    stats.observedCredentialHashes[hash(credential)] = (stats.observedCredentialHashes[hash(credential)] ?? 0) + 1;
    if (request.url.endsWith('/models'))
      return json(response, 200, {
        object: 'list',
        data: [{ id: 'phase2-chat', object: 'model', owned_by: 'phase2' }],
      });
    if (!request.url.endsWith('/chat/completions'))
      return json(response, 404, { error: { message: 'Fixture endpoint not supported' } });
    const body = JSON.parse(text);
    const id = `chatcmpl-phase2-${stats.completed + stats.streamed + 1}`;
    const usage = { prompt_tokens: 100, completion_tokens: 50, total_tokens: 150 };
    if (!body.stream) {
      stats.completed++;
      return json(response, 200, {
        id,
        object: 'chat.completion',
        created: 1794772800,
        model: body.model,
        choices: [{ index: 0, message: { role: 'assistant', content: 'rollback ✓ 世界' }, finish_reason: 'stop' }],
        usage,
      });
    }
    response.writeHead(200, { 'content-type': 'text/event-stream', 'cache-control': 'no-cache' });
    const chunk = (extra) => ({
      id,
      object: 'chat.completion.chunk',
      created: 1794772800,
      model: body.model,
      ...extra,
    });
    for (const value of [
      chunk({ choices: [{ index: 0, delta: { role: 'assistant' }, finish_reason: null }] }),
      chunk({ choices: [{ index: 0, delta: { content: 'rollback ✓ 世界' }, finish_reason: null }] }),
      chunk({ choices: [{ index: 0, delta: {}, finish_reason: 'stop' }] }),
      chunk({ choices: [], usage }),
    ])
      response.write(`data: ${JSON.stringify(value)}\n\n`);
    stats.streamed++;
    if (body.messages.some((m) => m.content === 'cancel after usage')) {
      await new Promise((resolve) => setTimeout(resolve, 15000));
    }
    response.end('data: [DONE]\n\n');
  })
  .listen(9099, '0.0.0.0', () =>
    console.log('Isolated phase2 provider ready on9099; no headers or credential plaintext logged.'),
  );
