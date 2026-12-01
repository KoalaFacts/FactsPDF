// Applies reviewed edits to Can I Render records: the source text and its English together, a new chained English
// layer, the snapshot identity and every digest that binds them. The totals in tests/model.test.ts stay by hand.
//
//   node scripts/update-records.ts <edits.json>
//
// {
//   "layer": "cell-overflow",                  names src/audit-english-<layer>.ts and the dataset version
//   "date": "2026-12-01", "commit": "<sha>",   the audit, also written to each edited record
//   "accepted_css_property_count": 419,        only when it changes
//   "note": "one sentence for docs/compatibility-site.md",
//   "edits": [{ "ids": ["css.overflow"], "field": "limitations", "source": ["from", "to"], "english": ["from", "to"] }],
//   "set": [{ "ids": ["css.overflow"], "status": "partial", "test_reference": "https://...", "failure_code": "..." }]
// }
import { createHash } from 'node:crypto';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { collectAuditStrings, prepareTranslations } from '../src/localisation.ts';

interface Edit { ids: string[]; field: 'feature' | 'scope' | 'limitations'; source: [string, string]; english: [string, string] }
interface Plan {
  layer: string; date: string; commit: string; note: string; edits?: Edit[]; accepted_css_property_count?: number;
  set?: ({ ids: string[] } & Partial<Record<'status' | 'test_reference' | 'failure_code', string>>)[];
}

const site = resolve(import.meta.dirname, '..');
const sha256 = (text: string) => createHash('sha256').update(text).digest('hex');
const read = (path: string) => readFileSync(join(site, path), 'utf8');

function replaceOnce(text: string, from: string, to: string, what: string): string {
  if (text.split(from).length !== 2) throw new Error(`${what}: expected the text once: ${from}`);
  return text.replace(from, () => to);
}

const plan: Plan = JSON.parse(readFileSync(resolve(process.argv[2]), 'utf8'));
if (!/^[a-z0-9-]+$/.test(plan.layer) || !/^[0-9a-f]{40}$/.test(plan.commit) || !/^\d{4}-\d{2}-\d{2}$/.test(plan.date))
  throw new Error('layer, commit and date are required');
const layerFile = `src/audit-english-${plan.layer}.ts`;
if (existsSync(join(site, layerFile))) throw new Error(`${layerFile} exists`);
const localisation = read('src/localisation.ts');
const previousFile = localisation.match(/from '\.\/(audit-english-[^']+)'/)![1];

const oldJson = read('data/compatibility.json');
const data = JSON.parse(oldJson);
const oldStrings = collectAuditStrings(data) as string[];
const { translate } = await prepareTranslations(data);
const english = new Map(oldStrings.map((text) => [text, translate(text) as string]));
const han = /[㐀-鿿]/u;

function record(id: string) {
  const found = data.features.find((feature: { id: string }) => feature.id === id);
  if (!found) throw new Error(`No record ${id}`);
  found.last_audited_commit = plan.commit;
  found.last_audited_date = plan.date;
  return found;
}

for (const edit of plan.edits ?? [])
  for (const id of edit.ids) {
    const feature = record(id);
    const source: string = feature[edit.field];
    if (!english.has(source)) throw new Error(`${id}.${edit.field} has no translation`);
    const updated = replaceOnce(source, ...edit.source, `${id}.${edit.field}`);
    const translated = replaceOnce(english.get(source)!, ...edit.english, `${id}.${edit.field} in English`);
    if (!han.test(updated) || han.test(translated)) throw new Error(`${id}.${edit.field}: source or English is in the wrong language`);
    if (english.has(updated) && english.get(updated) !== translated)
      throw new Error(`${id}.${edit.field}: the new source text already has another translation`);
    feature[edit.field] = updated;
    english.set(updated, translated);
  }
for (const { ids, ...values } of plan.set ?? [])
  for (const id of ids) {
    const feature = record(id);
    Object.assign(feature, values);
    if (values.test_reference && !feature.sources.includes(values.test_reference)) feature.sources.push(values.test_reference);
  }
data.dataset_version = `audit-${plan.date}.${plan.layer}`;
data.audited_at = plan.date;
if (plan.accepted_css_property_count) data.accepted_css_property_count = plan.accepted_css_property_count;
data.commit = plan.commit;
data.commit_url = `https://github.com/KoalaFacts/FactsPDF/commit/${plan.commit}`;

// The new layer: runs of strings kept from the previous layer, and every new or rewritten string.
const strings = collectAuditStrings(data) as string[];
const previousIndex = new Map(oldStrings.map((text, index) => [text, index]));
const runs: [number, number, number][] = [];
const changes: string[] = [];
strings.forEach((text, index) => {
  const from = previousIndex.get(text);
  if (from === undefined || translate(text) !== english.get(text)) {
    changes.push(`  [${index}, ${JSON.stringify(english.get(text))}],`);
    return;
  }
  const last = runs.at(-1);
  if (last && last[0] + last[2] === index && last[1] + last[2] === from) last[2]++;
  else runs.push([index, from, 1]);
});
const sourceDigest = sha256(JSON.stringify(strings));
const json = `${JSON.stringify(data, null, 2)}\n`;
const lines: string[] = [];
for (let at = 0; at < runs.length; at += 8)
  lines.push(`  ${runs.slice(at, at + 8).map((run) => `[${run.join(', ')}]`).join(', ')},`);
writeFileSync(join(site, layerFile), `import { englishAudit as prior } from './${previousFile}';

if (prior.length !== ${oldStrings.length}) throw new Error('Reconcile the previous English layer first.');
export const sourceDigest = '${sourceDigest}';

// [first position, first position in the prior layer, length] of each run of unchanged strings.
const runs: ReadonlyArray<readonly [number, number, number]> = [
${lines.join('\n')}
];
const changes: ReadonlyArray<readonly [number, string]> = [
${changes.join('\n')}
];

const layer: string[] = new Array(${strings.length});
for (const [to, from, length] of runs)
  for (let offset = 0; offset < length; offset++) layer[to + offset] = prior[from + offset];
for (const [position, text] of changes) layer[position] = text;
export const englishAudit: readonly string[] = Object.freeze(layer);
for (let position = 0; position < englishAudit.length; position++)
  if (!englishAudit[position]) throw new Error('Incomplete English audit layer.');
`);
writeFileSync(join(site, 'data/compatibility.json'), json);
writeFileSync(join(site, 'src/localisation.ts'), replaceOnce(localisation, previousFile, `audit-english-${plan.layer}.ts`, 'localisation.ts'));
writeFileSync(join(site, 'scripts/validate.ts'), replaceOnce(read('scripts/validate.ts'), sha256(oldJson), sha256(json), 'validate.ts'));
const docs = read('../docs/compatibility-site.md');
writeFileSync(join(site, '../docs/compatibility-site.md'), `${docs.trimEnd()}

${plan.note} Dataset SHA-256:
\`${sha256(json)}\`; English
layer \`site/${layerFile}\`, ordered source-text
SHA-256 \`${sourceDigest}\`.
`);
console.log(`${changes.length} new or rewritten strings, ${strings.length} in all`);
