import { once } from 'node:events';
import { createServer } from 'node:https';
import { request } from 'node:http';
import { pipeline } from 'node:stream/promises';

const loopback = '127.0.0.1';
const proxySource = '127.0.0.2';
const knownSources = new Set([loopback, '127.0.0.3', '127.0.0.4']);
const hopHeaders = new Set(['connection', 'keep-alive', 'proxy-authenticate', 'proxy-authorization',
  'proxy-connection', 'te', 'trailer', 'transfer-encoding', 'upgrade']);

function endToEnd(headers) {
  const nominated = new Set((headers.connection ?? '').toLowerCase().split(',').map(field => field.trim()));
  return Object.fromEntries(Object.entries(headers).filter(([key]) =>
    !hopHeaders.has(key) && !nominated.has(key) && key !== 'forwarded' &&
    !key.startsWith('x-forwarded-') && !key.startsWith('x-original-')));
}

let server;
let upstream;
let authority;
const logins = [];
let forwarded = 0;

async function forward(incoming, response) {
  const address = incoming.socket.remoteAddress;
  const target = new URL(incoming.url, authority);
  const publicHost = new URL(authority).host;
  if (!knownSources.has(address) || incoming.headers.host !== publicHost || target.origin !== authority) {
    response.writeHead(400).end();
    return;
  }
  if (!upstream) {
    response.writeHead(503).end();
    return;
  }

  const headers = { ...endToEnd(incoming.headers), host: upstream.host, 'x-forwarded-for': address,
    'x-forwarded-proto': 'https', 'x-forwarded-host': publicHost };
  const outgoing = request({ host: upstream.hostname, port: upstream.port, localAddress: proxySource,
    path: target.pathname + target.search, method: incoming.method, headers, agent: false });
  outgoing.setTimeout(10_000, () => outgoing.destroy());
  response.once('close', () => outgoing.destroy());
  const result = once(outgoing, 'response');
  forwarded++;
  const [[received]] = await Promise.all([result, pipeline(incoming, outgoing)]);
  if (incoming.method === 'POST' && target.pathname === '/Account/Login')
    logins.push({ address, status: received.statusCode });
  response.writeHead(received.statusCode, endToEnd(received.headers));
  await pipeline(received, response);
}

process.on('message', async ({ requestId, action, value }) => {
  try {
    let result;
    switch (action) {
      case 'start':
        server = createServer({ key: value.key, cert: value.cert }, (incoming, response) => {
          forward(incoming, response).catch(() => {
            if (!response.headersSent && !response.destroyed) response.writeHead(502).end();
            else response.destroy();
          });
        });
        server.listen(0, loopback);
        await once(server, 'listening');
        authority = 'https://localhost:' + server.address().port;
        result = authority;
        break;
      case 'connect':
        upstream = new URL(value);
        if (upstream.protocol !== 'http:' || upstream.hostname !== loopback || !upstream.port)
          throw new Error('Upstream must be an HTTP loopback fixture.');
        break;
      case 'snapshot':
        result = { forwarded, logins };
        break;
      case 'close': {
        const closed = once(server, 'close');
        server.close();
        server.closeAllConnections();
        await closed;
        process.send({ requestId });
        process.disconnect();
        return;
      }
      default:
        throw new Error('Unknown proxy fixture action.');
    }
    process.send({ requestId, result });
  } catch {
    process.send({ requestId, failed: true });
  }
});
