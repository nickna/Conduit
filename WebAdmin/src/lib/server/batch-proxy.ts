import { webAdminOperator } from './site-admin-auth';
import createClient from 'openapi-fetch';
import type { paths } from '@/generated/admin-api';

type ListQuery = NonNullable<paths['/v1/admin/batches']['get']['parameters']['query']>;
function privateHeaders(mime?: string, filename?: string) {
  const headers = new Headers([['Cache-Control', 'private, no-store'], ['X-Content-Type-Options', 'nosniff']]);
  if (mime) headers.set('Content-Type', mime);
  if (filename) headers.set('Content-Disposition', `attachment; filename="${filename}"`);
  return headers;
}
const textKeys = ['status', 'from', 'to', 'model'] as const;
const numberKeys = ['page', 'pageSize', 'virtualKeyId', 'providerId'] as const;

function readQuery(search: URLSearchParams): ListQuery | undefined {
  const result: ListQuery = {};
  for (const key of search.keys()) {
    if (![...textKeys, ...numberKeys, 'needsAttention'].some(name => name === key) || search.getAll(key).length !== 1) return undefined;
  }
  const attention = search.get('needsAttention');
  if (attention !== null) {
    if (attention !== 'true' && attention !== 'false') return undefined;
    result.needsAttention = attention === 'true';
  }
  for (const key of textKeys) {
    const value = search.get(key);
    if (value !== null) result[key] = value;
  }
  for (const key of numberKeys) {
    const value = search.get(key);
    if (value === null) continue;
    if (!/^[1-9]\d*$/.test(value) || !Number.isSafeInteger(Number(value))) return undefined;
    result[key] = Number(value);
  }
  return result;
}

const failure = (status: number) => new Response(null, { status, headers: privateHeaders() });

export async function proxyBatchRequest(request: Request, segments: string[]): Promise<Response> {
  const operator = await webAdminOperator();
  if (operator.kind === 'denied') return failure(operator.status);

  const [id, action, kind] = segments;
  if (segments.length && !/^[A-Za-z0-9_-]{1,128}$/.test(id)) return failure(404);
  const url = new URL(request.url);
  const cancel = request.method === 'POST' && segments.length === 2 && action === 'cancel';
  const download = request.method === 'GET' && segments.length === 3 && action === 'files' &&
    (kind === 'input' || kind === 'output' || kind === 'error');
  const read = request.method === 'GET' && segments.length <= 1;
  if (!cancel && !download && !read) return failure(404);
  if (cancel && (request.headers.get('x-conduit-batch-action') !== 'cancel' ||
      (request.headers.get('sec-fetch-site') !== 'same-origin' && request.headers.get('origin') !== url.origin))) {
    return failure(403);
  }
  const query = readQuery(url.searchParams);
  if (!query || (segments.length && url.searchParams.size > 0)) return failure(400);

  const masterKey = process.env.CONDUIT_API_TO_API_BACKEND_AUTH_KEY;
  if (!masterKey) return failure(503);
  const client = createClient<paths>({
    baseUrl: process.env.CONDUIT_ADMIN_API_BASE_URL ?? 'http://admin-api:5002',
    headers: new Headers([['X-Master-Key', masterKey], ['X-Admin-User-Id', operator.actor]]),
    cache: 'no-store', redirect: 'error',
  });
  try {
    const options = { signal: request.signal, parseAs: 'stream' as const };
    let upstream: Response;
    if (cancel) {
      upstream = (await client.POST('/v1/admin/batches/{id}/cancel', { ...options, params: { path: { id } } })).response;
    } else if (download) {
      upstream = (await client.GET('/v1/admin/batches/{id}/files/{kind}', { ...options, params: { path: { id, kind } } })).response;
    } else if (id) {
      upstream = (await client.GET('/v1/admin/batches/{id}', { ...options, params: { path: { id } } })).response;
    } else {
      upstream = (await client.GET('/v1/admin/batches', { ...options, params: { query } })).response;
    }

    if (!upstream.ok) {
      if (!download) return failure(upstream.status);
      const message = upstream.status === 404 ? 'This file has expired or is unavailable.' : 'The batch file could not be downloaded.';
      return new Response(message, { status: upstream.status, headers: privateHeaders('text/plain; charset=utf-8') });
    }
    if (cancel) {
      // The dashboard needs only the acknowledgement. Release the upstream JSON body.
      await upstream.body?.cancel().catch(() => undefined);
      return new Response(null, { status: upstream.status, headers: privateHeaders() });
    }
    return new Response(upstream.body, {
      status: upstream.status,
      headers: download ? privateHeaders('application/jsonl', `${id}-${kind}.jsonl`) : privateHeaders('application/json'),
    });
  } catch {
    return failure(502);
  }
}
