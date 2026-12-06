import assert from 'node:assert/strict';
import test from 'node:test';
import { createClientProfile } from '../dist/client-profile.js';
import { ApiClient } from '../dist/tenant-generated.js';
import { normalizeTenantId, readTenantProfile, tenantPartition } from '../dist/tenant-context.js';
import { ApiTransport } from '../dist/transport.js';
import { ReauthenticationRequired } from '../dist/refresh-session.js';

const a = 'fc9019e1-2baa-497c-b143-c26fecaa5319';
const b = '20355680-7293-4f7e-8d91-509afc5db491';

test('the tenant SDK decodes revisions and rejects a profile for another tenant', async () => {
  const calls = [];
  const transport = new ApiTransport('https://localhost', () => 'test-only', async (url, options) => {
    calls.push([new URL(url).pathname, options.method]);
    return new Response(`{"Subject":"7","DisplayName":"Reader","ActiveTenantId":"${a}","TenantRevision":9007199254740993,"MembershipRevision":0,"PermissionRevision":2,"Tenants":[{"TenantId":"${a}","Name":"A"}],"Permissions":[],"Operations":["Me.Get"]}`, {
      headers: { 'Content-Type': 'application/json' },
    });
  });
  const api = new ApiClient(transport);
  assert.equal((await readTenantProfile(api, a)).TenantRevision, 9007199254740993n);
  await assert.rejects(readTenantProfile(api, b), ReauthenticationRequired);
  assert.deepEqual(calls, [['/api/v2/me', 'GET'], ['/api/v2/me', 'GET']]);
});

test('tenant partition includes issuer, client, subject and normalized tenant', () => {
  const client = createClientProfile({ authority: 'https://localhost', clientId: 'fixture',
    scopes: ['tenant.context'], redirectUri: 'https://client.example/callback' });
  assert.equal(tenantPartition(client, '7', a), tenantPartition(client, '7', a.toUpperCase()));
  assert.notEqual(tenantPartition(client, '7', a), tenantPartition(client, '7', b));
  assert.notEqual(tenantPartition(client, '7', a), tenantPartition(client, '8', a));
  assert.throws(() => normalizeTenantId('00000000-0000-0000-0000-000000000000'), TypeError);
});
