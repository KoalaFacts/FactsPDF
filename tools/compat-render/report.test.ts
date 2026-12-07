import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import {
  buildReportFromDisk,
  computeReport,
  REPORT_SCHEMA_VERSION,
  type GrammarManifestInput,
  type ProductCatalog,
  type Verdict,
  type WptManifestInput,
} from './report.ts';

const REPO_ROOT = resolve(fileURLToPath(new URL('../..', import.meta.url)));

function makeMinimalInputs(): {
  grammarManifest: GrammarManifestInput;
  support: Record<string, boolean>;
  grammarOutcomes: Record<string, Verdict>;
  wptManifest: WptManifestInput;
  wptOutcomes: Record<string, Verdict>;
} {
  return {
    grammarManifest: {
      environment: { chromium: '156.0', pdfjs: '6.4.299', comparator: '7', fonts: 'hash1' },
      versions: { webrefCss: '8.8.1' },
      generatorHash: 'gen1',
      thinning: { maxValuesPerAlternative: 24, maxCombinationsPerProperty: 4, note: 'thin' },
      counts: {
        total: 8,
        byArea: { css: 6, selector: 2 },
        cssStats: { homeOwn: 4, homeGeneric: 2, contexts: 0, total: 6, properties: 3, notGenerated: 1 },
        notGenerated: 2,
      },
      notGenerated: [
        { kind: 'property', name: 'partial-prop', reason: 'unresolved symbol' },
        { kind: 'function', name: 'filter()', reason: 'syntax omitted' },
      ],
      features: {
        'css.alpha': {
          area: 'css',
          kind: 'property',
          alternatives: {
            a1: ['css.alpha/b__a1__1'],
            a2: ['css.alpha/b__a2__1'],
            generic: ['css.alpha/b__generic__inherit', 'css.alpha/b__generic__var'],
          },
        },
        'css.inert-prop': {
          area: 'css',
          kind: 'property',
          alternatives: {
            basic: ['css.inert-prop/b__basic__auto'],
          },
        },
        'css.partial-prop': {
          area: 'css',
          kind: 'property',
          alternatives: {
            own: ['css.partial-prop/b__own__1', 'css.partial-prop/b__own__2'],
            generic: ['css.partial-prop/b__generic__inherit'],
          },
        },
        'selector.::before': {
          area: 'selector',
          kind: 'selector',
          alternatives: {
            basic: ['selector.before/match'],
          },
        },
      },
    },
    support: {
      'css.alpha': true,
      'css.alpha::a1': true,
      'css.alpha::a2': true,
      'css.alpha::generic': true,
      'css.inert-prop': true,
      'css.inert-prop::basic': true,
      'css.partial-prop': true,
      'css.partial-prop::own': true,
      'css.partial-prop::generic': true,
      'selector.::before': true,
      'selector.::before::basic': true,
    },
    grammarOutcomes: {
      'css.alpha/b__a1__1': { outcome: 'same' },
      'css.alpha/b__a2__1': { outcome: 'refused', code: 'FPDF1202', message: 'unsupported unit' },
      // All generic pass, yet generic weighs as ONE alternative (0.33 + 1.0 + 0) / 3? Here 1/3 alts = (1+0+1)/3 = 2/3, not 3/4!
      'css.alpha/b__generic__inherit': { outcome: 'same' },
      'css.alpha/b__generic__var': { outcome: 'same' },
      'css.inert-prop/b__basic__auto': { outcome: 'same', inert: true },
      'css.partial-prop/b__own__1': { outcome: 'same' },
      'css.partial-prop/b__own__2': { outcome: 'same', inert: true },
      'css.partial-prop/b__generic__inherit': { outcome: 'same' },
      'selector.before/match': { outcome: 'differs', ignored: true },
    },
    wptManifest: {
      environment: { chromium: '156.0', pdfjs: '6.4.299', comparator: '7', fonts: 'hash2' },
      wptCommit: 'f86e0e67567fc204f9576937a6be62be508fd87b',
      importerHash: 'imp1',
      counts: {
        discovered: 10,
        imported: 3,
        skippedSupport: 1,
        excludedTotal: 6,
        byKind: { reftest: 3, 'print-reftest': 0, visual: 0 },
        bySpec: { 'css/css-values': { total: 3, reftest: 3, 'print-reftest': 0, visual: 0 } },
      },
      excluded: { javascript: 6 },
      byFeature: {
        'function.filter()': ['wpt/css/css-values/filter-001.html'],
        'css.partial-prop': ['wpt/css/css-values/partial-001.html', 'wpt/css/css-values/partial-002.html'],
      },
      printReftests: [],
      visualTests: [],
    },
    wptOutcomes: {
      'wpt/css/css-values/filter-001.html': { outcome: 'differs' },
      'wpt/css/css-values/partial-001.html': { outcome: 'same' },
      'wpt/css/css-values/partial-002.html': { outcome: 'same', inert: true },
    },
  };
}

