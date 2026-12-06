export interface ClientProfileSettings {
  authority: string;
  clientId: string;
  scopes: readonly string[];
  redirectUri: string;
}

export interface ClientProfile extends ClientProfileSettings {
  sessionPartition(subject: string): string;
}

export function createClientProfile(settings: ClientProfileSettings, developmentLoopback = false): ClientProfile {
  const authority = new URL(settings.authority);
  const redirect = new URL(settings.redirectUri);
  if (authority.protocol !== 'https:' || authority.pathname !== '/' ||
      authority.username || authority.password || authority.search || authority.hash) {
    throw new TypeError('The authority must be an HTTPS origin.');
  }
  const loopback = developmentLoopback && redirect.protocol === 'http:' &&
    (redirect.hostname === '127.0.0.1' || redirect.hostname === '[::1]') && !!redirect.port;
  if ((!loopback && redirect.protocol !== 'https:') || redirect.username || redirect.password || redirect.hash ||
      /[\\*#@]/.test(settings.redirectUri)) {
    throw new TypeError('Invalid client redirect URI.');
  }
  const { clientId } = settings;
  if (!/^[A-Za-z0-9._~-]{1,100}$/.test(clientId)) throw new TypeError('Invalid public client identifier.');
  const scopes = Object.freeze([...new Set(settings.scopes)].sort());
  if (!scopes.length || scopes.some(scope => !/^[\x21\x23-\x5b\x5d-\x7e]+$/.test(scope))) {
    throw new TypeError('Invalid OAuth scope list.');
  }
  return Object.freeze({
    authority: authority.origin,
    clientId,
    scopes,
    redirectUri: redirect.href,
    sessionPartition(subject: string) {
      if (typeof subject !== 'string' || !subject.trim()) throw new TypeError('A stable subject is required.');
      return JSON.stringify([authority.origin, clientId, subject]);
    },
  });
}
