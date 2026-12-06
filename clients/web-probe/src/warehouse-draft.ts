import type { WarehouseCreateInput, WarehouseRow, WarehouseUpdateInput } from '../../typescript-sdk/src/generated.js';

export type WarehouseRecord = WarehouseRow & { WarehouseId: string };

export interface WarehouseFields {
  code: string;
  name: string;
  note: string;
  clearNote: boolean;
  active: boolean;
  writeNote?: boolean;
}

export interface WarehouseDraft {
  original?: WarehouseRecord;
  pendingCreate?: WarehouseCreateSnapshot;
  fields: WarehouseFields;
  needsReview: boolean;
}

export interface WarehouseContinuation {
  subject: string;
  draft: WarehouseDraft;
}

export interface WarehouseCreateSnapshot {
  readonly subject: string;
  readonly payload: Readonly<{ Entity: Readonly<WarehouseCreateInput['Entity'] & { Code: string }> }>;
}

function freezeCreateSnapshot(snapshot: WarehouseCreateSnapshot) {
  Object.freeze(snapshot.payload.Entity);
  Object.freeze(snapshot.payload);
  return Object.freeze(snapshot);
}

export function captureWarehouseCreate(subject: string, fields: WarehouseFields): WarehouseCreateSnapshot {
  return freezeCreateSnapshot({
    subject,
    payload: { Entity: {
      Code: fields.code.trim(),
      Name: fields.name.trim(),
      IsActive: fields.active,
      ...(fields.clearNote ? { Note: null } : fields.writeNote ? { Note: fields.note } : {}),
    } },
  });
}

export function restoreWarehouseDraft(subject: string, continuation?: WarehouseContinuation) {
  if (continuation?.subject !== subject) return undefined;
  const { draft } = continuation;
  if (draft.pendingCreate) {
    if (draft.pendingCreate.subject !== subject) return undefined;
    // The sign-in transaction round-trips the snapshot through JSON.
    freezeCreateSnapshot(draft.pendingCreate);
  }
  return draft;
}

export function warehouseUpdate(original: WarehouseRecord, fields: WarehouseFields): WarehouseUpdateInput | undefined {
  const entity: WarehouseUpdateInput['Entity'] = {};
  const code = fields.code.trim();
  const name = fields.name.trim();
  if (code !== original.Code) entity.Code = code;
  if (name !== original.Name) entity.Name = name;
  if (fields.active !== original.IsActive) entity.IsActive = fields.active;
  const originalNote = original.Note ?? null;
  const note = fields.clearNote ? null : fields.note;
  if (note !== originalNote && (fields.clearNote || fields.writeNote || note !== (originalNote ?? ''))) {
    entity.Note = note;
  }
  if (Object.keys(entity).length === 0) return undefined;
  return { EntityId: original.WarehouseId, Version: original.Version, Entity: entity };
}
