import { spawnSync } from 'node:child_process';
import { X509Certificate } from 'node:crypto';
import { Agent, request } from 'node:https';
import { getCACertificates } from 'node:tls';

export function createProofAgent(authority) {
  const systemTrust = getCACertificates('system');
  if (new URL(authority).hostname === 'localhost') {
    // The Windows certificate store may contain multiple localhost certificates.
    const check = spawnSync('dotnet', ['dev-certs', 'https', '--check', '--trust'], {
      encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'], timeout: 10_000, windowsHide: true,
    });
    const thumbprint = check.stdout?.match(/\b[0-9a-f]{40}\b/i)?.[0].toUpperCase();
    const certificate = check.status === 0 && thumbprint && systemTrust.find(pem =>
      new X509Certificate(pem).fingerprint.replaceAll(':', '') === thumbprint);
    if (certificate) return new Agent({ ca: certificate });
  }
  return new Agent({ ca: [...systemTrust, ...getCACertificates('default')] });
}

export async function forwardProofPost(agent, authority, original) {
  const url = new URL(original.url());
  if (url.origin !== new URL(authority).origin || original.method() !== 'POST') {
    throw new Error('Expected a POST to the proof authority.');
  }
  const data = original.postDataBuffer();
  const originalHeaders = original.headers();
  return new Promise((resolve, reject) => {
    const outgoing = request(url, {
      agent,
      method: 'POST',
      headers: {
        accept: 'application/json', 'content-type': originalHeaders['content-type'],
        'content-length': data.length, origin: 'http://127.0.0.1:4173',
        ...(originalHeaders.authorization && { authorization: originalHeaders.authorization }),
      },
      signal: AbortSignal.timeout(10_000),
    }, async upstream => {
      try {
        const chunks = [];
        for await (const chunk of upstream) chunks.push(chunk);
        const headers = {};
        for (const name of ['content-type', 'cache-control', 'pragma', 'access-control-allow-origin']) {
          if (upstream.headers[name]) headers[name] = upstream.headers[name];
        }
        resolve({ status: upstream.statusCode, headers, body: Buffer.concat(chunks) });
      } catch (error) {
        reject(error);
      }
    });
    outgoing.once('error', reject);
    outgoing.end(data);
  });
}
