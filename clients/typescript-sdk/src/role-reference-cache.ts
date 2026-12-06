import type { ApiClient, AdminRoleLookupItem, AdminRoleReferenceResponse } from './generated.js';
import { ApiError, ApiProtocolError } from './transport.js';

type RoleCatalog = readonly Readonly<AdminRoleLookupItem>[];
type ReferenceClient = Pick<ApiClient, 'adminRoleReference'>;

interface Snapshot {
  revision: string;
  rows: RoleCatalog;
  loadedAt: number;
}

/** Opt-in memory cache for one authenticated context. Call setClient on identity/client changes or logout. */
export class RoleReferenceCache {
  #client: ReferenceClient | undefined;
  #epoch = 0;
  #snapshot: Snapshot | undefined;
  #pending: { controller: AbortController; result: Promise<RoleCatalog> } | undefined;

  constructor(client: ReferenceClient, private readonly now = () => performance.now()) {
    this.#client = client;
  }

  setClient(client: ReferenceClient | undefined): void {
    this.#client = client;
    this.invalidate();
  }

  invalidate(): void {
    this.#epoch++;
    this.#snapshot = undefined;
    const pending = this.#pending;
    this.#pending = undefined;
    pending?.controller.abort();
  }

  get(): Promise<RoleCatalog> {
    const client = this.#client;
    if (!client) return Promise.reject(new ApiProtocolError('No authenticated role reference client'));
    const snapshot = this.#snapshot;
    if (snapshot && this.now() - snapshot.loadedAt < 30_000) return Promise.resolve(snapshot.rows);
    if (this.#pending) return this.#pending.result;

    const epoch = this.#epoch;
    const controller = new AbortController();
    const ensureCurrent = () => controller.signal.throwIfAborted();
    const result = Promise.resolve().then(async () => {
      try {
        ensureCurrent();
        let response = await client.adminRoleReference(snapshot ? { KnownRevision: snapshot.revision } : {}, controller.signal);
        ensureCurrent();
        validate(response);
        if (response.Unchanged && !snapshot) {
          response = await client.adminRoleReference({ KnownRevision: null }, controller.signal);
          ensureCurrent();
          validate(response);
          if (response.Unchanged) throw new ApiProtocolError('Role reference did not return a full catalog');
        }

        if (response.Unchanged && response.Revision !== snapshot?.revision)
          throw new ApiProtocolError('Role reference returned a mismatched revision');
        const rows = response.Unchanged && snapshot
          ? snapshot.rows
          : Object.freeze(response.Entities.map(({ RoleId, RoleName }) => Object.freeze({ RoleId, RoleName })));
        this.#snapshot = { revision: response.Revision, rows, loadedAt: this.now() };
        return rows;
      } catch (error) {
        ensureCurrent();
        if (error instanceof ApiError && (error.status === 401 || error.status === 403)) this.invalidate();
        throw error;
      } finally {
        if (epoch === this.#epoch) this.#pending = undefined;
      }
    });
    this.#pending = { controller, result };
    return result;
  }
}

function validate(response: AdminRoleReferenceResponse): void {
  if (!response || typeof response.Unchanged !== 'boolean' ||
      typeof response.Revision !== 'string' || !response.Revision ||
      response.Revision.length > 128 || /[^!-~]/.test(response.Revision) ||
      !Array.isArray(response.Entities) || response.Entities.length > 500 ||
      (response.Unchanged && response.Entities.length !== 0) || response.Entities.some(row =>
        !row || !Number.isInteger(row.RoleId) || row.RoleId < 1 || row.RoleId > 2147483647 ||
        typeof row.RoleName !== 'string' || row.RoleName.length > 100)) {
    throw new ApiProtocolError('Invalid role reference response');
  }
}
