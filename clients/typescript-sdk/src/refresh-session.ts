export interface TokenSet {
  accessToken: string;
  refreshToken: string;
  expiresInSeconds: number;
}

export class ReauthenticationRequired extends Error {
  readonly name = 'ReauthenticationRequired';

  constructor() {
    super('Authorization is required');
  }
}

interface ReceivedTokens extends TokenSet {
  receivedAt: number;
}

/** One in-memory coordinator per token family. The OAuth delegate owns its request timeout. */
export class RefreshSession {
  private tokens: ReceivedTokens | undefined;
  private pending?: Promise<string>;

  constructor(
    initial: TokenSet,
    private readonly refresh: (previousRefreshToken: string) => Promise<TokenSet>,
  ) {
    this.tokens = receive(initial);
  }

  readonly getAccessToken = (signal?: AbortSignal): Promise<string> => this.access(false, signal);
  readonly refreshAccessToken = (signal?: AbortSignal): Promise<string> => this.access(true, signal);

  clear(): void {
    this.tokens = undefined;
  }

  private async access(forceRefresh: boolean, signal?: AbortSignal): Promise<string> {
    signal?.throwIfAborted();
    const tokens = this.tokens;
    if (!tokens) throw new ReauthenticationRequired();
    if (!this.pending) {
      const remaining = tokens.expiresInSeconds * 1000 - (performance.now() - tokens.receivedAt);
      if (!forceRefresh && remaining > 30_000) return tokens.accessToken;
      this.pending = Promise.resolve().then(() => this.rotate(tokens.refreshToken)).finally(() => {
        this.pending = undefined;
      });
    }
    return waitForRefresh(this.pending, signal);
  }

  private async rotate(previousRefreshToken: string): Promise<string> {
    try {
      if (!this.tokens) throw new ReauthenticationRequired();
      const replacement = receive(await this.refresh(previousRefreshToken));
      if (!this.tokens || replacement.refreshToken === previousRefreshToken) throw new ReauthenticationRequired();
      this.tokens = replacement;
      return replacement.accessToken;
    } catch {
      // The authority may have committed rotation even when the caller gets an error.
      this.clear();
      throw new ReauthenticationRequired();
    }
  }
}

function receive(tokens: TokenSet): ReceivedTokens {
  if (!tokens.accessToken.trim() || !tokens.refreshToken.trim() ||
    !Number.isFinite(tokens.expiresInSeconds) || tokens.expiresInSeconds <= 0) {
    throw new ReauthenticationRequired();
  }
  return { ...tokens, receivedAt: performance.now() };
}

function waitForRefresh(pending: Promise<string>, signal?: AbortSignal): Promise<string> {
  if (signal === undefined) return pending;
  const { promise, resolve, reject } = Promise.withResolvers<string>();
  const cancel = () => reject(signal.reason);
  signal.addEventListener('abort', cancel, { once: true });
  pending.then(resolve, reject);
  return promise.finally(() => signal.removeEventListener('abort', cancel));
}
