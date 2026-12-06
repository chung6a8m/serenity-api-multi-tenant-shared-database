import { readFile } from 'node:fs/promises';
import { createServer as createHttpServer } from 'node:http';
import { createServer as createHttpsServer } from 'node:https';

let authority;
try {
  const url = new URL(process.env.SAPI_PROBE_AUTHORITY);
  if (url.protocol !== 'https:' || url.pathname !== '/' || url.username || url.password || url.search || url.hash) {
    throw new Error();
  }
  authority = url.origin;
} catch {
  console.error('SAPI_PROBE_AUTHORITY must be an HTTPS origin with a trusted certificate.');
  process.exit(2);
}

const clientId = process.env.SAPI_PROBE_CLIENT_ID;
const configuredRedirect = process.env.SAPI_PROBE_REDIRECT_URI;
const configuredScopes = process.env.SAPI_PROBE_SCOPES;
const managed = [clientId, configuredRedirect, configuredScopes].some(value => value !== undefined);
const tenantProof = !managed && process.env.SAPI_PROBE_TENANT_MODE === '1';
let redirect;
let tls;
try {
  redirect = new URL(managed ? configuredRedirect : 'http://127.0.0.1:4173/callback');
  if (managed) {
    if (!/^[A-Za-z0-9._~-]{1,100}$/.test(clientId ?? '') || !configuredScopes?.trim() ||
        redirect.protocol !== 'https:' || redirect.hostname !== '127.0.0.1' || !redirect.port ||
        redirect.username || redirect.password || redirect.search || redirect.hash) throw new Error();
    tls = {
      cert: await readFile(process.env.SAPI_PROBE_TLS_CERT),
      key: await readFile(process.env.SAPI_PROBE_TLS_KEY),
    };
  }
} catch {
  console.error('Managed web probe requires a public client ID, scopes, an HTTPS IPv4 loopback callback with a configured port, and TLS files.');
  process.exit(2);
}
const origin = redirect.origin;
const settings = { authority, clientId: clientId ?? (tenantProof ? 'mtsd-tenant-web' : 'sapi-web-probe'), redirectUri: redirect.href,
  scopes: configuredScopes?.trim().split(/ +/) ?? (tenantProof ? ['tenant.context', 'offline_access'] : ['warehouse.read', 'warehouse.write', 'offline_access']),
  developmentLoopback: !managed, tenantProof };
const files = new Map([
  ['/', ['index.html', 'text/html; charset=utf-8']],
  [redirect.pathname, ['index.html', 'text/html; charset=utf-8']],
  ['/probe.js', ['dist/web-probe/src/probe.js', 'text/javascript']],
  ['/warehouse.js', ['dist/web-probe/src/warehouse.js', 'text/javascript']],
  ['/warehouse-draft.js', ['dist/web-probe/src/warehouse-draft.js', 'text/javascript']],
  ['/typescript-sdk/src/client-profile.js', ['dist/typescript-sdk/src/client-profile.js', 'text/javascript']],
  ['/typescript-sdk/src/generated.js', ['dist/typescript-sdk/src/generated.js', 'text/javascript']],
  ['/typescript-sdk/src/tenant-generated.js', ['dist/typescript-sdk/src/tenant-generated.js', 'text/javascript']],
  ['/typescript-sdk/src/tenant-context.js', ['dist/typescript-sdk/src/tenant-context.js', 'text/javascript']],
  ['/typescript-sdk/src/refresh-session.js', ['dist/typescript-sdk/src/refresh-session.js', 'text/javascript']],
  ['/typescript-sdk/src/transport.js', ['dist/typescript-sdk/src/transport.js', 'text/javascript']],
  ['/oauth4webapi.js', ['node_modules/oauth4webapi/build/index.js', 'text/javascript']],
]);

async function respond(request, response) {
  response.setHeader('Cache-Control', 'no-store');
  response.setHeader('Referrer-Policy', 'no-referrer');
  response.setHeader('X-Content-Type-Options', 'nosniff');
  if (request.method !== 'GET' || request.headers.host !== redirect.host) {
    response.writeHead(404).end();
    return;
  }

  const path = request.url.split('?')[0];
  if (path === '/config.json') {
    response.writeHead(200, { 'Content-Type': 'application/json' }).end(JSON.stringify(settings));
    return;
  }

  const file = files.get(path);
  if (!file) {
    response.writeHead(404).end();
    return;
  }

  try {
    const data = await readFile(new URL(file[0], import.meta.url));
    response.writeHead(200, { 'Content-Type': file[1] }).end(data);
  } catch {
    response.writeHead(500).end('Build the web probe with npm run build before starting it.');
  }
}

const server = tls ? createHttpsServer(tls, respond) : createHttpServer(respond);
server.on('error', () => {
  console.error('Could not listen on the registered loopback origin.');
  process.exitCode = 1;
});
server.listen(Number(redirect.port), '127.0.0.1', () => console.log(`Web probe ready at ${origin}`));
