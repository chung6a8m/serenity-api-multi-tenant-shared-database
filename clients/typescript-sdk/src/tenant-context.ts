import type { ClientProfile } from './client-profile.js';
import { ReauthenticationRequired } from './refresh-session.js';
import type { ApiClient, TenantMeResponse } from './tenant-generated.js';

export function normalizeTenantId(value: string): string {
  const id = value.toLowerCase();
  if (!/^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/.test(id) || id === '00000000-0000-0000-0000-000000000000') {
    throw new TypeError('A valid tenant ID is required.');
  }
  return id;
}

export async function readTenantProfile(api: Pick<ApiClient, 'getMe'>, tenantId: string, signal?: AbortSignal): Promise<TenantMeResponse> {
  const expected = normalizeTenantId(tenantId);
  const profile = await api.getMe(signal);
  if (typeof profile.ActiveTenantId !== 'string' || profile.ActiveTenantId.toLowerCase() !== expected ||
      !Array.isArray(profile.Tenants) || !profile.Tenants.some(tenant => tenant?.TenantId?.toLowerCase() === expected)) {
    throw new ReauthenticationRequired();
  }
  return profile;
}

export function tenantPartition(profile: ClientProfile, subject: string, tenantId: string): string {
  return JSON.stringify([profile.sessionPartition(subject), normalizeTenantId(tenantId)]);
}
