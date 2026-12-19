import * as signalR from '@microsoft/signalr';
import type { IHubProtocol } from '@microsoft/signalr';
import { ephemeralKeyClient } from '@/lib/client/ephemeralKeyClient';

// Type for MessagePackHubProtocol constructor
type MessagePackHubProtocolConstructor = new () => IHubProtocol;

// Key for SignalR MessagePack config in window object
const SIGNALR_MESSAGEPACK_KEY = '__SIGNALR_USE_MESSAGEPACK__';

// Lazy import for MessagePack protocol
let MessagePackHubProtocol: MessagePackHubProtocolConstructor | null = null;

/**
 * Lazy loads the MessagePack protocol module
 */
async function loadMessagePackProtocol(): Promise<MessagePackHubProtocolConstructor | null> {
  if (!MessagePackHubProtocol) {
    try {
      const msgpack = await import('@microsoft/signalr-protocol-msgpack');
      MessagePackHubProtocol = msgpack.MessagePackHubProtocol;
      return msgpack.MessagePackHubProtocol;
    } catch (error) {
      console.warn('MessagePack protocol not available, using JSON:', error);
      return null;
    }
  }
  return MessagePackHubProtocol;
}

/**
 * Checks if MessagePack protocol should be used based on environment variable
 */
function shouldUseMessagePack(): boolean {
  if (typeof window === 'undefined') {
    return process.env.NEXT_PUBLIC_SIGNALR_USE_MESSAGEPACK === 'true';
  }
  return (window as unknown as Record<string, unknown>)[SIGNALR_MESSAGEPACK_KEY] === true;
}

interface VideoProgressUpdate {
  taskId: string;
  status: string;
  progress?: number;
  message?: string;
  videoUrl?: string;
  error?: string;
}

export class VideoSignalRClient {
  private connection: signalR.HubConnection | null = null;
  private generation = 0;
  
