import { parseCSVContent, serializeModelCostsToCsv } from '../utils/csvHelpers';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, renderHook } from '@testing-library/react';
import { ConduitAdminClient, ModelType, PricingModel } from '@/lib/admin-api';
import { withAdminClient } from '@/lib/client/adminClient';
import { fetchAllModelCosts, useImportModelCostsWithAliases } from './useModelCostsApi';

jest.mock('@/lib/client/adminClient', () => ({ withAdminClient: jest.fn() }));
jest.mock('@/lib/notifications', () => ({
  notify: { success: jest.fn(), warning: jest.fn(), error: jest.fn() },
}));

const mockFetch: jest.MockedFunction<typeof fetch> = jest.fn();
global.fetch = mockFetch;

function response(body: unknown): Response {
  return {
    ok: true, status: 200, headers: new Headers({ 'content-type': 'application/json' }),
    text: async () => JSON.stringify(body),
  } as Response;
}

beforeEach(() => {
  mockFetch.mockReset();
  const client = new ConduitAdminClient({ baseUrl: 'https://admin.test', masterKey: 'test', retries: 0 });
  jest.mocked(withAdminClient).mockImplementation(run => run(client));
});

it('blocks a partial export when Admin omits pagination', async () => {
  mockFetch.mockResolvedValueOnce(response({ data: [{ id: 9 }] }));
  await expect(fetchAllModelCosts()).rejects.toThrow('Missing pagination');
});

it('imports only unique CSV aliases after checking later mapping pages for conflicts', async () => {
  const pagination = { pageSize: 1, totalPages: 2, totalItems: 2 };
  for (const page of [1, 2]) {
    mockFetch.mockResolvedValueOnce(response({
      pagination: { ...pagination, page },
      data: [{ modelAlias: 'shared', providerModelId: `unique-${page}`, modelProviderTypeAssociationId: page }],
    }));
  }
  mockFetch.mockResolvedValueOnce(response({ successCount: 1, failureCount: 0, errors: [] }));
  const queryClient = new QueryClient();
  const { result } = renderHook(useImportModelCostsWithAliases, {
    wrapper: ({ children }) => <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>,
  });
  const rows = parseCSVContent([
    'Cost Name,Associated Model Aliases,Model Type,Input Cost (per million tokens),Output Cost (per million tokens)',
    'Shared,Shared,Chat,1,2', 'unique-2,unique-2,Chat,1,2',
  ].join('\n'));
  await act(async () => {
    const outcome = await result.current.mutateAsync(rows);
    expect(outcome).toMatchObject({
      success: 1, failed: 1,
      errors: [{ costName: 'Shared' }],
    });
    expect(outcome.errors[0].error).toContain('Multiple model associations');
  });
  expect(mockFetch).toHaveBeenCalledTimes(3);
  const request = mockFetch.mock.calls[2][0] as Request;
  expect(request.method).toBe('POST');
  const body: unknown = Reflect.get(request, 'body');
  if (typeof body !== 'string') throw new Error('Expected a serialized import request.');
  expect(JSON.parse(body)).toMatchObject([{ costName: 'unique-2', modelProviderTypeAssociationIds: [2] }]);
});

it('imports a current snapshot by exact catalog ID without relying on any route', async () => {
  const pagination = { pageSize: 100, totalPages: 1, totalItems: 1, page: 1 };
  mockFetch.mockResolvedValueOnce(response({
    pagination, data: [{ identifiers: [{ id: 7, identifier: 'clip' }, { id: 8, identifier: 'clip' }] }],
  }));
  mockFetch.mockResolvedValueOnce(response({ successCount: 1, failureCount: 0, errors: [] }));
  const queryClient = new QueryClient();
  const { result } = renderHook(useImportModelCostsWithAliases, {
    wrapper: ({ children }) => <QueryClientProvider client={queryClient}>{children}</QueryClientProvider>,
  });
  const rows = parseCSVContent(serializeModelCostsToCsv([{
    id: 4, costName: 'Video', pricingModel: PricingModel.PerSecondVideo, modelType: ModelType.Video,
    pricingConfiguration: '{"baseRate":0.09}', inputCostPerMillionTokens: 0, outputCostPerMillionTokens: 0,
    modelProviderTypeAssociationIds: [8], associatedModelAliases: ['clip'], isActive: true,
    createdAt: '', updatedAt: '', effectiveDate: '', priority: 0, supportsBatchProcessing: false,
  }]));
  await act(async () => {
    expect(await result.current.mutateAsync(rows)).toEqual({ success: 1, failed: 0, errors: [] });
  });
  expect(mockFetch).toHaveBeenCalledTimes(2);
  const request = mockFetch.mock.calls[1][0] as Request;
  expect(request.url).toContain('/v1/admin/model-costs/import?snapshot=true');
  const body: unknown = Reflect.get(request, 'body');
  if (typeof body !== 'string') throw new Error('Expected a serialized import request.');
  expect(JSON.parse(body)).toMatchObject([{
    modelProviderTypeAssociationIds: [8], pricingModel: 'perSecondVideo', pricingConfiguration: { baseRate: 0.09 },
  }]);
});
