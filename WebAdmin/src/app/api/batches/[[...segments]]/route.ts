import { proxyBatchRequest } from '@/lib/server/batch-proxy';

type RouteContext = { params: Promise<{ segments?: string[] }> };

export async function GET(request: Request, context: RouteContext) {
  return proxyBatchRequest(request, (await context.params).segments ?? []);
}

export const POST = GET;
