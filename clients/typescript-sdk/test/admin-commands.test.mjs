import assert from 'node:assert/strict';
import { test } from 'node:test';
import { ApiClient } from '../dist/generated.js';
import { ApiTransport } from '../dist/transport.js';

test('Permission Tree sends an empty object and reads three levels of nodes', async () => {
  const leaf = { Key: 'A:B:Read', Title: 'Read', IsGroup: false, CanGrant: true, Implies: ['A:B:View'], Children: [] };
  const group = (key, children) => ({
    Key: key, Title: key, IsGroup: true, CanGrant: false, Implies: [], Children: children
  });
  const api = new ApiClient(new ApiTransport('https://api.example.test', () => 'synthetic', async (url, options) => {
    assert.equal(url.pathname, '/api/v1/Administration/Permission/Tree');
    assert.equal(options.method, 'POST');
    assert.deepEqual(JSON.parse(options.body), {});
    return Response.json({ Roots: [group('A:', [group('A:B:', [leaf])])] });
  }));
  const tree = await api.adminPermissionTree({});
  assert.deepEqual(tree.Roots[0].Children[0].Children[0], leaf);
});

test('SetPassword sends once when the response is lost', async () => {
  const marker = 'synthetic-diagnostics-marker';
  const version = 'e5ccd120-f7ca-4af0-8d21-d4adf5b8a322';
  let sends = 0;
  const api = new ApiClient(new ApiTransport('https://api.example.test', () => 'synthetic', async (url, options) => {
    sends++;
    assert.equal(url.pathname, '/api/v1/Administration/User/SetPassword');
    assert.equal(options.method, 'POST');
    assert.deepEqual(JSON.parse(options.body), { UserId: 20, Version: version, NewPassword: marker });
    throw new TypeError('connection closed');
  }));
  await assert.rejects(api.adminUserSetPassword({ UserId: 20, Version: version, NewPassword: marker }),
    error => error.message === 'connection closed' && !error.message.includes(marker));
  assert.equal(sends, 1);
});
