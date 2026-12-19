/**
 * Common error types for Conduit SDK clients
 *
 * This module provides a unified error hierarchy for both Admin and Core SDKs,
 * consolidating previously duplicated error classes.
 */

export class ConduitError extends Error {
  public statusCode: number;
  public code: string;
  public context?: Record<string, unknown>;

  // Admin SDK specific fields
  public details?: unknown;
  public endpoint?: string;
  public method?: string;

  // Core SDK specific fields
  public type?: string;
  public param?: string;

  constructor(
    message: string,
    statusCode: number = 500,
    code: string = "INTERNAL_ERROR",
    context?: Record<string, unknown>,
  ) {
    super(message);
    this.name = this.constructor.name;
    this.statusCode = statusCode;
    this.code = code;
    this.context = context;

    // Preserve additional context from the constructor pattern
    if (context) {
      // Admin SDK fields
      this.details = context.details;
      this.endpoint = context.endpoint as string | undefined;
      this.method = context.method as string | undefined;

      // Core SDK fields
      this.type = context.type as string | undefined;
      this.param = context.param as string | undefined;
    }

    // Ensure proper prototype chain for instanceof checks
    Object.setPrototypeOf(this, new.target.prototype);

    // Capture stack trace for better debugging
    if (Error.captureStackTrace) {
      Error.captureStackTrace(this, this.constructor);
    }
  }

  toJSON() {
    return {
      name: this.name,
      message: this.message,
      statusCode: this.statusCode,
      code: this.code,
      context: this.context,
      details: this.details,
      endpoint: this.endpoint,
      method: this.method,
      type: this.type,
      param: this.param,
      timestamp: new Date().toISOString(),
    };
  }

  // Helper method for Next.js serialization
  toSerializable() {
    return {
      isConduitError: true,
      ...this.toJSON(),
    };
  }

  // Static method to reconstruct from serialized error
  static fromSerializable(data: unknown): ConduitError {
    if (
      !data ||
      typeof data !== "object" ||
      !("isConduitError" in data) ||
      !(data as { isConduitError: unknown }).isConduitError
    ) {
      throw new Error("Invalid serialized ConduitError");
    }

    const errorData = data as unknown as {
      message: string;
      statusCode: number;
      code: string;
      context?: Record<string, unknown>;
      details?: unknown;
      endpoint?: string;
      method?: string;
      type?: string;
      param?: string;
    };

    const error = new ConduitError(
      errorData.message,
      errorData.statusCode,
      errorData.code,
      errorData.context,
    );

    // Restore additional properties
    if (errorData.details !== undefined) error.details = errorData.details;
    if (errorData.endpoint !== undefined) error.endpoint = errorData.endpoint;
    if (errorData.method !== undefined) error.method = errorData.method;
    if (errorData.type !== undefined) error.type = errorData.type;
    if (errorData.param !== undefined) error.param = errorData.param;

    return error;
  }
}

export class AuthError extends ConduitError {
  constructor(
    message = "Authentication failed",
    context?: Record<string, unknown>,
  ) {
    super(message, 401, "AUTH_ERROR", context);
  }
}

// Alias for backward compatibility
export class AuthenticationError extends AuthError {}

export class AuthorizationError extends ConduitError {
  constructor(message = "Access forbidden", context?: Record<string, unknown>) {
    super(message, 403, "AUTHORIZATION_ERROR", context);
  }
}

export class ValidationError extends ConduitError {
  public field?: string;

  constructor(
    message = "Validation failed",
    context?: Record<string, unknown>,
  ) {
    super(message, 400, "VALIDATION_ERROR", context);
    this.field = context?.field as string | undefined;
  }
}

export class NotFoundError extends ConduitError {
  constructor(
    message = "Resource not found",
    context?: Record<string, unknown>,
  ) {
    super(message, 404, "NOT_FOUND", context);
  }
}

