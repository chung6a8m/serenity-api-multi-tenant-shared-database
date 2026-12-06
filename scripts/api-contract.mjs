import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';

const defaultContract = new URL('../docs/contracts/api-v1.openapi.json', import.meta.url);
const outputs = {
  typescript: new URL('../clients/typescript-sdk/src/generated.ts', import.meta.url),
  dotnet: new URL('../clients/dotnet-sdk/Generated.cs', import.meta.url)
};
const tenantContract = new URL('../docs/contracts/api-v2.openapi.json', import.meta.url);
const tenantOutputs = {
  typescript: new URL('../clients/typescript-sdk/src/tenant-generated.ts', import.meta.url),
  dotnet: new URL('../clients/dotnet-sdk/TenantGenerated.cs', import.meta.url)
};
const annotations = new Set(['description', 'title', 'example', 'examples', 'externalDocs']);
const namedChildren = new Set(['properties', 'schemas', 'securitySchemes', 'headers', 'responses', 'content', 'paths', '$defs']);
const identifier = /^[A-Za-z][A-Za-z0-9_]*$/;
const httpMethods = new Set(['get', 'post', 'put', 'patch', 'delete', 'head', 'options', 'trace']);

function assertIdentifier(name) {
  if (!identifier.test(name ?? '')) throw new Error('Invalid SDK identifier: ' + name);
  return name;
}

function reference(schema) {
  const prefix = '#/components/schemas/';
  if (!schema?.$ref?.startsWith(prefix)) throw new Error('Expected a named schema reference.');
  return assertIdentifier(schema.$ref.slice(prefix.length));
}

function members(schema) {
  if (Array.isArray(schema.type)) return schema.type.map(type => ({ ...schema, type }));
  return schema.oneOf ?? schema.anyOf;
}

function typescriptType(schema) {
  if (schema.$ref) return reference(schema);
  if (schema.enum) return schema.enum.map(value => JSON.stringify(value)).join(' | ');
  if (Object.hasOwn(schema, 'const')) return JSON.stringify(schema.const);
  const variants = members(schema);
  if (variants) return [...new Set(variants.map(typescriptType))].join(' | ');
  switch (schema.type) {
    case 'null': return 'null';
    case 'string': return 'string';
    case 'boolean': return 'boolean';
    case 'integer': return schema.format === 'int64' ? 'bigint' : 'number';
    case 'number': return schema.format === 'decimal' ? 'DecimalNumber' : 'number';
    case 'array':
      if (schema.prefixItems && schema.minItems === schema.prefixItems.length &&
          schema.maxItems === schema.prefixItems.length)
        return '[' + schema.prefixItems.map(typescriptType).join(', ') + ']';
      return 'Array<' + typescriptType(schema.items || {}) + '>';
    case 'object': return typescriptObject(schema);
    case undefined: return 'unknown';
    default: throw new Error('Unsupported schema type: ' + schema.type);
  }
}

function typescriptObject(schema, multiline = false) {
  const fields = Object.entries(schema.properties ?? {}).map(([name, property]) =>
    assertIdentifier(name) + (schema.required?.includes(name) ? '' : '?') + ': ' + typescriptType(property) + ';');
  if (!fields.length || schema.additionalProperties && typeof schema.additionalProperties === 'object') {
    if (schema.additionalProperties === false) return fields.length ? '{ ' + fields.join(' ') + ' }' : 'Record<string, never>';
    if (!fields.length) return 'Record<string, ' + typescriptType(schema.additionalProperties || {}) + '>';
    fields.push('[key: string]: unknown;');
  }
  return multiline ? '{\n  ' + fields.join('\n  ') + '\n}' : '{ ' + fields.join(' ') + ' }';
}

