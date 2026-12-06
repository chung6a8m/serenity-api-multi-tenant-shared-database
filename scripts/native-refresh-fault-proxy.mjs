import { once } from 'node:events';
import { createServer, request } from 'node:https';
import { pipeline } from 'node:stream/promises';

// Test fixture. The only upstream and downstream bindings are IPv4 loopback.
export async function createNativeRefreshFaultProxy({ upstream, tls }) {
  const origin = new URL(upstream);
  if (origin.protocol !== 'https:' || origin.hostname !== '127.0.0.1' || !origin.port)
    throw new Error('The refresh proof requires an HTTPS loopback Kestrel endpoint.');

  const receipts = [];
  let armed;
  let authority;
  const server = createServer(tls, (incoming, downstream) => {
    forward(incoming, downstream).catch(() => {
      if (!downstream.headersSent && !downstream.destroyed)
        downstream.writeHead(502).end();
      else
        downstream.destroy();
    });
  });

  async function forward(incoming, downstream) {
    const target = new URL(incoming.url, authority);
    if (target.origin !== authority || incoming.headers.host !== new URL(authority).host) {
      downstream.writeHead(400).end();
      return;
    }

    let body;
    let receipt;
    if (incoming.method === 'POST' && target.pathname === '/connect/token') {
      const chunks = [];
      let size = 0;
      for await (const chunk of incoming) {
        size += chunk.length;
        if (size > 65_536) throw new Error('Token form exceeds the proof limit.');
        chunks.push(chunk);
      }
      body = Buffer.concat(chunks);
      const form = new URLSearchParams(body.toString('utf8'));
      if (form.get('grant_type') === 'refresh_token') {
        receipt = { clientId: form.get('client_id'), forwarded: false, upstreamStatus: null,
          downstreamStarted: false, downstreamBytes: null, drop: null, vaultEmptyAtReceipt: null };
        receipts.push(receipt);
      }
    }

    let fault;
    const socket = downstream.socket;
    const sentBefore = socket.bytesWritten;
    if (receipt && armed?.clientId === receipt.clientId) {
      fault = armed;
      armed = undefined;
      receipt.vaultEmptyAtReceipt = fault.vaultEmpty();
      if (fault.mode === 'drop-before-forward') {
        receipt.downstreamBytes = socket.bytesWritten - sentBefore;
        receipt.drop = fault.mode;
        downstream.destroy();
        return;
      }
    }

    const headers = { ...incoming.headers, connection: 'close' };
    delete headers['proxy-connection'];
    if (receipt) receipt.forwarded = true;
    const outgoing = request({
      hostname: origin.hostname, port: origin.port, servername: 'localhost', ca: tls.cert,
      agent: false, path: target.pathname + target.search, method: incoming.method, headers,
    });
    downstream.once('close', () => outgoing.destroy());
    const response = once(outgoing, 'response');
    const sending = body ? Promise.resolve(outgoing.end(body)) : pipeline(incoming, outgoing);
    const [[upstreamResponse]] = await Promise.all([response, sending]);
    if (receipt) receipt.upstreamStatus = upstreamResponse.statusCode;
    if (fault?.mode === 'drop-after-200' && upstreamResponse.statusCode === 200) {
      for await (const _chunk of upstreamResponse) { /* Consume without retaining the token response. */ }
      if (!upstreamResponse.complete) throw new Error('Kestrel response ended early.');
      receipt.downstreamBytes = socket.bytesWritten - sentBefore;
      receipt.drop = fault.mode;
      downstream.destroy();
      return;
    }
    if (receipt) receipt.downstreamStarted = true;
    downstream.writeHead(upstreamResponse.statusCode, upstreamResponse.headers);
    await pipeline(upstreamResponse, downstream);
  }

  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  authority = 'https://localhost:' + server.address().port;
  return {
    authority,
    mark: () => receipts.length,
    since: mark => receipts.slice(mark).map(receipt => ({ ...receipt })),
    arm(clientId, mode, vaultEmpty) {
      if (armed || !['drop-before-forward', 'drop-after-200'].includes(mode))
        throw new Error('Invalid one-shot refresh fault.');
      armed = { clientId, mode, vaultEmpty };
    },
    disarm() { armed = undefined; },
    async close() {
      const closed = once(server, 'close');
      server.close();
      server.closeAllConnections();
      await closed;
    },
  };
}