export class ConflictError extends ConduitError {
  constructor(
    message = "Resource conflict",
    context?: Record<string, unknown>,
  ) {
    super(message, 409, "CONFLICT_ERROR", context);
  }
}

export class InsufficientBalanceError extends ConduitError {
  public balance?: number;
  public requiredAmount?: number;

  constructor(
    message = "Insufficient balance to complete request",
    context?: Record<string, unknown>,
  ) {
    super(message, 402, "INSUFFICIENT_BALANCE", context);
    this.balance = context?.balance as number | undefined;
    this.requiredAmount = context?.requiredAmount as number | undefined;
  }
}

export class RateLimitError extends ConduitError {
  public retryAfter?: number;

  /**
   * Which limit denied the request, from the X-RateLimit-Scope header.
   *
   * A caller needs this to react sensibly: "RPM" means slow down, "group:RPM" means a
   * neighbouring key in the same tenant is the problem, "concurrency" means finish something
   * before starting more, and "model:sora-2:rpm" means only that model is constrained.
   * Without it every 429 looks the same and the only available response is to back off.
   */
  public scope?: string;

  constructor(
    message = "Rate limit exceeded",
    retryAfter?: number,
    context?: Record<string, unknown>,
    scope?: string,
  ) {
    super(message, 429, "RATE_LIMIT_ERROR", { ...context, retryAfter, scope });
    this.retryAfter = retryAfter;
    this.scope = scope;
  }
}

export class ServerError extends ConduitError {
  constructor(
    message = "Internal server error",
    context?: Record<string, unknown>,
    statusCode = 500,
  ) {
    super(message, statusCode, "SERVER_ERROR", context);
  }
}

export class NetworkError extends ConduitError {
  constructor(message = "Network error", context?: Record<string, unknown>) {
    super(message, 0, "NETWORK_ERROR", context);
  }
}

export class TimeoutError extends ConduitError {
  constructor(message = "Request timeout", context?: Record<string, unknown>) {
    super(message, 408, "TIMEOUT_ERROR", context);
  }
}

export class NotImplementedError extends ConduitError {
  constructor(message: string, context?: Record<string, unknown>) {
    super(message, 501, "NOT_IMPLEMENTED", context);
  }
}

export class StreamError extends ConduitError {
  constructor(
    message = "Stream processing failed",
    context?: Record<string, unknown>,
  ) {
    super(message, 500, "STREAM_ERROR", context);
  }
}

// Type guards
export function isConduitError(error: unknown): error is ConduitError {
  return error instanceof ConduitError;
}

export function isAuthError(error: unknown): error is AuthError {
  return error instanceof AuthError || error instanceof AuthenticationError;
}

export function isAuthorizationError(
  error: unknown,
): error is AuthorizationError {
  return error instanceof AuthorizationError;
}

export function isValidationError(error: unknown): error is ValidationError {
  return error instanceof ValidationError;
}

export function isNotFoundError(error: unknown): error is NotFoundError {
  return error instanceof NotFoundError;
}

export function isConflictError(error: unknown): error is ConflictError {
  return error instanceof ConflictError;
}

export function isInsufficientBalanceError(
  error: unknown,
): error is InsufficientBalanceError {
  return (
    error instanceof InsufficientBalanceError ||
    (error instanceof ConduitError &&
      (error.statusCode === 402 || error.code === "INSUFFICIENT_BALANCE"))
  );
}

export function isRateLimitError(error: unknown): error is RateLimitError {
  return error instanceof RateLimitError;
}

export function isNetworkError(error: unknown): error is NetworkError {
  return error instanceof NetworkError;
}

export function isStreamError(error: unknown): error is StreamError {
  return error instanceof StreamError;
}

export function isTimeoutError(error: unknown): error is TimeoutError {
  return error instanceof TimeoutError;
}

export function isServerError(error: unknown): error is ConduitError {
  return (
    isConduitError(error) &&
    error.statusCode !== undefined &&
    error.statusCode >= 500
  );
}