function csharpType(schema) {
  if (schema.$ref) return reference(schema);
  const variants = members(schema);
  if (variants) {
    const nonNull = variants.filter(item => item.type !== 'null');
    if (nonNull.length === 1 && variants.length === 2) return csharpType(nonNull[0]) + '?';
    return 'JsonElement';
  }
  switch (schema.type) {
    case 'string':
      return { uuid: 'Guid', 'date-time': 'DateTimeOffset', date: 'DateOnly' }[schema.format] ?? 'string';
    case 'boolean': return 'bool';
    case 'integer': return schema.format === 'int64' ? 'long' : 'int';
    case 'number': return { float: 'float', decimal: 'decimal' }[schema.format] ?? 'double';
    case 'array': return csharpType(schema.items ?? {}) + '[]';
    case 'object':
      if (schema.additionalProperties && !schema.properties)
        return 'Dictionary<string, ' + csharpType(schema.additionalProperties === true ? {} : schema.additionalProperties) + '>';
      return 'JsonElement';
    case 'null':
    case undefined: return 'JsonElement';
    default: throw new Error('Unsupported schema type: ' + schema.type);
  }
}

function csharpModel(name, schema) {
  if (schema.type !== 'object') throw new Error('Expected an object model for ' + name);
  const fields = Object.entries(schema.properties ?? {}).flatMap(([field, property]) => {
    assertIdentifier(field);
    const type = csharpType(property);
    const required = schema.required?.includes(field);
    const acceptsNull = members(property)?.some(item => item.type === 'null') || property.type === 'null';
    const member = ' ' + field + ' { get; init; }';
    if (required) return ['    public required ' + type + member];
    if (acceptsNull) return [
      '    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]',
      '    public Optional<' + type + '>' + member
    ];
    return [
      '    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]',
      '    public ' + (type.endsWith('?') ? type : type + '?') + member
    ];
  });
  const hasSensitiveFields = Object.values(schema.properties ?? {}).some(property => property['x-sensitive'] === true);
  const declaration = 'public sealed ' + (hasSensitiveFields ? 'class ' : 'record ') + assertIdentifier(name);
  return fields.length ? declaration + '\n{\n' + fields.join('\n') + '\n}' : declaration + ';';
}

function collectResponseEncodings(response, schemas) {
  const fields = new Map();
  const visited = new Set();
  function walk(schema, field) {
    if (schema.$ref) {
      const model = reference(schema);
      if (visited.has(model)) return;
      visited.add(model);
      walk(schemas[model], field);
      return;
    }
    const variants = members(schema);
    if (variants) {
      for (const variant of variants) walk(variant, field);
      return;
    }
    const encoding = schema.type === 'integer' && schema.format === 'int64' ? 'int64' :
      schema.type === 'number' && schema.format === 'decimal' ? 'decimal' :
      ['number', 'integer'].includes(schema.type) ? 'normal' : undefined;
    if (encoding) {
      if (!field && encoding !== 'normal') throw new Error('Precise numeric item needs a named property.');
      if (field && fields.has(field) && fields.get(field) !== encoding)
        throw new Error('Conflicting numeric encodings for response field: ' + field);
      if (field) fields.set(field, encoding);
    }
    for (const [name, property] of Object.entries(schema.properties ?? {})) walk(property, name);
    if (schema.items && schema.items !== true) walk(schema.items);
    for (const item of schema.prefixItems ?? []) walk(item);
  }
  walk(schemas[response]);
  return Object.fromEntries([...fields].filter(([, encoding]) => encoding !== 'normal'));
}

function operations(document) {
  const names = new Set();
  const tenant = document.info.version.startsWith('2.');
  const prefix = tenant ? '/api/v2/' : '/api/v1/';
  return Object.entries(document.paths).flatMap(([path, methods]) => Object.entries(methods).map(([method, operation]) => {
    const unsupportedParameters = operation.parameters?.some(parameter => !tenant || parameter.in !== 'header' ||
      parameter.name !== 'X-Tenant-Id' || parameter.required !== false || parameter.schema?.format !== 'uuid');
    if (!httpMethods.has(method) || !path.startsWith(prefix) || path.includes('{') || unsupportedParameters)
      throw new Error('Unsupported operation or parameters: ' + method + ' ' + path);
    const name = assertIdentifier(operation.operationId);
    if (names.has(name)) throw new Error('Duplicate operation ID: ' + name);
    names.add(name);
    const response = reference(operation.responses?.['200']?.content?.['application/json']?.schema);
    const body = operation.requestBody && reference(operation.requestBody.content?.['application/json']?.schema);
    if (body && !operation.requestBody.required) throw new Error('Unsupported optional body: ' + name);
    for (const model of [response, body].filter(Boolean))
      if (!Object.hasOwn(document.components.schemas, model)) throw new Error('Unknown SDK model: ' + model);
    const encodings = collectResponseEncodings(response, document.components.schemas);
    const shape = document.components.schemas[response];
    const stringArrays = (shape.required ?? []).filter(field => {
      const member = shape.properties[field];
      return member?.type === 'array' && member.items?.type === 'string';
    });
    return { path, method: method.toUpperCase(), name, response, body, encodings, stringArrays };
  }));
}

