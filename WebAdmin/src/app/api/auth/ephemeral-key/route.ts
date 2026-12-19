import { NextRequest, NextResponse } from 'next/server';
import { webAdminOperator } from '@/lib/server/site-admin-auth';
import { toApiErrorResponse } from '@/lib/errors/api-errors';
import { getServerAdminClient, getServerGatewayClient } from '@/lib/server/api-client-config';
import type { WebAdminEphemeralKeyResponse } from '@/lib/api-transport/contracts';

interface EphemeralKeyRequest {
  purpose?: string; // Optional purpose for logging/tracking
}

const privateHeaders = new Headers([['Cache-Control', 'private, no-store']]);

export async function GET() {
  try {
    const operator = await webAdminOperator();
    if (operator.kind === 'denied') return new NextResponse(null, { status: operator.status, headers: privateHeaders });
    const virtualKeyId = await getServerAdminClient().system.getWebAdminVirtualKeyId();
    return NextResponse.json({ virtualKeyId }, { headers: privateHeaders });
  } catch (error) {
    return toApiErrorResponse(error);
  }
}

// POST /api/auth/ephemeral-key - Generate an ephemeral key for direct API access
export async function POST(request: NextRequest) {
  try {
    const operator = await webAdminOperator();
    if (operator.kind === 'denied') return new NextResponse(null, { status: operator.status, headers: privateHeaders });
    const body = await request.json() as EphemeralKeyRequest;
    
    // Get the WebAdmin's virtual key from Admin API
    const adminClient = getServerAdminClient();
    const webAdminVirtualKey = await adminClient.system.getWebAdminVirtualKey();

    // Get request metadata for tracking
    const sourceIP = request.headers.get('x-forwarded-for') ?? 
                     request.headers.get('x-real-ip') ?? 
                     'unknown';
    const userAgent = request.headers.get('user-agent') ?? 'unknown';
    
    // Use the local Gateway boundary to generate an ephemeral key.
    const coreClient = getServerGatewayClient(webAdminVirtualKey);
    const response = await coreClient.auth.generateEphemeralKey(webAdminVirtualKey, {
      metadata: {
        sourceIP,
        userAgent,
        purpose: body.purpose ?? 'web-admin-request'
      }
    });
    
    // Return the ephemeral key with Gateway API URL
    // Use the external URL that the browser can access
    const result = {
      ...response,
      coreApiUrl: process.env.CONDUIT_API_EXTERNAL_URL ?? 'http://localhost:5000',
    } satisfies WebAdminEphemeralKeyResponse;
    
    return NextResponse.json(result, { headers: privateHeaders });
  } catch (error) {
    return toApiErrorResponse(error);
  }
}
