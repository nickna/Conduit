import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { fireEvent, render, screen, waitFor } from '@/app/test-utils';
import BatchHistoryPage from './page';
import BatchDetails from './BatchDetails';
import { cost } from './batch-client';

const fetchMock = jest.mocked(fetch);
function reply(body: unknown, status = 200): Response {
  return { ok: status >= 200 && status < 300, status, json: () => Promise.resolve(body),
    headers: new Headers({ 'content-type': 'application/json' }) } as Response;
}
const job = { id: 'batch_a', virtualKeyId: 41, virtualKeyGroupId: 1, model: 'alias', providerId: 7,
  providerType: 'Groq', status: 'Expired', settlement: 'NeedsReconciliation', totalCount: 3, completedCount: 1,
  failedCount: 1, createdAt: '2026-12-01T00:00:00Z', updatedAt: '2026-12-02T00:00:00Z',
  completionWindow: '24h', reservedAmount: '2.00000000', actualCost: null, alerts: ['Missing usage on a row.'] };
const detail = { job, confirmedCost: '0.00000003', standardCost: null, savings: null,
  outcomes: { pending: 1, succeeded: 1, failed: 0, cancelled: 0, expired: 1 }, cancellingAt: null, cancellationSent: false,
  comparisonNote: 'A complete comparison is unavailable while usage is unresolved.', errors: [{ code: 'missing_usage', message: 'Usage not reported.' }],
  files: [{ kind: 'output', available: true }, { kind: 'error', available: false }, { kind: 'input', available: false }] };
function mount(view: React.ReactElement) {
  return render(<QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>{view}</QueryClientProvider>);
}

describe('batch management', () => {
  beforeEach(() => fetchMock.mockReset());
  it('displays backend amounts without rounding, double discounting or substituting zero', () => {
    expect(cost('987654321.00000001')).toBe('$987,654,321.00000001');
    expect(cost('0.00000000')).toBe('$0.00');
    expect(cost('-0.11000001')).toBe('-$0.11000001');
    expect(cost(null)).toBe('Unavailable');
  });
  it('paginates on the server and resets to page one when the operator applies a filter', async () => {
    fetchMock.mockImplementation(() => Promise.resolve(reply({ items: [job], totalCount: 30, pageSize: 25, page: 1 })));
    mount(<BatchHistoryPage />);
    expect(await screen.findByRole('link', { name: 'batch_a' })).toHaveAttribute('href', '/batches/batch_a');
    fireEvent.click(screen.getByText('2', { selector: 'button' }));
    await waitFor(() => expect(fetchMock.mock.lastCall?.[0]).toEqual(expect.stringContaining('page=2')));
    fireEvent.change(screen.getByLabelText('Model alias'), { target: { value: 'model-x' } });
    fireEvent.click(screen.getByLabelText('Only jobs needing attention'));
    fireEvent.click(screen.getByRole('button', { name: 'Apply filters' }));
    await waitFor(() => expect(fetchMock.mock.lastCall?.[0]).toEqual(expect.stringContaining('model=model-x')));
    expect(fetchMock.mock.lastCall?.[0]).toEqual(expect.stringContaining('page=1'));
    expect(fetchMock.mock.lastCall?.[0]).toEqual(expect.stringContaining('needsAttention=true'));
  });
  it('separates partial outcomes, settlement evidence and unavailable comparisons, and shows only retained downloads', async () => {
    fetchMock.mockResolvedValue(reply(detail));
    mount(<BatchDetails id="batch_a" />);
    expect(await screen.findByText('Expired')).toBeInTheDocument();
    expect(screen.getByText('Needs reconciliation')).toBeInTheDocument();
    expect(screen.getByText('Missing usage on a row.')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Open the batch reconciliation procedure' })).toHaveAttribute('href', '/batches/recovery');
    expect(screen.getByText('$0.00000003')).toBeInTheDocument();
    expect(screen.getByText('Unsettled')).toBeInTheDocument();
    expect(screen.getByText(detail.comparisonNote)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Download output' })).toHaveAttribute('href', '/api/batches/batch_a/files/output');
    expect(screen.queryByRole('link', { name: 'Download input' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Request cancellation' })).not.toBeInTheDocument();
  });
  it('requests cancellation only after confirmation and refreshes status without submitting new work', async () => {
    fetchMock.mockImplementation((url, init) => {
      if (init?.method === 'POST') return Promise.resolve(reply(null, 202));
      expect(url).toBe('/api/batches/batch_a');
      return Promise.resolve(reply({ ...detail, job: { ...job, status: 'Polling' } }));
    });
    mount(<BatchDetails id="batch_a" />);
    fireEvent.click(await screen.findByRole('button', { name: 'Request cancellation' }));
    expect(fetchMock.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(false);
    fireEvent.click(await screen.findByRole('button', { name: 'Confirm cancellation' }));
    await screen.findByText(/Cancellation was requested/);
    expect(fetchMock.mock.calls.filter(([, init]) => init?.method === 'POST').map(([url]) => url)).toEqual(['/api/batches/batch_a/cancel']);
  });
  it('reports authorization failures without rendering cached private files', async () => {
    fetchMock.mockResolvedValueOnce(reply(detail)).mockResolvedValue(reply(null, 403));
    mount(<BatchDetails id="batch_a" />);
    await screen.findByRole('link', { name: 'Download output' });
    fireEvent.click(screen.getByRole('button', { name: 'Refresh status' }));
    expect(await screen.findByText('Site administrator access is required.')).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Download output' })).not.toBeInTheDocument();
  });
});
