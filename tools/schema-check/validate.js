// Validates Kopche JSON Schemas, protocol examples, negative fixtures and config examples.
// Usage: node tools/schema-check/validate.js [repoRoot]
// Exit code 0 = everything as expected.
'use strict';
const fs = require('fs');
const path = require('path');
const Ajv = require('ajv/dist/2020');

const root = path.resolve(process.argv[2] || path.join(__dirname, '..', '..'));
const sdir = path.join(root, 'docs', 'schemas');
const base = 'https://schemas.kopche.dev/v1/';

// strictTypes off: union types and type-less keyword subschemas are valid JSON Schema 2020-12.
const ajv = new Ajv({ strict: true, strictTypes: false, strictRequired: false, allowUnionTypes: true, allErrors: true });

const walk = d => fs.existsSync(d)
  ? fs.readdirSync(d, { withFileTypes: true }).flatMap(e => e.isDirectory() ? walk(path.join(d, e.name)) : [path.join(d, e.name)])
  : [];
const read = f => JSON.parse(fs.readFileSync(f, 'utf8'));
const rel = f => path.relative(root, f).split(path.sep).join('/');

let problems = 0, checks = 0;
const fail = (...m) => { problems++; console.log('FAIL', ...m); };

const schemaFiles = walk(sdir).filter(f => f.endsWith('.schema.json'));
for (const f of schemaFiles) ajv.addSchema(read(f));
for (const f of schemaFiles) {
  try { ajv.getSchema(read(f).$id); } catch (e) { fail('compile', rel(f), e.message); }
}
const validator = id => ajv.getSchema(base + id);

function expectValid(file, id) {
  checks++;
  const v = validator(id);
  if (!v) return fail('no schema', id);
  if (!v(read(file))) fail(rel(file), 'should match', id, '\n', JSON.stringify(v.errors, null, 1));
}
function expectInvalid(file, id) {
  checks++;
  const v = validator(id);
  if (!v) return fail('no schema', id);
  if (v(read(file))) fail(rel(file), 'should NOT match', id);
}

// 1. Protocol examples: each matches its own schema and the message union.
const examples = walk(path.join(sdir, 'examples'));
const schemaNames = new Set(schemaFiles.map(f => path.basename(f, '.schema.json')));
for (const f of examples) {
  const name = path.basename(f, '.json').split('--')[0]; // editor--folder-add = another editor example
  expectValid(f, `${name}.schema.json`);
  expectValid(f, 'message.schema.json');
}
// Every message schema has an example.
for (const n of schemaNames) {
  if (['common', 'message'].includes(n) || schemaFiles.find(f => f.includes(`${path.sep}config${path.sep}`) && f.endsWith(`${n}.schema.json`))) continue;
  if (!examples.find(f => path.basename(f, '.json') === n)) fail('missing example for', n);
}

// 2. Negative fixtures: "<schema>--<why>.json"; "config.<schema>--…" for config schemas.
for (const f of walk(path.join(sdir, 'invalid'))) {
  const name = path.basename(f, '.json').split('--')[0];
  const id = name.startsWith('config.') ? `config/${name.slice(7)}.schema.json` : `${name}.schema.json`;
  expectInvalid(f, id);
}

// 3. Config files.
const cfgMap = [
  [/(^|\/)settings\.json$/, 'config/settings.schema.json'],
  [/(^|\/)audio-groups\.json$/, 'config/audio-groups.schema.json'],
  [/\/layouts\/[^/]+\.json$/, 'config/layout-file.schema.json'],
  [/\/recipes\/[^/]+\.json$/, 'config/recipe-file.schema.json'],
  [/\/plugins\/[^/]+\.json$/, 'config/plugin-manifest.schema.json'],
];
const cfgFiles = [...walk(path.join(root, 'config-examples')), ...walk(path.join(sdir, 'config', 'examples'))]
  .filter(f => f.endsWith('.json'));
for (const f of cfgFiles) {
  const m = cfgMap.find(([re]) => re.test(rel(f)));
  if (m) expectValid(f, m[1]); else fail('no schema mapping for', rel(f));
}

console.log(problems ? `\n${problems} problem(s) in ${checks} checks` : `\nALL GOOD (${checks} checks)`);
process.exit(problems ? 1 : 0);
