import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { test } from 'node:test';
import { generate, compareContracts, matchesTransition } from './api-contract.mjs';

const ref = name => ({ $ref: '#/components/schemas/' + name });
const json = schema => ({ 'application/json': { schema } });

function contract() {
  return {
    openapi: '3.1.0',
    info: { title: 'Fixture', version: '1.0.0' },
    paths: {
      '/api/v1/fixture': {
        post: {
          operationId: 'Fixture',
          security: [{ Bearer: [] }],
          requestBody: { required: true, content: json(ref('Payload')) },
          responses: { 200: { content: json(ref('Payload')) }, 401: { description: 'Challenge' } }
        }
      }
    },
    components: {
      securitySchemes: { Bearer: { type: 'http', scheme: 'bearer' } },
      schemas: {
        Payload: {
          type: 'object',
          additionalProperties: false,
          required: ['Id'],
          properties: {
            Id: { type: 'string', format: 'uuid' },
            Note: { type: ['string', 'null'] },
            Enabled: { type: 'boolean' },
            Counter: { anyOf: [{ type: 'integer', format: 'int64' }, { type: 'string' }] },
            Amount: { type: 'number', format: 'decimal' }
          }
        }
      }
    }
  };
}

test('generate typed operations, optional nullable properties and lossless int64 unions', () => {
  const { typescript, dotnet } = generate(contract());
  assert.match(typescript, /Note\?: string \| null/);
  assert.match(typescript, /Counter\?: bigint \| string/);
  assert.match(typescript, /Amount\?: DecimalNumber/);
  assert.match(typescript, /this\.transport\.send<Payload>\("POST", "\/api\/v1\/fixture", body, signal, \{"Counter":"int64","Amount":"decimal"\}\)/);
  assert.match(dotnet, /public required Guid Id/);
  assert.match(dotnet, /public Optional<string\?> Note/);
  assert.match(dotnet, /public JsonElement\? Counter/);
  assert.match(dotnet, /transport\.SendAsync<Payload>\("POST", "\/api\/v1\/fixture", body, cancellationToken\)/);
});

test('detect wire and SDK compatibility changes independently of snapshot updates', () => {
  for (const change of [
    doc => { delete doc.components.schemas.Payload.properties.Note; },
    doc => { doc.components.schemas.Payload.properties.Enabled.type = 'string'; },
    doc => { doc.components.schemas.Payload.properties.Note.type = 'string'; },
    doc => { delete doc.paths['/api/v1/fixture'].post.responses[401]; },
    doc => { doc.paths['/api/v1/fixture'].post.security = []; },
    doc => { doc.paths['/api/v1/fixture'].post.operationId = 'Renamed'; }
  ]) {
    const baseline = contract();
    const modified = structuredClone(baseline);
    change(modified);
    assert.notEqual(compareContracts(baseline, modified).length, 0);
  }
});

test('ignore order, examples and descriptive changes', () => {
  const baseline = contract();
  const modified = structuredClone(baseline);
  modified.info.description = 'Edited';
  modified.info.version = '1.0.1';
  const props = modified.components.schemas.Payload.properties;
  modified.components.schemas.Payload.properties = { Note: props.Note, ...props };
  props.Note.examples = [null];
  assert.deepEqual(compareContracts(baseline, modified), []);
});

test('fail generation when an operation cannot be represented', () => {
  const doc = contract();
  doc.paths['/api/v1/fixture'].post.parameters = [{ name: 'mode', in: 'query' }];
  assert.throws(() => generate(doc), /parameters/i);
});

test('do not discard schema dialect or literal values during compatibility review', () => {
  const baseline = contract();
  baseline.components.schemas.Payload.properties.Rule = { const: { title: 'initial' } };
  baseline.components.schemas.Payload.properties.Value = { enum: [{ description: 'initial' }] };
  const modified = structuredClone(baseline);
  modified.jsonSchemaDialect = 'https://example.com/alternate-dialect';
  modified.components.schemas.Payload.properties.Rule.const.title = 'changed';
  modified.components.schemas.Payload.properties.Value.enum[0].description = 'changed';
  assert.deepEqual(compareContracts(baseline, modified), [
    '/components/schemas/Payload/properties/Rule/const/title',
    '/components/schemas/Payload/properties/Value/enum',
    '/jsonSchemaDialect'
  ]);
});

test('recognize only the exact directional contract transition', () => {
  const baseline = JSON.stringify(contract());
  const changed = contract();
  delete changed.components.schemas.Payload.properties.Note;
  const candidate = JSON.stringify(changed);
  const hash = bytes => createHash('sha256').update(bytes).digest('hex');
  const transitions = [{ baseline: hash(baseline), candidate: hash(candidate) }];
  assert.equal(matchesTransition(baseline, candidate, transitions), true);
  assert.equal(matchesTransition(candidate, baseline, transitions), false);
  assert.equal(matchesTransition(baseline, candidate + '\n', transitions), false);
  assert.equal(matchesTransition(baseline + '\n', candidate, transitions), false);
  assert.throws(() => matchesTransition(baseline, candidate, [{ baseline: hash(baseline), candidate: '*' }]));
});
