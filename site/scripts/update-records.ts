// Applies reviewed edits to Can I Render records: the source text and its English together, the snapshot identity
// and every digest that binds them. The totals in tests/model.test.ts stay by hand.
//
//   node scripts/update-records.ts <edits.json>
//
// {
//   "snapshot": "cell-overflow",               names the dataset version
//   "date": "2026-12-01", "commit": "<sha>",   the audit, also written to each edited record
//   "accepted_css_property_count": 419,        only when it changes
//   "note": "one sentence for docs/compatibility-site.md",
//   "edits": [{ "ids": ["css.overflow"], "field": "limitations", "source": ["from", "to"], "english": ["from", "to"] }],
//   "set": [{ "ids": ["css.overflow"], "status": "partial", "test_reference": "https://...", "failure_code": "..." }]
// }
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { collectAuditStrings, prepareTranslations } from '../src/localisation.ts';

interface Edit { ids: string[]; field: 'feature' | 'scope' | 'limitations'; source: [string, string]; english: [string, string] }
interface Plan {
  snapshot: string; date: string; commit: string; note: string; edits?: Edit[]; accepted_css_property_count?: number;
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
if (!/^[a-z0-9-]+$/.test(plan.snapshot) || !/^[0-9a-f]{40}$/.test(plan.commit) || !/^\d{4}-\d{2}-\d{2}$/.test(plan.date))
  throw new Error('snapshot, commit and date are required');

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
data.dataset_version = `audit-${plan.date}.${plan.snapshot}`;
data.audited_at = plan.date;
if (plan.accepted_css_property_count) data.accepted_css_property_count = plan.accepted_css_property_count;
data.commit = plan.commit;
data.commit_url = `https://github.com/KoalaFacts/FactsPDF/commit/${plan.commit}`;

const strings = collectAuditStrings(data) as string[];
const sourceDigest = sha256(JSON.stringify(strings));
const json = `${JSON.stringify(data, null, 2)}\n`;
const header = read('src/audit-english.ts').split('export const sourceDigest')[0];
writeFileSync(join(site, 'src/audit-english.ts'), `${header}export const sourceDigest = '${sourceDigest}';

export const englishAudit: readonly string[] = Object.freeze([
${strings.map((text) => `  ${JSON.stringify(english.get(text))},`).join('\n')}
]);
`);
writeFileSync(join(site, 'data/compatibility.json'), json);
writeFileSync(join(site, 'scripts/validate.ts'), replaceOnce(read('scripts/validate.ts'), sha256(oldJson), sha256(json), 'validate.ts'));
const docs = read('../docs/compatibility-site.md');
writeFileSync(join(site, '../docs/compatibility-site.md'), `${docs.trimEnd()}

${plan.note} Dataset SHA-256:
\`${sha256(json)}\`; ordered
source-text SHA-256 \`${sourceDigest}\`.
`);
console.log(`${strings.filter((text) => !oldStrings.includes(text)).length} new or rewritten strings, ${strings.length} in all`);
