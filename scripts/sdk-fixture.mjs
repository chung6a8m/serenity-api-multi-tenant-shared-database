import { mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { generate } from './api-contract.mjs';

const mode = process.argv[2];
if (!['generate', 'check'].includes(mode) || process.argv.length !== 3) {
  throw new Error('Usage: node scripts/sdk-fixture.mjs generate|check');
}

const bytes = readFileSync(new URL('../docs/contracts/serialization-fixture.schema.json', import.meta.url));
const { $defs } = JSON.parse(bytes);

function inline(value) {
  if (Array.isArray(value)) return value.map(inline);
  if (!value || typeof value !== 'object') return value;
  const { $ref, ...properties } = value;
  const explicit = Object.fromEntries(Object.entries(properties).map(([key, item]) => [key, inline(item)]));
  if (!$ref) return explicit;
  const prefix = '#/$defs/';
  const definition = $ref.startsWith(prefix) && $defs[$ref.slice(prefix.length)];
  if (!definition) throw new Error('Unsupported fixture reference: ' + $ref);
  return { ...inline(definition), ...explicit };
}

const ref = name => ({ $ref: '#/components/schemas/' + name });
const json = name => ({ 'application/json': { schema: ref(name) } });
const schemas = {};
for (const role of ['Request', 'Response']) {
  const entity = 'Fixture' + role + 'Entity';
  schemas[entity] = inline($defs[role].properties.Entity);
  schemas['Fixture' + role] = { ...$defs[role], properties: { Entity: ref(entity) } };
}

// This operation exists only on the test transport. It is never published by the host.
const { typescript, dotnet } = generate({
  openapi: '3.1.0',
  info: { version: 'test-fixture' },
  paths: {
    '/api/v1/fixture': {
      post: {
        operationId: 'RoundTripFixture',
        requestBody: { required: true, content: json('FixtureRequest') },
        responses: { 200: { content: json('FixtureResponse') } }
      }
    }
  },
  components: { schemas }
}, bytes, {
  dotnetNamespace: 'SerenityApi.SdkTests.Fixture',
  typescriptTransport: '../../src/transport.js'
});

for (const [relativePath, content] of [
  ['../clients/typescript-sdk/test/support/generated.ts', typescript],
  ['../tests/SerenityApi.SdkTests/GeneratedFixture.cs', dotnet]
]) {
  const path = new URL(relativePath, import.meta.url);
  if (mode === 'generate') {
    mkdirSync(new URL('.', path), { recursive: true });
    writeFileSync(path, content);
  }
  else if (readFileSync(path, 'utf8').replaceAll('\r\n', '\n') !== content) {
    console.error('Generated SDK fixture is stale: ' + path.pathname);
    process.exitCode = 1;
  }
}
