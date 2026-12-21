import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';

const read = path => readFileSync(path, 'utf8');
const guide = read('docs/api-guides/agentic-workflows.md');
const admin = JSON.parse(read('Services/ConduitLLM.Admin/openapi-admin.json'));
const gateway = JSON.parse(read('Services/ConduitLLM.Gateway/openapi-gateway.json'));
const keyPath = '/v1/admin/virtual-keys';
const chatPath = '/v1/conduit/chat/completions';

function example(contract, path, extensions = []) {
  const marker = `\`POST ${path}\``;
  assert.ok(guide.includes(marker), `Missing ${marker}`);
  const block = guide.split(marker)[1].match(/```json\r?\n([\s\S]*?)```/);
  assert.ok(block, `Missing JSON example for ${path}`);
  const body = JSON.parse(block[1]);
  const { schema } = contract.paths[path].post.requestBody.content['application/json'];
  const { properties, required } = contract.components.schemas[schema.$ref.split('/').pop()];
  for (const field of required) assert.ok(Object.hasOwn(body, field), `${path} requires ${field}`);
  for (const [field, value] of Object.entries(body)) {
    if (extensions.includes(field)) continue;
    assert.ok(Object.hasOwn(properties, field), `${path}: unknown field ${field}`);
    const type = Array.isArray(value) ? 'array' : Number.isInteger(value) ? 'integer' : typeof value;
    assert.ok([properties[field].type].flat().includes(type), `${path}: unexpected ${type} for ${field}`);
  }
  return body;
}

test('agentic guide uses published operations and the right credential for each host', () => {
  for (const [, verb, path] of guide.matchAll(/`(GET|POST|PUT|PATCH|DELETE) (\/[^`\s]+)`/g)) {
    const contract = path.startsWith('/v1/admin/') ? admin : gateway;
    const operation = contract.paths[path]?.[verb.toLowerCase()];
    assert.ok(operation, `Unknown operation: ${verb} ${path}`);
    const scheme = contract === admin ? 'MasterKey' : 'VirtualKey';
    assert.ok(operation.security.some(rule => Object.hasOwn(rule, scheme)), `${path} must accept ${scheme}`);
  }
  const header = admin.components.securitySchemes.MasterKey.name;
  assert.ok(guide.includes(`${header}: <master-key>`));
  assert.equal(gateway.components.securitySchemes.VirtualKey.scheme, 'bearer');
  assert.ok(guide.includes('Authorization: Bearer <virtual-key>'));
});

test('agentic chat uses the model and integer configuration IDs granted by the key example', () => {
  const key = example(admin, keyPath);
  assert.ok(key.keyName.trim());
  assert.ok(Number.isInteger(key.virtualKeyGroupId) && key.virtualKeyGroupId > 0);
  assert.ok(Number.isInteger(key.rateLimitRpm) && key.rateLimitRpm > 0);

  // The public chat schema omits Conduit extensions. Check the actual wire
  // names against both the request model and the end-to-end provider fixture.
  const model = read('Shared/ConduitLLM.Core/Models/ChatCompletionRequest.cs');
  const fixture = read('Tests/ConduitLLM.GatewayNativeAotTests/NativeFunctionExecutionProbe.Agentic.cs');
  const extensions = ['function_configuration_ids', 'enable_agentic_mode', 'max_agentic_iterations'];
  for (const field of extensions) {
    assert.ok(model.includes(`JsonPropertyName("${field}")`), `Unknown request property: ${field}`);
    assert.ok(fixture.includes(`"${field}"`), `Missing chat fixture coverage: ${field}`);
  }
  const chat = example(gateway, chatPath, extensions);
  assert.ok(chat.model.trim());
  assert.deepEqual(key.allowedModels, [chat.model]);
  assert.ok(Array.isArray(chat.function_configuration_ids) && chat.function_configuration_ids.length > 0);
  assert.ok(chat.function_configuration_ids.every(id => Number.isInteger(id) && id > 0));
  assert.deepEqual(key.functionConfigurationIds, chat.function_configuration_ids);
  assert.equal(chat.enable_agentic_mode, true);
  assert.equal(chat.stream, false);
  const limit = chat.max_agentic_iterations;
  const min = Number(guide.match(/Agentic\.MinIterations=(\d+)/)?.[1]);
  const max = Number(guide.match(/Agentic\.MaxIterations=(\d+)/)?.[1]);
  assert.ok(Number.isInteger(limit) && limit >= min && limit <= max, 'Example exceeds the documented iteration range');
  assert.equal(chat.messages[0].role, 'user');
  assert.ok(chat.messages[0].content.trim());
});
