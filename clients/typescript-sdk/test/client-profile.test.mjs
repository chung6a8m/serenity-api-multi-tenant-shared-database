import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ApiClient } from '../dist/generated.js';
import { ApiProtocolError, ApiTransport } from '../dist/transport.js';
import { createClientProfile } from '../dist/client-profile.js';

test('profile separates authority, public client and stable subject', () => {
  const settings = {
    authority: 'https://api.example.test',
    clientId: 'managed-web',
    redirectUri: 'https://web.example.test/callback',
    scopes: ['warehouse.read', 'offline_access'],
  };
  const profile = createClientProfile(settings);
  const partition = profile.sessionPartition('20');
  assert.notEqual(partition, profile.sessionPartition('21'));
  assert.notEqual(partition, createClientProfile({ ...settings, clientId: 'other' }).sessionPartition('20'));
  assert.notEqual(partition, createClientProfile({ ...settings, authority: 'https://other.example.test' }).sessionPartition('20'));
  assert.throws(() => createClientProfile({ ...settings, redirectUri: 'http://web.example.test/callback' }));
  assert.throws(() => createClientProfile({ ...settings, scopes: ['warehouse.read offline_access'] }));
});


test('getMe requires host capabilities instead of deriving them from older permission arrays', async () => {
  const legacy = { Subject: '20', DisplayName: 'Synthetic', Permissions: ['Warehouse:Read'] };
  let payload = legacy;
  const api = new ApiClient(new ApiTransport('https://api.example.test', () => 'synthetic',
    async () => new Response(JSON.stringify(payload), { headers: { 'Content-Type': 'application/json' } })));
  await assert.rejects(api.getMe(), ApiProtocolError);
  payload = { ...legacy, Operations: ['GetMe', 'WarehouseList'] };
  assert.deepEqual((await api.getMe()).Operations, ['GetMe', 'WarehouseList']);
});
