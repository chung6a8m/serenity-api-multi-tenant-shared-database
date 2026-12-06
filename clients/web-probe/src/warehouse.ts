import type { ApiClient, MeResponse, WarehouseRow } from '../../typescript-sdk/src/generated.js';
import { ReauthenticationRequired, type RefreshSession } from '../../typescript-sdk/src/refresh-session.js';
import { ApiError } from '../../typescript-sdk/src/transport.js';
import {
  captureWarehouseCreate, restoreWarehouseDraft, warehouseUpdate, type WarehouseContinuation,
  type WarehouseCreateSnapshot, type WarehouseDraft, type WarehouseFields, type WarehouseRecord,
} from './warehouse-draft.js';

const timeout = () => AbortSignal.timeout(10_000);
const emptyFields = { code: '', name: '', note: '', clearNote: false, active: true };

function fieldsFor(row: WarehouseRecord): WarehouseFields {
  return { code: row.Code!, name: row.Name!, note: row.Note ?? '', clearNote: false, active: row.IsActive };
}

function warehouseRecord(row: WarehouseRow): WarehouseRecord {
  if (!row.WarehouseId || row.Code === undefined || row.Name === undefined) {
    throw new Error('The Warehouse response is missing required display fields.');
  }
  return { ...row, WarehouseId: row.WarehouseId };
}

