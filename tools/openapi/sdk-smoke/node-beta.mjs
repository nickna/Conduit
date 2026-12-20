// Explicit deployment probe. Use a funded test key and isolated routes.
import assert from 'node:assert/strict';
import OpenAI, { BadRequestError } from 'openai';

let step = 'configuration';

function required(name) {
  const value = process.env[`CONDUIT_SMOKE_${name}`]?.trim();
  assert(value);
  return value;
}

function pass(valid) {
  assert(valid);
  console.log(new Date().toISOString(), 'node', step, 'PASS');
}

function validImage(data) {
  return data?.length > 0 && Buffer.from(data, 'base64').toString('base64') === data;
}

// Bound the entire run, including response bodies after the SDK receives headers.
const deadline = setTimeout(() => {
  console.error(new Date().toISOString(), 'node', step, 'FAIL timeout');
  process.exit(1);
}, 300_000);
try {
  const url = new URL(required('BASE_URL'));
  const local = ['localhost', '127.0.0.1', '[::1]'].includes(url.hostname);
  assert(url.protocol === 'https:' || (local && url.protocol === 'http:'));
  assert(!url.username && !url.password && !url.search && !url.hash && /\/v1\/?$/.test(url.pathname));
  const aliases = ['CHAT', 'EMBEDDING', 'IMAGE', 'IMAGE_STREAM', 'SPEECH'].map(name => required(name + '_MODEL'));
  const [chat, embedding, image, imageStream, speech] = aliases;
  const client = new OpenAI({
    baseURL: url.href, apiKey: required('API_KEY'), maxRetries: 0, timeout: 120_000,
    fetchOptions: { redirect: 'error' }, logLevel: 'off',
  });

  step = 'models.list';
  const models = await client.models.list();
  pass(models.object === 'list' && aliases.every(id => models.data.some(model => model.id === id)));

  step = 'models.retrieve';
  const model = await client.models.retrieve(chat);
  pass(model.id === chat && model.object === 'model' && Number.isInteger(model.created) && model.owned_by);

  const request = {
    model: chat, messages: [{ role: 'user', content: 'Reply with just OK.' }], max_completion_tokens: 64,
  };
  step = 'chat.fingerprint-400';
  await assert.rejects(client.chat.completions.create({ ...request, system_fingerprint: 'probe' }),
    error => error instanceof BadRequestError && error.status === 400 && error.type === 'invalid_request_error'
      && error.code === 'unsupported_parameter' && error.param === 'system_fingerprint');
  pass(true);

  step = 'chat.create';
  const result = await client.chat.completions.create(request);
  const choice = result.choices[0];
  pass(result.object === 'chat.completion' && choice.message.content?.trim() && choice.finish_reason);

  step = 'chat.stream';
  let text = '', finished = false;
  for await (const chunk of await client.chat.completions.create({ ...request, stream: true })) {
    assert(chunk.object === 'chat.completion.chunk');
    for (const item of chunk.choices) {
      text += item.delta.content ?? '';
      finished ||= Boolean(item.finish_reason);
    }
  }
  pass(text.trim() && finished);

  step = 'embeddings';
  const vectors = await client.embeddings.create({ model: embedding, input: 'Node beta probe' });
  const vector = vectors.data[0].embedding;
  pass(vectors.object === 'list' && Array.isArray(vector) && vector.length && vector.every(Number.isFinite));

  step = 'images';
  const prompt = 'A small blue square';
  const images = await client.images.generate({ model: image, prompt, response_format: 'b64_json' });
  pass(images.data.length === 1 && validImage(images.data[0].b64_json));

  step = 'images.stream';
  let completed = false;
  const events = await client.images.generate({ model: imageStream, prompt, stream: true, partial_images: 1 });
  for await (const event of events) {
    assert(!completed && validImage(event.b64_json));
    completed = event.type === 'image_generation.completed';
    assert(completed || event.type === 'image_generation.partial_image');
  }
  pass(completed);

  step = 'speech';
  const audio = await client.audio.speech.create({ model: speech, input: 'Hello', voice: 'alloy', response_format: 'mp3' });
  pass(audio.headers.get('content-type')?.split(';')[0] === 'audio/mpeg' && (await audio.arrayBuffer()).byteLength);
} catch (error) {
  // Exception messages may include credentials, URLs or upstream content.
  const status = Number.isInteger(error.status) ? `HTTP ${error.status}` : 'client or contract';
  console.error(new Date().toISOString(), 'node', step, 'FAIL', status);
  process.exitCode = 1;
} finally {
  clearTimeout(deadline);
}
