import { ApiClient } from 'serenity-api-sdk/generated';
import { createClientProfile } from 'serenity-api-sdk/client-profile';
import { RoleReferenceCache } from 'serenity-api-sdk/role-reference-cache';
import { ApiError, ApiTransport } from 'serenity-api-sdk/transport';

declare const process: {
  env: Record<string, string | undefined>;
  stdin: AsyncIterable<Uint8Array>;
  stdout: { write(value: string): void };
  stderr: { write(value: string): void };
  exitCode: number;
};

class LostAcknowledgement extends Error {}
let stage = 'read managed profile';
let dropPath: string | undefined;
let sends = 0;

function requireResult(value: unknown): asserts value {
  if (!value) throw new Error('Unexpected result');
}

function setting(name: string): string {
  const value = process.env[name];
  requireResult(value);
  return value;
}

async function receiveBearer() {
  const decoder = new TextDecoder();
  let text = '';
  for await (const chunk of process.stdin) {
    text += decoder.decode(chunk, { stream: true });
    const line = text.indexOf('\n');
    if (line >= 0) return text.slice(0, line).trim();
  }
  throw new Error('Bearer input was closed.');
}

async function lost(path: string, command: () => Promise<unknown>) {
  const before = sends;
  dropPath = path;
  try {
    await command();
    throw new Error('Expected the committed acknowledgement to be lost.');
  } catch (error) {
    requireResult(error instanceof LostAcknowledgement && sends === before + 1);
  } finally {
    dropPath = undefined;
  }
}

async function denied(status: number, command: () => Promise<unknown>) {
  try {
    await command();
    throw new Error('Expected a denied operation.');
  } catch (error) {
    requireResult(error instanceof ApiError && error.status === status);
  }
}