// Helper to check if an error is serialized ConduitError
export function isSerializedConduitError(
  data: unknown,
): data is ReturnType<ConduitError["toSerializable"]> {
  return (
    typeof data === "object" &&
    data !== null &&
    "isConduitError" in data &&
    (data as { isConduitError: unknown }).isConduitError === true
  );
}

// Type guard for HTTP errors
export function isHttpError(error: unknown): error is {
  response: { status: number; data: unknown; headers: Record<string, string> };
  message: string;
  request?: unknown;
  code?: string;
} {
  return (
    typeof error === "object" &&
    error !== null &&
    "response" in error &&
    typeof (error as { response: unknown }).response === "object"
  );
}

// Type guard for network errors
export function isHttpNetworkError(error: unknown): error is {
  request: unknown;
  message: string;
  code?: string;
} {
  return (
    typeof error === "object" &&
    error !== null &&
    "request" in error &&
    !("response" in error)
  );
}

// Type guard for generic errors
export function isErrorLike(error: unknown): error is {
  message: string;
} {
  return (
    typeof error === "object" &&
    error !== null &&
    "message" in error &&
    typeof (error as { message: unknown }).message === "string"
  );
}

// Next.js-specific utilities for error serialization across server/client boundaries
export function serializeConduitError(
  error: unknown,
): Record<string, unknown> {
  if (isConduitError(error)) {
    return error.toSerializable();
  }

  if (error instanceof Error) {
    return {
      isError: true,
      name: error.name,
      message: error.message,
      stack: process.env.NODE_ENV === "development" ? error.stack : undefined,
    };
  }

  return {
    isError: true,
    message: String(error),
  };
}

export function deserializeError(data: unknown): Error {
  if (isSerializedConduitError(data)) {
    return ConduitError.fromSerializable(data);
  }

  if (typeof data === "object" && data !== null && "isError" in data) {
    const errorData = data as {
      message?: string;
      name?: string;
      stack?: string;
      isError: boolean;
    };
    const error = new Error(errorData.message || "Unknown error");
    if (errorData.name) error.name = errorData.name;
    if (errorData.stack) error.stack = errorData.stack;
    return error;
  }

  return new Error("Unknown error");
}

// Helper for Next.js error boundaries
export function getErrorMessage(error: unknown): string {
  if (isConduitError(error)) {
    return error.message;
  }

  if (isHttpError(error)) {
    const data = error.response.data;
    if (typeof data === "object" && data !== null) {
      const record = data as Record<string, unknown>;
      const nestedError = record.error;
      if (typeof record.detail === "string") return record.detail;
      if (typeof nestedError === "string") return nestedError;
      if (
        typeof nestedError === "object" &&
        nestedError !== null &&
        typeof (nestedError as Record<string, unknown>).message === "string"
      ) {
        return (nestedError as Record<string, unknown>).message as string;
      }
      if (typeof record.message === "string") return record.message;
      if (typeof record.title === "string") return record.title;
      if (typeof record.details === "string") return record.details;
    }
  }

  if (error instanceof Error) {
    return error.message;
  }

  if (typeof error === "string") {
    return error;
  }

  if (isErrorLike(error)) {
    return error.message;
  }

  return "An unexpected error occurred";
}

// Helper for Next.js error pages
export function getErrorStatusCode(error: unknown): number | undefined {
  if (isConduitError(error)) {
    return error.statusCode;
  }

  if (isHttpError(error)) {
    return error.response.status;
  }

  return undefined;
}

/**
 * Handle API errors and convert them to appropriate ConduitError types
 * This function is primarily used by the Admin SDK
 */