export async function openWarehouse(
  api: ApiClient,
  session: RefreshSession,
  continuation: WarehouseContinuation | undefined,
  requireSignIn: (continuation?: WarehouseContinuation) => void,
  signedOut: () => void,
) {
  const result = document.querySelector<HTMLElement>('#result')!;
  const profileRetry = document.querySelector<HTMLButtonElement>('#profile-retry')!;
  const workspace = document.querySelector<HTMLElement>('#workspace')!;
  const controls = document.querySelector<HTMLFieldSetElement>('#workspace-controls')!;
  const warehouseAccess = document.querySelector<HTMLElement>('#warehouse-access')!;
  const profileLabel = document.querySelector<HTMLElement>('#warehouse-profile')!;
  const warehouseStatus = document.querySelector<HTMLElement>('#warehouse-status')!;
  const sessionStatus = document.querySelector<HTMLElement>('#session-status')!;
  const list = document.querySelector<HTMLElement>('#warehouse-list')!;
  const page = document.querySelector<HTMLElement>('#warehouse-page')!;
  const take = document.querySelector<HTMLSelectElement>('#warehouse-take')!;
  const form = document.querySelector<HTMLFormElement>('#warehouse-form')!;
  const formTitle = document.querySelector<HTMLElement>('#warehouse-form-title')!;
  const serverState = document.querySelector<HTMLElement>('#warehouse-server-state')!;
  const code = document.querySelector<HTMLInputElement>('#warehouse-code')!;
  const name = document.querySelector<HTMLInputElement>('#warehouse-name')!;
  const note = document.querySelector<HTMLTextAreaElement>('#warehouse-note')!;
  const clearNote = document.querySelector<HTMLInputElement>('#warehouse-clear-note')!;
  const active = document.querySelector<HTMLInputElement>('#warehouse-active')!;
  const sessions = document.querySelector<HTMLElement>('#session-list')!;
  const next = document.querySelector<HTMLButtonElement>('#warehouse-next')!;
  const previous = document.querySelector<HTMLButtonElement>('#warehouse-previous')!;
  const save = document.querySelector<HTMLButtonElement>('#warehouse-save')!;
  const remove = document.querySelector<HTMLButtonElement>('#warehouse-delete')!;
  const compare = document.querySelector<HTMLButtonElement>('#warehouse-reload-detail')!;
  let profile: MeResponse | undefined;
  let original: WarehouseRecord | undefined;
  let pendingCreate: WarehouseCreateSnapshot | undefined;
  let currentSessionId: string | undefined;
  let needsReview = false;
  let writeNote = false;
  let ended = false;
  let skip = 0;

  function status(target: HTMLElement, statusCode: string, message: string) {
    target.dataset.code = statusCode;
    target.textContent = message;
  }

  function getFields(): WarehouseFields {
    return { code: code.value, name: name.value, note: note.value, clearNote: clearNote.checked,
      active: active.checked, writeNote };
  }

  function showForm(draft?: WarehouseDraft) {
    original = draft?.original;
    pendingCreate = draft?.pendingCreate;
    needsReview = !!pendingCreate || (draft?.needsReview ?? false);
    const fields = draft?.fields ?? emptyFields;
    writeNote = 'writeNote' in fields && fields.writeNote === true;
    form.hidden = draft === undefined;
    formTitle.textContent = original ? 'Warehouse details' : 'New warehouse';
    serverState.textContent = original ? `Saved record: ${original.Code} — ${original.Name}. ` +
      `Active: ${original.IsActive ? 'yes' : 'no'}. Note: ${original.Note ?? '(none)'}` : '';
    code.value = fields.code;
    name.value = fields.name;
    note.value = fields.note;
    note.disabled = fields.clearNote;
    clearNote.checked = fields.clearNote;
    active.checked = fields.active;
    save.disabled = needsReview;
    remove.hidden = !original;
    remove.disabled = needsReview;
    compare.hidden = !original && !needsReview;
  }

  function preserveDraft(): WarehouseContinuation | undefined {
    if (!profile || form.hidden) return undefined;
    const fields = getFields();
    if (!needsReview && original && !warehouseUpdate(original, fields)) return undefined;
    return { subject: profile.Subject, draft: { original, pendingCreate, fields, needsReview } };
  }

  function endWorkspace() {
    ended = true;
    session.clear();
    profile = undefined;
    continuation = undefined;
    profileRetry.hidden = true;
    currentSessionId = undefined;
    profileLabel.textContent = '';
    showForm();
    list.replaceChildren();
    sessions.replaceChildren();
    page.textContent = '';
    warehouseStatus.textContent = '';
    sessionStatus.textContent = '';
    workspace.hidden = true;
  }

  function report(error: unknown, target: HTMLElement, warehouseMutation: boolean) {
    const failure = error instanceof ApiError ? error : undefined;
    const reauthenticate = error instanceof ReauthenticationRequired || failure?.status === 401;
    const errorCode = failure?.serviceError?.Code;
    const requiresReview = warehouseMutation && !reauthenticate && (!failure || failure.status === 408 ||
      failure.status >= 500 && errorCode !== 'SecurityAuthorityUnavailable' ||
      errorCode === 'WarehouseVersionConflict');
    if (warehouseMutation && !requiresReview) pendingCreate = undefined;
    if (reauthenticate) {
      const draft = preserveDraft() ?? continuation;
      endWorkspace();
      requireSignIn(draft);
      return;
    }
    if (requiresReview) {
      needsReview = true;
      save.disabled = true;
      remove.disabled = true;
      compare.hidden = false;
    }
    if (errorCode === 'WarehouseVersionConflict') {
      status(target, errorCode, 'The saved warehouse changed. Compare saved data before submitting your draft.');
    } else if (warehouseMutation && needsReview) {
      status(target, 'WarehouseOutcomeUnknown', 'The save or deletion outcome is unknown. Compare saved data before submitting again.');
    } else if (failure) {
      const serviceMessage = failure.serviceError?.Message;
      const details = [failure.serviceError?.ErrorId && `Reference ${failure.serviceError.ErrorId}`,
        failure.retryAfter && `Retry after ${failure.retryAfter}`].filter(Boolean).join('. ');
      status(target, errorCode ?? `Http${failure.status}`, `${errorCode ?? `HTTP ${failure.status}`}. ` +
        `${serviceMessage ?? 'The server rejected the request.'}${details ? ` ${details}.` : ''}`);
    } else {
      status(target, 'RequestUnavailable', 'The request could not be completed. Check your connection and try again.');
    }
  }

  function perform(action: () => Promise<void>, target = warehouseStatus, warehouseMutation = false) {
    if (controls.disabled || ended) return;
    controls.disabled = true;
    target.textContent = '';
    delete target.dataset.code;
    void action().catch(error => {
      if (!ended) report(error, target, warehouseMutation);
    }).finally(() => { controls.disabled = false; });
  }

  async function loadList(requestedSkip = skip) {
    const response = await api.warehouseList({ Skip: requestedSkip, Take: Number(take.value),
      ExcludeTotalCount: false, Sort: ['Code'] }, timeout());
    if (ended) return;
    skip = response.Skip;
    const rows = response.Entities.map(warehouseRecord);
    list.replaceChildren(...rows.map(row => {
      const item = document.createElement('li');
      const button = document.createElement('button');
      button.type = 'button';
      button.dataset.warehouseId = row.WarehouseId;
      button.textContent = `${row.Code} — ${row.Name}`;
      button.addEventListener('click', () => perform(async () => {
        if (!mayDiscardDraft()) return;
        const detail = await readWarehouse(row.WarehouseId);
        if (!ended) showForm({ original: detail, fields: fieldsFor(detail), needsReview: false });
      }));
      item.append(button);
      return item;
    }));
    page.textContent = rows.length ? `${skip + 1}–${skip + rows.length} of ${response.TotalCount}` :
      `${response.TotalCount} warehouses. This page is empty.`;
    previous.disabled = skip === 0;
    next.disabled = skip + response.Take >= response.TotalCount;
  }

  async function readWarehouse(id: string) {
    return warehouseRecord((await api.warehouseRetrieve({ EntityId: id }, timeout())).Entity);
  }

  function mayAbandonCreate() {
    return !(pendingCreate || continuation?.draft.pendingCreate) ||
      window.confirm('Discard this draft and stop comparing the submitted Create? Check the saved record before creating another warehouse.');
  }

  function mayDiscardDraft() {
    if (pendingCreate) return mayAbandonCreate();
    return !preserveDraft() || window.confirm('Discard the current warehouse draft?');
  }

  function showProfile(nextProfile: MeResponse) {
    const canRead = nextProfile.Permissions.includes('Warehouse:Read');
    if (!canRead && pendingCreate?.subject === nextProfile.Subject) continuation = preserveDraft();
    if (continuation?.subject !== nextProfile.Subject) continuation = undefined;
    profile = nextProfile;
    profileLabel.textContent = `Signed in as ${profile.DisplayName}`;
    warehouseAccess.hidden = !canRead;
    delete result.dataset.code;
    result.textContent = warehouseAccess.hidden ? 'AccessDenied. This account cannot read warehouses.' : '';
    if (warehouseAccess.hidden) {
      showForm();
      list.replaceChildren();
      page.textContent = '';
    } else if (continuation) {
      const draft = restoreWarehouseDraft(profile.Subject, continuation);
      continuation = undefined;
      if (draft) {
        showForm(draft);
        status(warehouseStatus, 'WarehouseDraftRestored', 'Your warehouse draft was restored.');
      }
    }
  }

  async function loadSessions() {
    const response = await api.listSessions(timeout());
    if (ended) return;
    currentSessionId = response.Entities.find(entry => entry.IsCurrent)?.SessionId;
    sessions.replaceChildren(...response.Entities.map(entry => {
      const item = document.createElement('li');
      const time = new Date(entry.CreatedAt).toLocaleString();
      item.textContent = `${entry.ClientId} · ${time}${entry.IsCurrent ? ' · current session' : ''} `;
      if (!entry.IsCurrent) {
        const revoke = document.createElement('button');
        revoke.type = 'button';
        revoke.textContent = 'Revoke session';
        revoke.dataset.sessionId = entry.SessionId;
        revoke.addEventListener('click', () => perform(async () => {
          await api.revokeSession({ SessionId: entry.SessionId }, timeout());
          item.remove();
          status(sessionStatus, 'SessionRevoked', 'Selected session revoked.');
        }, sessionStatus));
        item.append(revoke);
      }
      return item;
    }));
  }

  async function logout(all: boolean) {
    let confirmed = false;
    try {
      if (all) await api.revokeAllSessions({}, timeout());
      else {
        if (!currentSessionId) await loadSessions();
        if (!currentSessionId) throw new Error('Current session is unavailable.');
        await api.revokeSession({ SessionId: currentSessionId }, timeout());
      }
      confirmed = true;
    } catch {
      // A request may already have committed when its response is lost.
    }
    if (ended) return;
    endWorkspace();
    signedOut();
    if (confirmed) status(sessionStatus, all ? 'AllSessionsRevoked' : 'CurrentSessionRevoked',
      all ? 'All sessions revoked. Signed out locally.' : 'Current session revoked. Signed out locally.');
    else status(sessionStatus, 'RevocationUnconfirmed', 'Signed out locally. Server revocation could not be confirmed.');
  }

  function onClick(id: string, action: () => void) {
    document.querySelector<HTMLButtonElement>(`#${id}`)!.addEventListener('click', action);
  }

  onClick('warehouse-reload', () => perform(() => loadList()));
  previous.addEventListener('click', () => perform(() => loadList(Math.max(0, skip - Number(take.value)))));
  next.addEventListener('click', () => perform(() => loadList(skip + Number(take.value))));
  take.addEventListener('change', () => perform(() => loadList(0)));
  onClick('warehouse-new', () => {
    if (mayDiscardDraft()) showForm({ fields: emptyFields, needsReview: false });
  });
  onClick('warehouse-cancel', () => {
    if (!pendingCreate || mayDiscardDraft()) showForm();
  });
  note.addEventListener('input', () => { writeNote = true; });
  clearNote.addEventListener('change', () => { note.disabled = clearNote.checked; });

  form.addEventListener('submit', event => {
    event.preventDefault();
    if (needsReview || !profile) return;
    const subject = profile.Subject;
    perform(async () => {
      const fields = getFields();
      if (original) {
        const input = warehouseUpdate(original, fields);
        if (!input) {
          status(warehouseStatus, 'WarehouseUnchanged', 'No changes to save.');
          return;
        }
        await api.warehouseUpdate(input, timeout());
        if (!ended) status(warehouseStatus, 'WarehouseUpdated', 'Warehouse updated. Reload list to see the change.');
      } else {
        pendingCreate = captureWarehouseCreate(subject, fields);
        await api.warehouseCreate(pendingCreate.payload, timeout());
        if (!ended) status(warehouseStatus, 'WarehouseCreated', 'Warehouse created. Reload list to see the new record.');
      }
      if (!ended) showForm();
    }, warehouseStatus, true);
  });

  onClick('warehouse-delete', () => perform(async () => {
    if (!original || needsReview || !window.confirm(`Delete ${original.Code}?`)) return;
    await api.warehouseDelete({ EntityId: original.WarehouseId, Version: original.Version }, timeout());
    if (ended) return;
    showForm();
    status(warehouseStatus, 'WarehouseDeleted', 'Warehouse deleted. Reload list to see the change.');
  }, warehouseStatus, true));

  onClick('warehouse-reload-detail', () => perform(async () => {
    if (!original) {
      if (!pendingCreate || pendingCreate.subject !== profile?.Subject) return;
      const submittedCode = pendingCreate.payload.Entity.Code;
      const matching = await api.warehouseList({ Take: 1, EqualityFilter: { Code: submittedCode } }, timeout());
      if (ended) return;
      if (matching.Entities.length) {
        const row = warehouseRecord(matching.Entities[0]);
        serverState.textContent = `Saved record found: ${row.Code} — ${row.Name}. Reload list to inspect it.`;
        status(warehouseStatus, 'WarehouseFound', 'A warehouse with the submitted code exists. Discard this create draft to open the saved record.');
      } else {
        serverState.textContent = '';
        status(warehouseStatus, 'WarehouseMissing', `No warehouse with the submitted code ${submittedCode} was found in your scope. Save remains locked until you discard this draft.`);
      }
      return;
    }
    const edits = warehouseUpdate(original, getFields())?.Entity;
    let latest: WarehouseRecord;
    try {
      latest = await readWarehouse(original.WarehouseId);
    } catch (error) {
      if (!(error instanceof ApiError) || error.status !== 404) throw error;
      status(warehouseStatus, 'EntityNotFound', 'The saved warehouse no longer appears in your scope. Your draft remains available.');
      return;
    }
    if (ended) return;
    const merged = fieldsFor(latest);
    if (edits?.Code !== undefined) merged.code = edits.Code;
    if (edits?.Name !== undefined) merged.name = edits.Name;
    if (edits?.IsActive !== undefined) merged.active = edits.IsActive;
    if (edits?.Note !== undefined) {
      merged.note = edits.Note ?? '';
      merged.clearNote = edits.Note === null;
      merged.writeNote = true;
    }
    showForm({ original: latest, fields: merged, needsReview: false });
    status(warehouseStatus, 'WarehouseCompared', 'Saved data refreshed. Review the saved record and your draft before submitting.');
  }));

  onClick('session-reload', () => perform(loadSessions, sessionStatus));
  onClick('session-logout', () => {
    if (mayAbandonCreate()) perform(() => logout(false), sessionStatus);
  });
  onClick('session-revoke-all', () => {
    if (window.confirm('Revoke all sessions for this account, including the current session?') && mayAbandonCreate()) {
      perform(() => logout(true), sessionStatus);
    }
  });
  document.querySelector('#restart')!.addEventListener('click', event => {
    if (!mayAbandonCreate()) event.preventDefault();
  });
  onClick('workspace-refresh', () => perform(async () => {
    const rotation = session.refreshAccessToken();
    const [nextProfile] = await Promise.all([api.getMe(timeout()), loadSessions(), rotation]);
    if (ended) return;
    const wasHidden = warehouseAccess.hidden;
    showProfile(nextProfile);
    if (wasHidden && !warehouseAccess.hidden) await loadList();
    status(sessionStatus, 'SessionRefreshed', 'Access refreshed.');
  }, sessionStatus));

  async function initialize() {
    profileRetry.disabled = true;
    controls.disabled = true;
    delete result.dataset.code;
    result.textContent = 'Loading profile…';
    try {
      try {
        const initialProfile = await api.getMe(timeout());
        if (ended) return;
        showProfile(initialProfile);
        profileRetry.hidden = true;
        workspace.hidden = false;
        if (!warehouseAccess.hidden) await loadList();
      } catch (error) {
        if (ended) return;
        report(error, workspace.hidden ? result : warehouseStatus, false);
        if (!ended && workspace.hidden) profileRetry.hidden = false;
      }
      if (!ended && !workspace.hidden) {
        try {
          await loadSessions();
        } catch (error) {
          if (!ended) report(error, sessionStatus, false);
        }
      }
    } finally {
      profileRetry.disabled = false;
      controls.disabled = false;
    }
  }

  window.addEventListener('pagehide', endWorkspace, { once: true });
  profileRetry.addEventListener('click', () => { void initialize(); });
  await initialize();
}