  /**
   * Connect to the public video generation SignalR hub using an ephemeral key
   */
  async connect(
    taskId: string, 
    ephemeralKey?: string, // Made optional, will get one if not provided
    callbacks?: {
      onProgress?: (update: VideoProgressUpdate) => void;
      onCompleted?: (videoUrl: string) => void;
      onFailed?: (error: string) => void;
    }
  ): Promise<void> {
    // If already connected, disconnect first
    if (this.connection) {
      await this.disconnect();
    }
    const generation = ++this.generation;

    // Get ephemeral key if not provided
    let keyToUse = ephemeralKey;
    let gatewayApiUrl = 'http://localhost:5000'; // default

    if (!keyToUse) {
      const keyData = await ephemeralKeyClient.getKey('video-generation');
      keyToUse = keyData.key;
      gatewayApiUrl = keyData.gatewayApiUrl;
    }

    // Create a new connection to the public hub
    // Connect directly to the Gateway API - CORS is properly configured
    const hubUrl = `${gatewayApiUrl}/hubs/public/video-generation`;
    
    const builder = new signalR.HubConnectionBuilder()
      .withUrl(hubUrl, {
        // Don't send auth headers, we'll use the token in the subscribe call
        skipNegotiation: false,
        transport: signalR.HttpTransportType.WebSockets | signalR.HttpTransportType.ServerSentEvents | signalR.HttpTransportType.LongPolling
      })
      .withAutomaticReconnect([0, 2000, 5000, 10000, 30000]) // Retry with exponential backoff
      .configureLogging(signalR.LogLevel.Information);

    // Configure protocol (MessagePack if enabled, otherwise JSON)
    if (shouldUseMessagePack()) {
      const MessagePackProtocol = await loadMessagePackProtocol();
      if (MessagePackProtocol) {
        builder.withHubProtocol(new MessagePackProtocol());
        console.warn('Using MessagePack protocol for video generation hub');
      }
    }

    // A terminal HTTP result can arrive while the token or protocol loads.
    if (generation !== this.generation) return;
    const connection = builder.build();
    this.connection = connection;

    // Set up event handlers (only if callbacks provided)
    if (callbacks) {
      this.connection.on('taskProgress', (update: VideoProgressUpdate) => {
        if (update.taskId === taskId && callbacks.onProgress) {
          callbacks.onProgress(update);
        }
      });

      this.connection.on('taskCompleted', (data: { taskId: string; videoUrl: string }) => {
        if (data.taskId === taskId && callbacks.onCompleted) {
          callbacks.onCompleted(data.videoUrl);
        }
      });

      this.connection.on('taskFailed', (data: { taskId: string; error: string }) => {
        if (data.taskId === taskId && callbacks.onFailed) {
          callbacks.onFailed(data.error);
        }
      });
    }

    this.connection.on('taskSubscribed', (data: { taskId: string; message: string }) => {
      console.warn(`Successfully subscribed to task ${data.taskId}: ${data.message}`);
    });

    // Handle connection events
    this.connection.onreconnecting((error) => {
      console.warn('SignalR connection lost, reconnecting...', error);
    });

    const subscribe = async (reconnecting: boolean) => {
      if (reconnecting && !ephemeralKey) {
        const renewed = await ephemeralKeyClient.getKey('video-generation');
        if (renewed.gatewayApiUrl !== gatewayApiUrl) throw new Error('Gateway changed during reconnect');
        keyToUse = renewed.key;
      }
      if (this.connection !== connection || !keyToUse) return;
      try {
        await connection.invoke('SubscribeToTask', taskId, keyToUse);
      } catch (error) {
        if (ephemeralKey || !(error instanceof Error) || !/expired ephemeral key|ephemeral key has expired/i.test(error.message)) {
          throw error;
        }
        const renewed = await ephemeralKeyClient.refreshRejectedKey(keyToUse);
        if (renewed.gatewayApiUrl !== gatewayApiUrl) throw new Error('Gateway changed during reconnect');
        if (this.connection !== connection) return;
        keyToUse = renewed.key;
        await connection.invoke('SubscribeToTask', taskId, keyToUse);
      }
    };

    connection.onreconnected(() => {
      void subscribe(true).catch(() => {
        // An unauthorized subscription cannot deliver updates. Polling continues.
        if (this.connection === connection) void this.disconnect();
      });
    });

    this.connection.onclose((error) => {
      if (error) {
        console.error('SignalR connection closed with error:', error);
      } else {
        console.warn('SignalR connection closed');
      }
      if (this.connection === connection) this.connection = null;
    });

    // Start the connection
    try {
      await connection.start();
      await subscribe(false);
    } catch (error) {
      if (this.connection === connection) await this.disconnect();
      throw error;
    }
  }

  /**
   * Disconnect from SignalR
   */
  async disconnect(): Promise<void> {
    this.generation++;
    const connection = this.connection;
    this.connection = null;
    if (connection) {
      try {
        await connection.stop();
      } catch (error) {
        console.error('Error stopping SignalR connection:', error);
      }
    }
  }

  /**
   * Check if connected
   */
  isConnected(): boolean {
    return this.connection?.state === signalR.HubConnectionState.Connected;
  }
}

const activeVideoSignalRClients = new Map<string, VideoSignalRClient>();

export function createVideoSignalRClient(taskId: string): VideoSignalRClient {
  const client = new VideoSignalRClient();
  const previousClient = activeVideoSignalRClients.get(taskId);
  activeVideoSignalRClients.set(taskId, client);

  if (previousClient) {
    void previousClient.disconnect();
  }

  return client;
}

export async function disconnectVideoSignalRClient(
  taskId: string,
  expectedClient?: VideoSignalRClient
): Promise<void> {
  const activeClient = activeVideoSignalRClients.get(taskId);

  if (activeClient && (!expectedClient || activeClient === expectedClient)) {
    activeVideoSignalRClients.delete(taskId);
    await activeClient.disconnect();
    return;
  }

  if (expectedClient && activeClient !== expectedClient) {
    await expectedClient.disconnect();
  }
}