export function generate(document, bytes = JSON.stringify(document), {
  dotnetNamespace = 'SerenityApi.Sdk',
  typescriptTransport = './transport.js'
} = {}) {
  if (document.openapi !== '3.1.0') throw new Error('Expected OpenAPI 3.1.0.');
  const hash = createHash('sha256').update(bytes).digest('hex');
  const banner = '// Generated by scripts/api-contract.mjs. Contract ' + document.info.version + ' SHA-256 ' + hash + '.';
  const schemas = Object.entries(document.components.schemas);
  const methods = operations(document);
  const typeModels = schemas.flatMap(([name, schema]) => [
    'export type ' + assertIdentifier(name) + ' = ' +
      (schema.type === 'object' ? typescriptObject(schema, true) : typescriptType(schema)) + ';',
    ''
  ]);
  const transportTypes = ['ApiTransport'];
  if (typeModels.some(model => model.includes('DecimalNumber'))) transportTypes.push('type DecimalNumber');
  if (methods.some(method => method.stringArrays.length)) transportTypes.push('requireStringArrayFields');
  const typescript = [
    banner,
    'import { ' + transportTypes.join(', ') + ' } from ' + JSON.stringify(typescriptTransport) + ';',
    '',
    ...typeModels,
    'export class ApiClient {',
    '  constructor(private readonly transport: ApiTransport) {}',
    ...methods.map(({ name, body, method, path, response, encodings, stringArrays }) => {
      const member = name[0].toLowerCase() + name.slice(1);
      const parameter = body ? 'body: ' + body + ', ' : '';
      const argument = body ? 'body' : 'undefined';
      const numericOptions = Object.keys(encodings).length ? ', ' + JSON.stringify(encodings) : '';
      const validation = stringArrays.length
        ? '.then(value => requireStringArrayFields(value, ' + JSON.stringify(stringArrays) + '))' : '';
      return [
        '',
        '  ' + member + '(' + parameter + 'signal?: AbortSignal): Promise<' + response + '> {',
        '    return this.transport.send<' + response + '>(' + JSON.stringify(method) + ', ' + JSON.stringify(path) +
          ', ' + argument + ', signal' + numericOptions + ')' + validation + ';',
        '  }'
      ].join('\n');
    }),
    '}',
    ''
  ].join('\n');
  const dotnet = [
    '\ufeff' + banner,
    '#nullable enable',
    'using System.Text.Json;',
    'using System.Text.Json.Serialization;',
    ...(dotnetNamespace === 'SerenityApi.Sdk' ? [] : ['using SerenityApi.Sdk;']),
    '',
    'namespace ' + dotnetNamespace + ';',
    '',
    ...schemas.flatMap(([name, schema]) => [csharpModel(name, schema), '']),
    'public sealed class ApiClient(ApiTransport transport)',
    '{',
    ...methods.map(({ name, body, method, path, response }) => {
      const parameter = body ? body + ' body, ' : '';
      const argument = body ? 'body' : 'null';
      return [
        '    public Task<' + response + '> ' + name + 'Async(' + parameter + 'CancellationToken cancellationToken = default) =>',
        '        transport.SendAsync<' + response + '>(' + JSON.stringify(method) + ', ' + JSON.stringify(path) + ', ' + argument + ', cancellationToken);',
        ''
      ].join('\n');
    }),
    '}',
    ''
  ].join('\n');
  return { typescript, dotnet };
}