async function run() {
  const profile = createClientProfile({
    authority: setting('SAPI_CONSUMER_AUTHORITY'), clientId: 'admin-reader',
    scopes: ['administration.read', 'administration.write'], redirectUri: 'https://localhost/callback',
  });
  const username = setting('SAPI_CONSUMER_USERNAME');
  const password = setting('SAPI_CONSUMER_PASSWORD');
  const admin = new ApiClient(new ApiTransport(profile.authority, () => setting('SAPI_CONSUMER_ADMIN_BEARER'),
    async (url, options) => {
      sends++;
      const response = await fetch(url, options);
      if (dropPath === new URL(String(url)).pathname && response.ok) {
        await response.body?.cancel();
        throw new LostAcknowledgement();
      }
      return response;
    }));
  requireResult((await admin.getMe()).Operations.includes('AdminUserCreate'));

  stage = 'create user and update with lost acknowledgement';
  const user = await admin.adminUserCreate({ Username: username, DisplayName: 'Packaged TS reader', InitialPassword: password });
  await lost('/api/v1/Administration/User/Update', () =>
    admin.adminUserUpdate({ ...user, Entity: { DisplayName: 'Updated TS reader', Email: null } }));
  const currentUser = (await admin.adminUserRetrieve({ UserId: user.UserId })).Entity;
  requireResult(currentUser.DisplayName === 'Updated TS reader' && currentUser.Email === null);
  await denied(409, () => admin.adminUserUpdate({ ...user, Entity: { DisplayName: 'Stale editor' } }));

  stage = 'role and membership setup';
  const role = await admin.adminRoleCreate({ RoleName: username });
  const renamed = await admin.adminRoleUpdate({ ...role, Entity: { RoleName: username + '-renamed' } });
  const grant = await admin.adminRolePermissionUpdate({ ...renamed, PermissionKeys: ['Warehouse:Read'] });
  await lost('/api/v1/Administration/UserRole/Update', () =>
    admin.adminUserRoleUpdate({ UserId: user.UserId, Version: currentUser.Version, RoleIds: [role.RoleId] }));
  const roles = await admin.adminUserRoleList({ UserId: user.UserId });
  requireResult(roles.RoleIds.length === 1 && roles.RoleIds[0] === role.RoleId);

  stage = 'typed role lookup';
  const roleLookup = await admin.adminRoleLookup({ Search: ' ' + username + '-renamed ', Take: 1 });
  requireResult(roleLookup.Entities.length === 1 && roleLookup.Entities[0].RoleId === role.RoleId &&
    roleLookup.Entities[0].RoleName === username + '-renamed' && roleLookup.Skip === 0 &&
    roleLookup.Take === 1 && !roleLookup.More);
  await denied(400, () => admin.adminRoleLookup({ Skip: 2147483647 }));

  stage = 'role reference revalidation';
  requireResult((await admin.getMe()).Operations.includes('AdminRoleReference'));
  const reference = await admin.adminRoleReference({});
  requireResult(!reference.Unchanged && reference.Entities.some(row =>
    row.RoleId === role.RoleId && row.RoleName === username + '-renamed'));
  const matching = await admin.adminRoleReference({ KnownRevision: reference.Revision });
  requireResult(matching.Unchanged && matching.Revision === reference.Revision && matching.Entities.length === 0);
  const referenceCache = new RoleReferenceCache(admin);
  requireResult((await referenceCache.get()).some(row => row.RoleId === role.RoleId));

  stage = 'permission catalog and role association';
  const catalog = await admin.adminPermissionTree({});
  const warehouse = catalog.Roots.find(node => node.Key === 'Warehouse:');
  requireResult(warehouse?.IsGroup && !warehouse.CanGrant && warehouse.Children.some(node =>
    node.Key === 'Warehouse:Read' && !node.IsGroup && node.Children.length === 0));
  const rolePermissions = await admin.adminRolePermissionList({ RoleId: role.RoleId });
  requireResult(rolePermissions.Version === grant.Version && rolePermissions.PermissionKeys.length === 1 &&
    rolePermissions.PermissionKeys[0] === 'Warehouse:Read');

  stage = 'reader authorization';
  process.stdout.write('TARGET ' + user.UserId + '\n');
  const bearer = await receiveBearer();
  const target = new ApiClient(new ApiTransport(profile.authority, () => bearer));
  requireResult((await target.getMe()).Operations.includes('WarehouseList'));
  await target.warehouseList({ Take: 1 });
  const warehouseLookup = await target.warehouseLookup({ Take: 1 });
  requireResult(warehouseLookup.Take === 1 && typeof warehouseLookup.Entities[0]?.WarehouseId === 'string');
  await denied(403, () => target.adminRoleLookup({}));
  await denied(403, () => target.adminRoleReference({ KnownRevision: reference.Revision }));
  await denied(403, () => target.adminPermissionTree({}));
  await denied(403, () => target.adminUserList({}));
  const overrides = await admin.adminUserPermissionList({ UserId: user.UserId });

  stage = 'same-token deny and inherit';
  const changed = await admin.adminUserPermissionUpdate({ ...overrides,
    Permissions: [{ PermissionKey: 'Warehouse:Read', Granted: false }] });
  requireResult(!(await target.getMe()).Operations.includes('WarehouseList'));
  await denied(403, () => target.warehouseList({}));
  await admin.adminUserPermissionUpdate({ ...changed, Permissions: [] });
  requireResult((await target.getMe()).Operations.includes('WarehouseList'));

  stage = 'revoke and password change with lost acknowledgement';
  await target.revokeAllSessions({});
  await denied(401, () => target.getMe());
  const beforePassword = (await admin.adminUserRetrieve({ UserId: user.UserId })).Entity;
  await lost('/api/v1/Administration/User/SetPassword', () =>
    admin.adminUserSetPassword({ UserId: user.UserId, Version: beforePassword.Version,
      NewPassword: password + '-new' }));

  stage = 'delete synthetic role and user';
  const beforeRemoval = await admin.adminUserRoleList({ UserId: user.UserId });
  const removed = await admin.adminUserRoleUpdate({ UserId: user.UserId, Version: beforeRemoval.Version, RoleIds: [] });
  await admin.adminRoleDelete(grant);
  await admin.adminUserDelete(removed);
  process.stdout.write('PASS\n');
}

try {
  await run();
} catch (error) {
  const cause = error instanceof Error && error.cause as { code?: string } | undefined;
  const code = error instanceof ApiError ? ' HTTP ' + error.status :
    cause && /^[A-Z0-9_]{1,40}$/.test(cause.code ?? '') ? ' transport ' + cause.code : '';
  process.stderr.write('TypeScript consumer failed at ' + stage + code + '\n');
  process.exitCode = 1;
}
