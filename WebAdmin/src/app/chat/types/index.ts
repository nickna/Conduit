import { inferAttachmentKind, type ChatAttachment, type ImageAttachment } from '@/lib/gateway-api';
export type { ChatAttachment, ImageAttachment };

export type ChatErrorType = 'rate_limit' | 'model_not_found' | 'auth_error' | 'network_error' | 'server_error';

export interface ChatMessage {
  id: string;
  role: 'user' | 'assistant' | 'system' | 'function';
  content: string;
  attachments?: ChatAttachment[];
  /** @deprecated Use attachments. */
  images?: ImageAttachment[];
  timestamp: Date;
  model?: string;
  functionCall?: {
    name: string;
    arguments: string;
  };
  toolCalls?: Array<{
    id: string;
    type: 'function';
    function: {
      name: string;
      arguments: string;
    };
  }>;
  name?: string;
  metadata?: {
    tokensUsed?: number;
    tokensPerSecond?: number;
    latency?: number;
    finishReason?: string;
    provider?: string;
    model?: string;
    promptTokens?: number;
    completionTokens?: number;
    timeToFirstToken?: number;
    streaming?: boolean;
    hasReasoning?: boolean;
    reasoning?: string;
    functionIds?: number[];
    functionNames?: string[];
    // Tool execution tracking
    toolExecutions?: Array<{
      tool_call_id?: string;
      function_name: string;
      status: 'started' | 'completed' | 'failed';
      result?: unknown;
      cost?: number;
      error_message?: string;
      timestamp: number;
    }>;
    requestPreview?: Record<string, unknown>;
  };
  error?: {
    type: ChatErrorType;
    code?: string;           // Provider-specific error code
    statusCode?: number;     // HTTP status code
    retryAfter?: number;     // Seconds until retry allowed (for rate limits)
    suggestions?: string[];  // Actionable suggestions (e.g., alternative models)
    technical?: string;      // Technical details for developers
    recoverable: boolean;    // Whether error can be automatically retried
  };
}

/** Conversations saved before mixed attachments used a separate image array. */
export function messageAttachments(message: ChatMessage) {
  return message.attachments ?? message.images;
}

export function countImages(attachments: ChatAttachment[] = []) {
  return attachments.filter(item => inferAttachmentKind(item) === 'image').length;
}

export interface ChatSession {
  id: string;
  title: string;
  messages: ChatMessage[];
  model: string;
  createdAt: Date;
  updatedAt: Date;
  parameters: ChatParameters;
}

export interface ChatParameters {
  temperature: number;
  maxTokens: number;
  topP: number;
  frequencyPenalty: number;
  presencePenalty: number;
  systemPrompt?: string;
  responseFormat?: 'text' | 'json_object';
  seed?: number;
  stop?: string[];
  stream?: boolean;
}

export interface ConversationStarter {
  id: string;
  title: string;
  prompt: string;
  category: string;
  icon: string;
}