test('computeReport implements alternative weighting, inert exclusion, notGenerated blocking, and WPT separation', () => {
  const inputs = makeMinimalInputs();
  const report = computeReport({
    ...inputs,
    product: [],
    projectCases: { uncounted: true, rows: 73, cases: 1062, knownGaps: 226 },
    differPages: new Map([['selector.before__match', { chrome: 1, factspdf: 1 }]]),
    commit: 'abc12345',
  });

  assert.equal(report.schemaVersion, REPORT_SCHEMA_VERSION);
  assert.equal(report.summary.featuresTotal, 5); // 4 generated + function.filter() from notGenerated+WPT
  assert.equal(report.summary.featuresNoEffect, 1); // css.inert-prop has only inert cases
  assert.equal(report.summary.featuresInScore, 4);
  assert.equal(report.summary.featuresUnverified, 1); // function.filter()

  const alpha = report.features.find((f) => f.id === 'css.alpha')!;
  assert.equal(alpha.status, 'partial');
  assert.ok(Math.abs(alpha.passRate! - 2 / 3) < 1e-9, `expected 2/3, got ${alpha.passRate}`);
  assert.equal(alpha.refusals[0].code, 'FPDF1202');

  const inertProp = report.features.find((f) => f.id === 'css.inert-prop')!;
  assert.equal(inertProp.status, 'no-effect');
  assert.equal(inertProp.inScore, false);
  assert.equal(inertProp.passRate, null);

  // css.partial-prop has 100% same on grammar and WPT, yet notGenerated blocks 'full'!
  const partialProp = report.features.find((f) => f.id === 'css.partial-prop')!;
  assert.equal(partialProp.status, 'partial');
  assert.equal(partialProp.passRate, 1);
  assert.deepEqual(partialProp.notGeneratedReasons, ['unresolved symbol']);

  // selector.::before matches support.json without breaking on '::' and attaches differ PNG pages
  const before = report.features.find((f) => f.id === 'selector.::before')!;
  assert.equal(before.supported, true);
  assert.equal(before.status, 'none');
  assert.equal(before.differs[0].ignored, true);
  assert.deepEqual(before.differs[0].pages, { chrome: 1, factspdf: 1 });

  // function.filter() has non-inert WPT differs but 0 grammar cases -> unverified (0 score, counts in score)
  const filterFn = report.features.find((f) => f.id === 'function.filter()')!;
  assert.equal(filterFn.status, 'unverified');
  assert.equal(filterFn.inScore, true);
  assert.equal(filterFn.passRate, 0);
  assert.equal(filterFn.wpt.failedSamples.length, 1);

  // Mean score over 4 in-score features: (2/3 + 1 + 0 + 0) / 4 = 5/12
  assert.ok(Math.abs(report.summary.score - 5 / 12) < 1e-9);
  assert.equal(report.summary.silentDifferences.grammarIgnored, 1);
  assert.equal(report.summary.silentDifferences.wpt, 1);
  assert.equal(report.summary.wpt.nonInertSame, 1);
  assert.equal(report.summary.wpt.nonInertTotal, 2);
});