export function throwApiError(
  error: unknown,
  endpoint?: string,
  method?: string,
): never {
  const context: Record<string, unknown> = {
    endpoint,
    method,
  };

  if (isHttpError(error)) {
    const { status, data } = error.response;
    // Support both standard error format and ASP.NET Core ProblemDetails format
    const errorData = data as {
      error?: string | {
        message?: string;
        code?: string;
        type?: string;
        param?: string;
      };
      message?: string;
      details?: unknown;
      // ProblemDetails fields
      code?: string | number;
      title?: string;
      detail?: string;
      traceId?: string;
      errorType?: string;
      extensions?: Record<string, unknown>;
    } | null;

    // Extract message from various possible fields, preferring detail for ProblemDetails
    const nestedErrorMessage =
      typeof errorData?.error === "string"
        ? errorData.error
        : errorData?.error?.message;
    const baseMessage = [errorData?.detail, nestedErrorMessage, errorData?.message, errorData?.title]
      .find(value => typeof value === "string" && value.trim().length > 0) ?? error.message;

    // Enhanced error messages with endpoint information
    const endpointInfo =
      endpoint && method ? ` (${method.toUpperCase()} ${endpoint})` : "";
    const enhancedMessage = `${baseMessage}${endpointInfo}`;

    // Add details to context, including ProblemDetails extensions
    context.details = errorData?.details || data;
    const code = typeof errorData?.error === "object" ? errorData.error?.code : errorData?.code;
    if (code !== undefined && code !== null) context.code = code;
    const executionId = error.response.headers["function-execution-id"];
    if (executionId) context.executionId = executionId;
    if (errorData?.traceId) context.traceId = errorData.traceId;
    if (errorData?.errorType) context.errorType = errorData.errorType;
    if (errorData?.extensions) context.extensions = errorData.extensions;

    switch (status) {
      case 400:
        throw new ValidationError(enhancedMessage, context);
      case 401:
        throw new AuthError(enhancedMessage, context);
      case 402:
        throw new InsufficientBalanceError(enhancedMessage, context);
      case 403:
        throw new AuthorizationError(enhancedMessage, context);
      case 404:
        throw new NotFoundError(enhancedMessage, context);
      case 409:
        throw new ConflictError(enhancedMessage, context);
      case 429: {
        const retryAfterHeader = error.response.headers["retry-after"];
        const retryAfter =
          typeof retryAfterHeader === "string" && /^\d+$/.test(retryAfterHeader)
            ? parseInt(retryAfterHeader, 10)
            : undefined;
        const scopeHeader = error.response.headers["x-ratelimit-scope"];
        const scope = typeof scopeHeader === "string" ? scopeHeader : undefined;
        throw new RateLimitError(enhancedMessage, retryAfter, context, scope);
      }
      case 500:
      case 502:
      case 503:
      case 504:
        throw new ServerError(enhancedMessage, context, status);
      default:
        throw new ConduitError(
          enhancedMessage,
          status,
          `HTTP_${status}`,
          context,
        );
    }
  } else if (isHttpNetworkError(error)) {
    const endpointInfo =
      endpoint && method ? ` (${method.toUpperCase()} ${endpoint})` : "";
    context.code = error.code;

    if (error.code === "ECONNABORTED") {
      throw new TimeoutError(`Request timeout${endpointInfo}`, context);
    }
    throw new NetworkError(
      `Network error: No response received${endpointInfo}`,
      context,
    );
  } else if (isErrorLike(error)) {
    context.originalError = error;
    throw new ConduitError(error.message, 500, "UNKNOWN_ERROR", context);
  } else {
    context.originalError = error;
    throw new ConduitError("Unknown error", 500, "UNKNOWN_ERROR", context);
  }
}

/**
 * Create an error from an ErrorResponse format
 * This function is primarily used by the Core SDK for legacy compatibility
 */
export interface ErrorResponseFormat {
  error: {
    message: string;
    type?: string;
    code?: string;
    param?: string;
  };
}

export function createErrorFromResponse(
  response: ErrorResponseFormat,
  statusCode?: number,
): ConduitError {
  const context: Record<string, unknown> = {
    type: response.error.type,
    param: response.error.param,
  };

  return new ConduitError(
    response.error.message,
    statusCode || 500,
    response.error.code || "API_ERROR",
    context,
  );
}
