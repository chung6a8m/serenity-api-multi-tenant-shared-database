import assert from 'node:assert/strict';
import { test } from 'node:test';
import { captureWarehouseCreate, restoreWarehouseDraft, warehouseUpdate } from '../dist/web-probe/src/warehouse-draft.js';

const original = {
  WarehouseId: '00000000-0000-4000-8000-000000000001',
  Version: '00000000-0000-4000-8000-000000000002',
  Code: 'W01', Name: 'Warehouse', Note: 'Existing note', IsActive: true,
};
const fields = { code: 'W01', name: 'Warehouse', note: 'Existing note', clearNote: false, active: true };

test('update keeps unchanged fields absent and carries the original version', () => {
  assert.deepEqual(warehouseUpdate(original, { ...fields, name: 'Updated', active: false }), {
    EntityId: '00000000-0000-4000-8000-000000000001',
    Version: '00000000-0000-4000-8000-000000000002',
    Entity: { Name: 'Updated', IsActive: false },
  });
  assert.equal(warehouseUpdate(original, fields), undefined);
});

test('update distinguishes a blank note from an explicitly cleared note', () => {
  assert.deepEqual(warehouseUpdate(original, { ...fields, note: '' }).Entity, { Note: '' });
  assert.deepEqual(warehouseUpdate(original, { ...fields, clearNote: true }).Entity, { Note: null });
  assert.equal(warehouseUpdate({ ...original, Note: undefined }, { ...fields, note: '' }), undefined);
});

test('a reauthentication draft is available only for its original subject', () => {
  const draft = { original, fields: { ...fields, name: 'Unsaved name' }, needsReview: false };
  assert.equal(restoreWarehouseDraft('42', { subject: '42', draft }), draft);
  assert.equal(restoreWarehouseDraft('43', { subject: '42', draft }), undefined);
});

test('the Create snapshot preserves the submitted payload separately from editable fields', () => {
  const editable = { ...fields, code: ' A ', name: ' Submitted ', clearNote: true, active: false };
  const pendingCreate = captureWarehouseCreate('42', editable);
  editable.code = 'B';
  editable.clearNote = false;
  assert.deepEqual(pendingCreate, {
    subject: '42', payload: { Entity: { Code: 'A', Name: 'Submitted', Note: null, IsActive: false } },
  });
  assert.equal(Object.hasOwn(captureWarehouseCreate('42', editable).payload.Entity, 'Note'), false);
  assert.throws(() => { pendingCreate.payload.Entity.Code = 'B'; }, TypeError);

  const continuation = JSON.parse(JSON.stringify({
    subject: '42', draft: { fields: editable, pendingCreate, needsReview: true },
  }));
  const restored = restoreWarehouseDraft('42', continuation);
  assert.deepEqual(restored.pendingCreate, pendingCreate);
  assert.equal(restored.fields.code, 'B');
  assert.throws(() => { restored.pendingCreate.payload.Entity.Code = 'B'; }, TypeError);
  assert.equal(restoreWarehouseDraft('43', continuation), undefined);
  assert.equal(restoreWarehouseDraft('43', { ...continuation, subject: '43' }), undefined);
});
