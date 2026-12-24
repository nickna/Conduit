import { ConduitAdminClient } from '..';
import { readAllPages } from '../client/pagination';
import { findMappingAssociation, mappingChanges } from '@/app/model-mappings/edit/mappingEdit';

const mockFetch: jest.MockedFunction<typeof fetch> = jest.fn();
global.fetch = mockFetch;

function response(body: unknown): Response {
  return {
    ok: true, status: 200, headers: new Headers({ 'content-type': 'application/json' }),
    text: async () => JSON.stringify(body),
  } as Response;
}

function page(pageNumber: number, totalItems: number, pageSize = 100) {
  const offset = (pageNumber - 1) * pageSize;
  return {
    data: Array.from({ length: Math.min(pageSize, totalItems - offset) }, (item, i) => ({
      providerType: 'exa', purpose: 'search', defaultExecutionMode: 'synchronous',
      id: offset + i + 1, identifiers: [{ id: offset + i + 300 }],
    })),
    pagination: { page: pageNumber, pageSize, totalItems, totalPages: Math.ceil(totalItems / pageSize) },
  };
}

const client = new ConduitAdminClient({ baseUrl: 'https://admin.test', masterKey: 'test', retries: 0 });
beforeEach(() => mockFetch.mockReset());

it('reads distinct model names beyond the first page and sends error ranges independently of exact codes', async () => {
  mockFetch.mockResolvedValueOnce(response({ ...page(1, 2, 1), data: ['first'] }))
    .mockResolvedValueOnce(response({ ...page(2, 2, 1), data: ['last'] }))
    .mockResolvedValueOnce(response(page(1, 0)));
  await expect(client.analytics.getDistinctModels()).resolves.toEqual(['first', 'last']);
  expect((mockFetch.mock.calls[1][0] as Request).url).toContain('/analytics/logs/models?page=2&pageSize=1');
  await client.analytics.getRequestLogs({ statusGroup: 'error' });
  expect((mockFetch.mock.calls[2][0] as Request).url).toMatch(/logs\?statusGroup=error$/);
});

it('requests a full alias match when a model is selected', async () => {
  mockFetch.mockResolvedValueOnce(response(page(1, 0)));
  await client.analytics.getRequestLogs({ model: 'gpt-4' });
  const url = new URL((mockFetch.mock.calls[0][0] as Request).url);
  expect(url.searchParams.get('model')).toBe('gpt-4');
  expect(url.searchParams.get('exactModel')).toBe('true');
});

it.each([
  ['virtual keys', () => client.virtualKeys.listAll()],
  ['groups', () => client.virtualKeyGroups.listAll()],
  ['providers', () => client.providers.listAll()],
  ['functions', () => client.functionConfigurations.list()],
  ['mapping aliases', () => client.modelMappings.list()],
] as const)('reads %s through the last page at the server-selected page size', async (label, load) => {
  mockFetch.mockResolvedValueOnce(response(page(1, 101))).mockResolvedValueOnce(response(page(2, 101)));
  const rows = await load();
  expect(rows).toHaveLength(101);
  expect(rows[100]).toMatchObject({ id: 101 });
  expect((mockFetch.mock.calls[1][0] as Request).url).toContain('page=2&pageSize=100');
});

it('fails visibly on an incomplete or repeated page and stops on cancellation', async () => {
  await expect(readAllPages(async () => page(1, 101))).rejects.toThrow('Incomplete');
  await expect(readAllPages(async () => ({ ...page(1, 10), data: page(1, 9).data }))).rejects.toThrow('changed');
  const controller = new AbortController();
  const get = jest.fn(async () => { controller.abort(); return page(1, 101); });
  await expect(readAllPages(get, controller.signal)).rejects.toMatchObject({ name: 'AbortError' });
  expect(get).toHaveBeenCalledTimes(1);
});

it('looks up providers only for the model that owns the later association', async () => {
  mockFetch.mockResolvedValueOnce(response(page(1, 51, 50)))
    .mockResolvedValueOnce(response(page(2, 51, 50)))
    .mockResolvedValueOnce(response({ ...page(1, 1), data: [{ associationId: 350 }] }));
  await expect(findMappingAssociation(client, 350)).resolves.toMatchObject({ modelId: 51, associationId: 350 });
  expect(mockFetch).toHaveBeenCalledTimes(3);
  expect((mockFetch.mock.calls[2][0] as Request).url).toContain('/models/51/available-providers');
});

it('passes only the disable flag to Admin for legacy mappings', () => {
  const original = { modelAlias: 'alias', providerId: 1, priority: 0, weight: 1, isEnabled: true };
  expect(mappingChanges(original, { ...original, isEnabled: false })).toEqual({ isEnabled: false });
});

it('retains page counts on provider review and run history', async () => {
  mockFetch.mockResolvedValueOnce(response(page(2, 201, 200))).mockResolvedValueOnce(response(page(2, 26, 25)));
  const drift = await client.providerSync.listDrift({ page: 2, pageSize: 200 });
  const runs = await client.providerSync.listRuns(2, 25);
  expect(drift.pagination.totalItems).toBe(201);
  expect(drift.data[0].id).toBe(201);
  expect(runs.pagination.totalItems).toBe(26);
  expect(runs.data[0].id).toBe(26);
});
