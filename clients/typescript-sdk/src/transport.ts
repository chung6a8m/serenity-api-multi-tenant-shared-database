export type AccessTokenProvider = (signal?: AbortSignal) => Promise<string> | string;

export type NumberEncodings = Readonly<Record<string, 'int64' | 'decimal'>>;

export interface ServiceError {
  Code?: string;
  Message?: string;
  Arguments?: string;
  ErrorId?: string;
}

export class ApiError extends Error {
  readonly name = 'ApiError';

  constructor(
    readonly status: number,
    readonly serviceError: ServiceError | undefined,
    readonly wwwAuthenticate: string | null,
    readonly retryAfter: string | null,
  ) {
    super(`API request failed with status ${status}`);
  }
}

export class ApiProtocolError extends Error {
  readonly name = 'ApiProtocolError';
}

export function requireStringArrayFields<T>(value: T, fields: readonly (keyof T)[]): T {
  if (value == null || !fields.every(field => {
    const items = value[field];
    return Array.isArray(items) && items.every(item => typeof item === 'string');
  })) {
    throw new ApiProtocolError('API response lacks a required string array');
  }
  return value;
}

/** Exact text of a JSON decimal token. Supply a string to avoid a JavaScript Number conversion. */
export class DecimalNumber {
  readonly #text: string;

  constructor(text: string) {
    if (!/^-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?$/.test(text)) {
      throw new TypeError('Expected a JSON number');
    }
    this.#text = text;
  }

  get text(): string {
    return this.#text;
  }

  toJSON(): unknown {
    return rawNumber(this.#text);
  }
}

export class ApiTransport {
  private readonly baseUrl: URL;

  constructor(
    baseUrl: string | URL,
    private readonly accessToken: AccessTokenProvider,
    private readonly fetcher: typeof fetch = globalThis.fetch.bind(globalThis),
  ) {
    this.baseUrl = new URL(baseUrl);
    if (this.baseUrl.protocol !== 'https:' || this.baseUrl.username || this.baseUrl.password) {
      throw new TypeError('Expected an HTTPS API base URL without embedded credentials');
    }
  }

  async send<T>(
    method: string,
    path: string,
    body?: unknown,
    signal?: AbortSignal,
    numberEncodings?: NumberEncodings,
  ): Promise<T> {
    if (!path.startsWith('/') || path.startsWith('//') || path.includes('\\') || path.includes('#')) {
      throw new TypeError('Expected an origin-relative API path');
    }
    const url = new URL(path, this.baseUrl);
    if (url.origin !== this.baseUrl.origin) throw new TypeError('Expected an origin-relative API path');
    signal?.throwIfAborted();

    const token = await this.accessToken(signal);
    signal?.throwIfAborted();
    const headers = new Headers({ Accept: 'application/json', Authorization: `Bearer ${token}` });
    const payload = body === undefined ? undefined : writeWireJson(body);
    if (payload !== undefined) headers.set('Content-Type', 'application/json');

    const response = await this.fetcher(url, {
      method, headers, body: payload, signal, credentials: 'omit', redirect: 'error', cache: 'no-store',
    });
    const mediaType = response.headers.get('content-type')?.split(';', 1)[0].trim().toLowerCase();
    const isJson = mediaType === 'application/json' ||
      (mediaType?.startsWith('application/') && mediaType.endsWith('+json'));
    let value: unknown;
    if (isJson) {
      const text = await response.text();
      try {
        value = readWireJson(text, response.ok ? numberEncodings : undefined);
      } catch (error) {
        if (response.ok) throw new ApiProtocolError('API response contains invalid JSON');
        if (!(error instanceof SyntaxError)) throw error;
      }
    } else {
      await response.body?.cancel().catch(() => undefined);
    }

    if (!response.ok) {
      throw new ApiError(response.status, serviceError(value), response.headers.get('WWW-Authenticate'),
        response.headers.get('Retry-After'));
    }
    if (value === undefined || value === null) {
      throw new ApiProtocolError('API response is missing a JSON payload');
    }
    return value as T;
  }
}

export function readWireJson<T>(text: string, encodings?: NumberEncodings): T {
  if (encodings === undefined) return JSON.parse(text) as T;
  return JSON.parse(text, (key: string, value: unknown, context?: { source?: string }) => {
    if (typeof value !== 'number' || !Object.hasOwn(encodings, key)) return value;
    if (context?.source === undefined) throw new TypeError('Lossless JSON number parsing is unavailable');
    return encodings[key] === 'int64' ? BigInt(context.source) : new DecimalNumber(context.source);
  }) as T;
}

export function writeWireJson(value: unknown): string {
  const text = JSON.stringify(value, (_, part) => typeof part === 'bigint' ? rawNumber(part.toString()) : part);
  if (text === undefined) throw new TypeError('Expected a JSON payload');
  return text;
}

function rawNumber(text: string): unknown {
  // JSON.rawJSON and the parse reviver source are available on the pinned runtime.
  return (JSON as typeof JSON & { rawJSON(text: string): unknown }).rawJSON(text);
}

function serviceError(value: unknown): ServiceError | undefined {
  if (typeof value !== 'object' || value === null || !('Error' in value) ||
    typeof value.Error !== 'object' || value.Error === null || Array.isArray(value.Error)) {
    return undefined;
  }
  const error: Record<string, unknown> = value.Error as Record<string, unknown>;
  return {
    ...(typeof error.Code === 'string' && { Code: error.Code }),
    ...(typeof error.Message === 'string' && { Message: error.Message }),
    ...(typeof error.Arguments === 'string' && { Arguments: error.Arguments }),
    ...(typeof error.ErrorId === 'string' && { ErrorId: error.ErrorId }),
  };
}
