import {
  ConduitAdminClient,
  ExecutionState,
  FunctionPricingModel,
  FunctionProviderType,
  FunctionPurpose,
} from '..';

const mockFetch: jest.MockedFunction<typeof fetch> = jest.fn();
global.fetch = mockFetch;

function response(body: unknown, status = 200): Response {
  return {
    ok: status < 400,
    status,
    statusText: 'OK',
    url: 'https://admin.test',
    headers: new Headers({ 'content-type': 'application/json' }),
    text: async () => JSON.stringify(body),
  } as Response;
}

function client() {
  return new ConduitAdminClient({
    baseUrl: 'https://admin.test',
    masterKey: 'master-key',
    retries: 0,
  });
}

function requestBody(): Record<string, unknown> {
  const request = mockFetch.mock.calls.at(-1)?.[0] as Request;
  return JSON.parse(Reflect.get(request, 'body') as unknown as string) as Record<string, unknown>;
}

beforeEach(() => mockFetch.mockReset());

describe('canonical function contracts', () => {
  it('edits masked provider credentials with a route ID and no secret or unrelated fields', async () => {
    const credential = { id: 4, providerType: 'exa', functionConfigurationId: 0,
      keyName: 'Lookup', maskedApiKey: '********', isEnabled: true, isPrimary: false, functionAccountGroup: 0 };
    mockFetch.mockResolvedValueOnce(response(credential))
      .mockResolvedValueOnce(response({ ...credential, keyName: 'Renamed' }));
    const service = client().functionCredentials;
    const original = await service.getById(4);
    expect(original.providerType).toBe('exa');
    await service.update(original.id, { keyName: 'Renamed' });
    const request = mockFetch.mock.calls[1][0];
    expect(request).toMatchObject({ method: 'PATCH', url: 'https://admin.test/v1/admin/function-credentials/4' });
    expect(requestBody()).toEqual({ keyName: 'Renamed' });
  });

  it('rejects a credential without a provider instead of crashing the editor', async () => {
    mockFetch.mockResolvedValueOnce(response({ id: 8, keyName: 'Legacy', maskedApiKey: '********' }));
    await expect(client().functionCredentials.getById(8)).rejects.toThrow('without an ID or provider');
  });

  it('keeps the reviewed scope and exact preview cutoff through the cleanup request', async () => {
    const cutoff = '2026-06-05T10:00:00.1234567Z';
    mockFetch.mockResolvedValueOnce(response({ affectedCount: 2, cutoff }))
      .mockResolvedValueOnce(response({ deletedCount: 2, message: 'Removed two' }));
    const service = client().functionExecutions;
    const scope = { olderThanDays: 14, state: 'timedOut', functionConfigurationId: 7 };
    const preview = await service.previewCleanup(scope);
    const result = await service.cleanup({ ...scope, expectedCount: preview.affectedCount, cutoff: preview.cutoff });
    expect(result.deletedCount).toBe(2);
    for (const [index, [request]] of mockFetch.mock.calls.entries()) {
      if (typeof request === 'string' || !('url' in request)) throw new Error('Expected contract request');
      expect(request.method).toBe(index === 0 ? 'GET' : 'DELETE');
      expect(Object.fromEntries(new URL(request.url).searchParams)).toEqual({
        olderThanDays: '14', state: 'timedOut', functionConfigurationId: '7',
        ...(index === 1 && { expectedCount: '2', cutoff }),
      });
    }
  });

  it('sends nested null deletion markers without touching other configuration fields', async () => {
    mockFetch.mockResolvedValueOnce(response({ id: 7, configurationName: 'Weather', providerType: 'exa',
      purpose: 'search', defaultExecutionMode: 'synchronous', isEnabled: true, providerSettings: { nested: { keep: 1 } } }));
    const saved = await client().functionConfigurations.update(7, {
      providerSettings: '{"nested":{"removed":null}}', parameterSchema: '{"required":null}',
    });
    expect(requestBody()).toEqual({ providerSettings: { nested: { removed: null } }, parameterSchema: { required: null } });
    expect(saved.providerSettings).toEqual('{"nested":{"keep":1}}');
  });

  it('sends assignments and scalar rates to the fields used by the calculator', async () => {
    const price = {
      costName: 'Search', providerType: FunctionProviderType.Exa, pricingModel: FunctionPricingModel.FlatRate,
      costPerExecution: 0.01234567, functionConfigurationIds: [17],
      effectiveDate: '2026-07-23T20:00:00Z', isActive: true,
    };
    mockFetch.mockResolvedValueOnce(response({ ...price, id: 12 }, 201));
    const saved = await client().functionCosts.create(price);
    expect(requestBody()).toEqual(price);
    expect(saved).toMatchObject(price);

    const changes = { costPerExecution: 0, expiryDate: null, functionConfigurationIds: [] };
    mockFetch.mockResolvedValueOnce(response({ ...saved, ...changes }));
    await client().functionCosts.update(saved.id, changes);
    expect(requestBody()).toEqual(changes);
  });

  it('sends configuration JSON as objects and keeps editor strings local', async () => {
    mockFetch.mockResolvedValueOnce(response({
      id: 7,
      configurationName: 'Weather',
      providerType: FunctionProviderType.Exa,
      purpose: FunctionPurpose.Search,
      defaultExecutionMode: 'synchronous',
      isEnabled: true,
      providerSettings: { region: 'us' },
      parameterSchema: { type: 'object', required: ['query'] },
      createdAt: '2026-07-23T20:00:00Z',
      updatedAt: '2026-07-23T20:00:00Z',
    }, 201));

    const result = await client().functionConfigurations.create({
      configurationName: 'Weather',
      providerType: FunctionProviderType.Exa,
      purpose: FunctionPurpose.Search,
      providerSettings: '{"region":"us"}',
      parameterSchema: '{"type":"object","required":["query"]}',
    });

    expect(requestBody()).toEqual(expect.objectContaining({
      providerSettings: { region: 'us' },
      parameterSchema: { type: 'object', required: ['query'] },
    }));
    expect(JSON.parse(result.parameterSchema ?? '{}')).toEqual({
      type: 'object',
      required: ['query'],
    });
  });

  it('rejects non-object configuration JSON before issuing a request', async () => {
    await expect(client().functionConfigurations.create({
      configurationName: 'Weather',
      providerType: FunctionProviderType.Exa,
      purpose: FunctionPurpose.Search,
      parameterSchema: '[]',
    })).rejects.toThrow('parameterSchema must be a valid JSON object');
    expect(mockFetch).not.toHaveBeenCalled();
  });

  it('maps the shared execution and scoped Admin diagnostics', async () => {
    mockFetch.mockResolvedValueOnce(response({
      id: '85f88aa3-a3e3-43d3-9e12-f33c4f6dcb36',
      functionId: 7,
      status: ExecutionState.Completed,
      input: { query: 'weather' },
      output: { answer: 'sunny' },
      createdAt: '2026-07-23T20:00:00Z',
      durationMs: 13,
      cost: { estimated: 0.001, actual: 0.002, currency: 'USD', breakdown: { units: 1 } },
      admin: {
        virtualKeyId: 11,
        executionMode: 'synchronous',
        retryCount: 0,
        version: 3,
        webhookDelivered: false,
      },
    }));

    const result = await client().functionExecutions.getById(
      '85f88aa3-a3e3-43d3-9e12-f33c4f6dcb36',
    );

    expect(result.functionId).toBe(7);
    expect(result.status).toBe(ExecutionState.Completed);
    expect(result.durationMs).toBe(13);
    expect(result.cost?.actual).toBe(0.002);
    expect(result.admin.virtualKeyId).toBe(11);
    expect(result.admin.version).toBe(3);
  });

  it('sends function pricing configuration as structured JSON', async () => {
    mockFetch.mockResolvedValueOnce(response({
      id: 2,
      costName: 'Search',
      providerType: FunctionProviderType.Exa,
      pricingModel: FunctionPricingModel.FlatRate,
      pricingConfiguration: { costPerExecution: 0.001 },
      isActive: true,
      priority: 1,
      effectiveDate: '2026-07-23T20:00:00Z',
      createdAt: '2026-07-23T20:00:00Z',
      updatedAt: '2026-07-23T20:00:00Z',
    }, 201));

    const result = await client().functionCosts.create({
      costName: 'Search',
      providerType: FunctionProviderType.Exa,
      pricingModel: FunctionPricingModel.FlatRate,
      pricingConfiguration: '{"costPerExecution":0.001}',
    });

    expect(requestBody()).toEqual(expect.objectContaining({
      pricingConfiguration: { costPerExecution: 0.001 },
    }));
    expect(JSON.parse(result.pricingConfiguration)).toEqual({ costPerExecution: 0.001 });
  });
});
