// ImageAttachment moved to SDK - import from the local Gateway API boundary
import type { ChatAttachment, ImageAttachment, TextContent, ImageContent, MessageContent } from '@/lib/gateway-api';
export type { ChatAttachment, ImageAttachment };

// Content types for chat messages - re-exported from the Gateway API boundary
export type {
  TextContent,
  ImageContent,
  VideoContent,
  AudioContent,
  FileContent,
  MessageContentPart,
  MessageContent,
} from '@/lib/gateway-api';

// Content helpers
export const ContentHelpers = {
  text: (text: string): TextContent => ({
    type: 'text',
    text,
  }),
  
  imageUrl: (url: string, detail?: 'auto' | 'low' | 'high'): ImageContent => ({
    type: 'image_url',
    image_url: {
      url,
      detail,
    },
  }),
  
  imageBase64: (base64: string, mimeType: string, detail?: 'auto' | 'low' | 'high'): ImageContent => ({
    type: 'image_url',
    image_url: {
      url: `data:${mimeType};base64,${base64}`,
      detail,
    },
  }),
};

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
    // API request data (for user messages)
    apiRequest?: {
      messages: Array<{
        role: 'system' | 'user' | 'assistant';
        content: string;
        attachments?: ChatAttachment[];
        images?: ImageAttachment[];
      }>;
      model: string;
      temperature?: number;
      max_tokens?: number;
      top_p?: number;
      frequency_penalty?: number;
      presence_penalty?: number;
      seed?: number;
      stop?: string[];
      response_format?: { type: string };
      stream?: boolean;
      function_configuration_ids?: number[];
      [key: string]: unknown; // For dynamic parameters
    };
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
  return attachments.filter(item => (item.kind ?? 'image') === 'image').length;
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

// Re-export ChatPreset type from Core SDK
export type { ChatPreset, ChatPresetParameters } from '@/lib/gateway-api';

export interface ConversationStarter {
  id: string;
  title: string;
  prompt: string;
  category: string;
  icon: string;
}

export interface ModelWithCapabilities {
  id: string;
  providerId: string;
  providerName?: string;
  displayName: string;
  maxContextTokens?: number;
  supportsVision?: boolean;
  supportsVideoInput?: boolean;
  supportsAudioInput?: boolean;
  supportsFileInput?: boolean;
  supportsPdfInput?: boolean;
  supportsJsonMode?: boolean;
  supportsStreaming?: boolean;
}

export interface ChatCompletionRequest {
  messages: Array<{
    role: 'system' | 'user' | 'assistant';
    content: MessageContent;
  }>;
  model: string;
  stream?: boolean;
  temperature?: number;
  max_tokens?: number;
  top_p?: number;
  frequency_penalty?: number;
  presence_penalty?: number;
  seed?: number;
  stop?: string[];
  response_format?: {
    type: 'json_object';
  };
}

export interface ChatCompletionResponse {
  id: string;
  object: string;
  created: number;
  model: string;
  choices: Array<{
    index: number;
    message: {
      role: string;
      content: string;
    };
    ['finish_reason']: string;
  }>;
  usage?: {
    ['prompt_tokens']: number;
    ['completion_tokens']: number;
    ['total_tokens']: number;
  };
}