test('full requires zero WPT failures and blocks on non-same inert cases', () => {
  const inputs = makeMinimalInputs();
  inputs.grammarManifest.notGenerated = [];
  inputs.wptOutcomes['wpt/css/css-values/partial-001.html'] = { outcome: 'refused', code: 'FPDF1201' };

  const blockedByWpt = computeReport({
    ...inputs,
    product: [],
    projectCases: { uncounted: true, rows: 0, cases: 0, knownGaps: 0 },
  });
  const partialProp = blockedByWpt.features.find((f) => f.id === 'css.partial-prop')!;
  assert.equal(partialProp.status, 'partial');

  // Fix WPT to same -> full
  inputs.wptOutcomes['wpt/css/css-values/partial-001.html'] = { outcome: 'same' };
  const promoted = computeReport({
    ...inputs,
    product: [],
    projectCases: { uncounted: true, rows: 0, cases: 0, knownGaps: 0 },
  });
  assert.equal(promoted.features.find((f) => f.id === 'css.partial-prop')!.status, 'full');

  // Break the inert case -> blocks full
  inputs.grammarOutcomes['css.partial-prop/b__own__2'] = { outcome: 'differs', inert: true };
  const blockedByInert = computeReport({
    ...inputs,
    product: [],
    projectCases: { uncounted: true, rows: 0, cases: 0, knownGaps: 0 },
  });
  assert.equal(blockedByInert.features.find((f) => f.id === 'css.partial-prop')!.status, 'partial');
});

test('compat/product.json references only existing repository files', () => {
  const productPath = join(REPO_ROOT, 'compat/product.json');
  const catalog = JSON.parse(readFileSync(productPath, 'utf8')) as ProductCatalog;
  assert.equal(catalog.schemaVersion, 1);
  assert.equal(catalog.items.length, 36);
  const seen = new Set<string>();
  for (const item of catalog.items) {
    assert.ok(!seen.has(item.id), `duplicate product id ${item.id}`);
    seen.add(item.id);
    if (item.workflow) {
      assert.ok(existsSync(join(REPO_ROOT, item.workflow)), `missing workflow path ${item.workflow} for ${item.id}`);
    }
    for (const testPath of item.tests) {
      assert.ok(existsSync(join(REPO_ROOT, testPath)), `missing test path ${testPath} for ${item.id}`);
    }
  }
});

test('buildReportFromDisk builds deterministic compact report over committed repo baselines', () => {
  const opts = {
    baselineDir: join(REPO_ROOT, 'compat/baseline'),
    wptBaselineDir: join(REPO_ROOT, 'compat/baseline/wpt'),
    productPath: join(REPO_ROOT, 'compat/product.json'),
    projectDir: join(REPO_ROOT, 'tests/compat'),
    commit: 'c58029ab',
  };
  const reportA = buildReportFromDisk(opts);
  const reportB = buildReportFromDisk(opts);
  const jsonA = JSON.stringify(reportA);
  const jsonB = JSON.stringify(reportB);

  assert.equal(jsonA, jsonB, 'report output must be deterministic');
  assert.ok(jsonA.length < 5 * 1024 * 1024, `report JSON size ${jsonA.length} exceeds 5 MiB`);
  assert.equal(reportA.summary.grammar.total, 37924);
  assert.equal(reportA.summary.wpt.imported, 23671);
  assert.equal(reportA.product.length, 36);
  assert.equal(reportA.projectCases.cases, 1070);
  assert.equal(reportA.projectCases.uncounted, true);
  assert.equal(reportA.wptSpecs.length, 68);

  // Case-insensitive WPT attachment handles camelCase functions such as rotateX().
  const rotateX = reportA.features.find((f) => f.id === 'function.rotateX()');
  assert.ok(rotateX && rotateX.wpt.total > 0, 'WPT tests for function.rotateX() should attach despite lowercase fragment');

  // Exercise CLI entrypoint via subprocess.
  const tmpDir = mkdtempSync(join(tmpdir(), 'factspdf-report-cli-'));
  try {
    const outFile = join(tmpDir, 'report.json');
    execFileSync(process.execPath, [join(REPO_ROOT, 'tools/compat-render/report.ts'), '--out', outFile, '--commit', 'c58029ab'], {
      cwd: REPO_ROOT,
    });
    assert.ok(existsSync(outFile));
    const parsed = JSON.parse(readFileSync(outFile, 'utf8'));
    assert.equal(parsed.summary.featuresTotal, reportA.summary.featuresTotal);
  } finally {
    rmSync(tmpDir, { recursive: true, force: true });
  }
});
