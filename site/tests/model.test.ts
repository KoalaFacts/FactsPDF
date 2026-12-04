import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { buildRepoReport } from '../scripts/report-source.ts';
import {
  STATUSES,
  validateReport,
  filterFeatures,
  counts,
  safeUrl,
  parseRoute,
  routeHash,
  pageSlice,
  csv,
  formatPct,
} from '../src/model.ts';

const report = validateReport(buildRepoReport());

test('measured report validates against computed score, status counts, product catalog, and uncounted project cases', () => {
  assert.equal(report.schemaVersion, 2);
  assert.equal(report.features.length, report.summary.featuresTotal);
  assert.deepEqual(counts(report.features), report.summary.statusCounts);
  assert.equal(report.product.length, 36);
  assert.equal(report.wptSpecs.length, 68);
  assert.equal(report.projectCases.uncounted, true);
  assert.equal(report.projectCases.cases, 1066);
  assert.ok(report.summary.featuresInScore > 0 && report.summary.featuresNoEffect > 0);
  assert.ok(report.summary.score > 0 && report.summary.score < 1);
  assert.ok(STATUSES.every((s) => typeof report.summary.statusCounts[s] === 'number'));
});

test('no feature marked full has non-passing grammar cases, unexpanded grammar, or WPT failures', () => {
  const fullFeatures = report.features.filter((f: any) => f.status === 'full');
  assert.ok(fullFeatures.length > 0);
  for (const f of fullFeatures) {
    assert.equal(f.differsCount, 0, f.id);
    assert.equal(f.refusedCount, 0, f.id);
    assert.equal(f.blockedCount, 0, f.id);
    assert.equal(f.notGeneratedReasons.length, 0, f.id);
    assert.equal(f.wpt.same, f.wpt.total, f.id);
  }
});

test('corrupted status counts, score drift, unsafe URLs, and counted project cases are rejected', () => {
  const mutators = [
    (d: any) => { d.schemaVersion = 1; },
    (d: any) => { d.features[0].status = 'planned'; },
    (d: any) => { d.features[1].id = d.features[0].id; },
    (d: any) => { d.summary.score += 0.1; },
    (d: any) => { d.summary.statusCounts.full++; },
    (d: any) => { d.projectCases.uncounted = false; },
    (d: any) => { d.product[0].tests = ['../escape.ts']; },
  ];
  for (const mutate of mutators) {
    const copy = structuredClone(report);
    mutate(copy);
    assert.throws(() => validateReport(copy));
  }
});

test('search matches feature IDs, diagnostic codes, and literal strings without regex execution', () => {
  assert.ok(filterFeatures(report.features, { q: 'width' }).some((f: any) => f.id === 'css.width'));
  assert.ok(filterFeatures(report.features, { q: 'FPDF1202' }).length > 0);
  assert.equal(filterFeatures(report.features, { q: '[a+*' }).length, 0);
  assert.ok(filterFeatures(report.features, { q: 'BORDER-STYLE' }).some((f: any) => f.id === 'css.border-style'));
});

test('URL helper permits HTTPS only without credentials', () => {
  assert.equal(safeUrl('javascript:alert(1)'), null);
  assert.equal(safeUrl('data:text/html,<script>'), null);
  assert.equal(safeUrl('//example.com'), null);
  assert.equal(safeUrl('https://a:b@example.com'), null);
  assert.equal(safeUrl('https://github.com/KoalaFacts/FactsPDF'), 'https://github.com/KoalaFacts/FactsPDF');
});

test('shareable route round-trips and normalizes invalid values safely', () => {
  const route = { q: 'width', section: 'features', area: 'css', status: 'partial', feature: 'css.width', page: 2 };
  assert.deepEqual(parseRoute(routeHash(route), report), route);
  const wptRoute = { q: '', section: 'wpt', area: 'all', status: 'all', feature: '', page: 1 };
  assert.deepEqual(parseRoute(routeHash(wptRoute), report), wptRoute);
  const bad = parseRoute('#section=bogus&area=bad&status=green&feature=nope&page=-3', report);
  assert.equal(bad.section, 'features');
  assert.equal(bad.area, 'all');
  assert.equal(bad.status, 'all');
  assert.equal(bad.feature, '');
  assert.equal(bad.page, 1);
});

test('pagination clamps out-of-range pages cleanly', () => {
  const expectedPages = Math.ceil(report.features.length / 25);
  const p = pageSlice(report.features, 999, 25);
  assert.equal(p.page, expectedPages);
  assert.equal(p.totalPages, expectedPages);
  assert.deepEqual(pageSlice([], 5, 25), { page: 1, totalPages: 1, items: [] });
});

test('CSV exports measured fields and neutralizes formula prefixes', () => {
  const f = { ...report.features[0], name: '=HYPERLINK("bad")' };
  const output = csv([f]);
  assert.ok(output.includes("'=HYPERLINK"));
  assert.ok(output.includes(f.id));
  assert.equal(formatPct(0.5), '50.0%');
  assert.equal(formatPct(null), '—');
});

test('ASCII identifier searches remain case-insensitive under Turkish locale', { skip: process.platform === 'win32' }, () => {
  const moduleUrl = new URL('../src/model.ts', import.meta.url).href;
  const script = `import {filterFeatures} from ${JSON.stringify(moduleUrl)}; console.log(JSON.stringify({locale:Intl.DateTimeFormat().resolvedOptions().locale,hits:filterFeatures([{id:'css.width',name:'width',area:'css',status:'partial'}],{q:'WIDTH'}).length}));`;
  const result = JSON.parse(
    execFileSync(process.execPath, ['--input-type=module', '-e', script], {
      encoding: 'utf8',
      env: { ...process.env, LANG: 'tr_TR.UTF-8', LC_ALL: 'tr_TR.UTF-8' },
    }),
  );
  assert.match(result.locale, /^tr/);
  assert.equal(result.hits, 1);
});