function normalize(value, parent, preserveNames = false, literal = false) {
  if (Array.isArray(value)) {
    const normalized = value.map(item => normalize(item, '', parent === 'security', literal || parent === 'enum'));
    if (!literal && ['required', 'enum', 'type', 'security'].includes(parent))
      normalized.sort((a, b) => JSON.stringify(a).localeCompare(JSON.stringify(b)));
    return normalized;
  }
  if (value === null || typeof value !== 'object') return value;
  return Object.fromEntries(Object.entries(value)
    .filter(([key]) => literal || preserveNames || !annotations.has(key))
    .sort(([left], [right]) => left.localeCompare(right))
    .map(([key, item]) => [key, normalize(item, preserveNames ? '' : key, !preserveNames && namedChildren.has(key),
      literal || !preserveNames && ['const', 'default'].includes(key))]));
}

export function compareContracts(before, after) {
  const project = doc => normalize({
    openapi: doc.openapi,
    jsonSchemaDialect: doc.jsonSchemaDialect,
    servers: doc.servers,
    security: doc.security,
    paths: doc.paths,
    components: doc.components
  }, '');
  const changed = [];
  function visit(left, right, path) {
    if (JSON.stringify(left) === JSON.stringify(right)) return;
    if (left && right && typeof left === 'object' && typeof right === 'object' &&
        !Array.isArray(left) && !Array.isArray(right)) {
      for (const key of new Set([...Object.keys(left), ...Object.keys(right)]))
        visit(left[key], right[key], path + '/' + key.replaceAll('~', '~0').replaceAll('/', '~1'));
      return;
    }
    changed.push(path);
  }
  visit(project(before), project(after), '');
  return changed;
}

export function matchesTransition(before, after, transitions) {
  const sha256 = /^[a-f0-9]{64}$/;
  if (!Array.isArray(transitions) || transitions.some(entry =>
    !sha256.test(entry?.baseline) || !sha256.test(entry?.candidate)))
    throw new Error('Contract transitions must contain a baseline and candidate SHA-256 for each entry.');
  const digest = bytes => createHash('sha256').update(bytes).digest('hex');
  const baseline = digest(before);
  const candidate = digest(after);
  return transitions.some(entry => entry.baseline === baseline && entry.candidate === candidate);
}

function main(args) {
  const [mode, first, second, transitionFile] = args;
  if (mode === 'compare' && first && second && args.length <= 4) {
    const baseline = readFileSync(first);
    const candidate = readFileSync(second);
    const paths = compareContracts(JSON.parse(baseline), JSON.parse(candidate));
    if (paths.length) {
      const recorded = transitionFile && matchesTransition(baseline, candidate, JSON.parse(readFileSync(transitionFile)));
      if (!recorded) process.exitCode = 1;
      console.error(recorded ? 'Recorded contract transition:' : 'Contract changes require compatibility review:');
      for (const path of paths) console.error('  ' + path);
    }
    return;
  }
  if (!['generate', 'check', 'generate-v2', 'check-v2'].includes(mode) || second)
    throw new Error('Usage: node scripts/api-contract.mjs generate|check|generate-v2|check-v2 [contract.json] or compare BASE.json CANDIDATE.json [TRANSITIONS.json]');
  const tenant = mode.endsWith('-v2');
  const bytes = readFileSync(first ?? (tenant ? tenantContract : defaultContract));
  const generated = generate(JSON.parse(bytes), bytes, tenant ? { dotnetNamespace: 'SerenityApi.Sdk.Tenant' } : undefined);
  for (const [kind, path] of Object.entries(tenant ? tenantOutputs : outputs)) {
    if (mode.startsWith('generate')) writeFileSync(path, generated[kind]);
    else if (readFileSync(path, 'utf8').replaceAll('\r\n', '\n') !== generated[kind]) {
      console.error('Generated SDK is stale: ' + path.pathname);
      process.exitCode = 1;
    }
  }
}

if (import.meta.main) main(process.argv.slice(2));
