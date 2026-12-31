import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';
import {
  checkBaselineMatch,
  checkRegressions,
  collectShardOutcomes,
  filterRegressionsForSuite,
  newApprovals,
  outcomeRank,
  readRequiredShardedBaseline,
  readShardedBaseline,
  shardFileForCase,
  writeShardedBaseline,
} from './baseline.ts';
import type { Verdict } from './judge.ts';
import type { ShardEnvironment } from './merge.ts';

const ENV: ShardEnvironment = { chromium: '156.0', pdfjs: '6.4', comparator: '4', fonts: 'abc' };
const v = (outcome: Verdict['outcome'], code?: string): Verdict => ({ outcome, ...(code ? { code } : {}) });

test('outcome precedence ranks same > refused > differs > timeout > crash', () => {
  assert.ok(outcomeRank(v('same')) > outcomeRank(v('refused', 'FPDF1202')));
  assert.ok(outcomeRank(v('refused', 'FPDF1202')) > outcomeRank(v('differs')));
  assert.ok(outcomeRank(v('differs')) > outcomeRank(v('timeout')));
  assert.ok(outcomeRank(v('timeout')) > outcomeRank(v('crash')));
});

test('sharded baseline round-trips across area files', () => {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-baseline-test-'));
  try {
    const map = new Map<string, Verdict>([
      ['css.align-content/a', v('same')],
      ['css.gap/b', v('refused', 'FPDF1202')],
      ['css.z-index/c', v('differs')],
      ['script.arabic/sample', v('refused', 'FPDF1305')],
      ['html.p/basic', v('same')],
    ]);
    assert.equal(shardFileForCase('css.align-content/a'), 'css-a-c.json');
    assert.equal(shardFileForCase('script.arabic/sample'), 'script.json');
    const files = writeShardedBaseline(dir, ENV, map);
    assert.ok(files.includes('css-a-c.json'));
    assert.ok(files.includes('script.json'));
    const readBack = readShardedBaseline(dir);
    assert.deepEqual(readBack.environment, ENV);
    assert.deepEqual([...readBack.outcomes.entries()], [...map.entries()].sort((a, b) => (a[0] < b[0] ? -1 : 1)));
    assert.deepEqual(checkBaselineMatch(map, readBack.outcomes), []);

    // Rewriting with fewer areas removes obsolete outcome shard files while preserving metadata.
    writeFileSync(join(dir, 'regressions.json'), '{}\n', 'utf8');
    writeShardedBaseline(dir, ENV, new Map([['css.align-content/a', v('same')]]));
    const rewritten = readShardedBaseline(dir);
    assert.deepEqual([...rewritten.outcomes.entries()], [['css.align-content/a', v('same')]]);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('regression gate rejects unapproved worsening, allows approved non-fatal worsening, and blocks crash/unused entries', () => {
  const base = new Map<string, Verdict>([
    ['css.a/1', v('same')],
    ['css.b/1', v('same')],
    ['css.c/1', v('differs')],
  ]);
  const worse = new Map<string, Verdict>([
    ['css.a/1', v('refused', 'FPDF1202')],
    ['css.b/1', v('differs')],
    ['css.c/1', v('same')],
  ]);

  assert.equal(checkBaselineMatch(worse, base).length, 3);
  const unapproved = checkRegressions(worse, base, {});
  assert.equal(unapproved.length, 2);

  const approved = checkRegressions(worse, base, {
    'css.a/1': { from: 'same', to: 'refused', reason: 'explicitly refused' },
    'css.b/1': { from: 'same', to: 'differs', reason: 'known silent delta' },
  });
  assert.deepEqual(approved, []);

  const unused = checkRegressions(base, base, {
    'css.a/1': { from: 'same', to: 'refused', reason: 'stale entry' },
  });
  assert.equal(unused.length, 1);

  const crashRun = new Map<string, Verdict>([['css.a/1', v('crash')]]);
  const crashProblems = checkRegressions(crashRun, base, {
    'css.a/1': { from: 'same', to: 'crash', reason: 'cannot waive crash' },
  });
  assert.ok(crashProblems.some((p) => p.includes('crash is never allowed')));
});

test('an approval the base already has is spent: it approves nothing and is not unused', () => {
  const spent = { 'css.a/1': { from: 'same', to: 'refused', reason: 'merged earlier' } } as const;
  const base = new Map<string, Verdict>([['css.a/1', v('refused', 'FPDF1202')]]);
  assert.deepEqual(checkRegressions(base, base, newApprovals(spent, spent)), []);
  const recovered = new Map<string, Verdict>([['css.a/1', v('same')]]);
  assert.equal(checkRegressions(base, recovered, newApprovals(spent, spent)).length, 1, 'a second regression needs its own approval');
  const renewed = { 'css.a/1': { from: 'same', to: 'refused', reason: 'refused again, on purpose' } } as const;
  assert.deepEqual(checkRegressions(base, recovered, newApprovals(renewed, spent)), []);
});

test('baseline mismatches list the cases that got worse first', () => {
  const base = new Map<string, Verdict>([['a', v('refused', 'FPDF1202')], ['z', v('same')]]);
  const run = new Map<string, Verdict>([['a', v('same')], ['z', v('differs')]]);
  const [first, second] = checkBaselineMatch(run, base);
  assert.match(first, /^z:/);
  assert.match(second, /^a:/);
});

test('collectShardOutcomes rejects duplicates, missing cases, crashes, and >0.1% no judge', () => {
  const res = collectShardOutcomes(
    [
      { environment: ENV, outcomes: { a: v('same'), b: v('no judge') } },
    ],
    ['a', 'b', 'c'],
  );
  assert.ok(res.problems.some((p) => p.includes('Missing case')));
  assert.ok(res.problems.some((p) => p.includes('no judge rate')));
});

test('readRequiredShardedBaseline and CLI reject missing or empty comparison baseline', () => {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-baseline-req-'));
  try {
    const missingDir = join(dir, 'does-not-exist');
    const emptyDir = join(dir, 'empty');
    mkdirSync(emptyDir, { recursive: true });
    assert.throws(() => readRequiredShardedBaseline(missingDir, '--base'), /does not exist/);
    assert.throws(() => readRequiredShardedBaseline(emptyDir, '--base'), /no baseline outcome shards/);

    const outDir = join(dir, 'out');
    mkdirSync(outDir, { recursive: true });
    writeFileSync(
      join(outDir, 'outcomes-1.json'),
      JSON.stringify({ environment: ENV, outcomes: { a: v('differs') } }),
      'utf8',
    );
    assert.throws(
      () =>
        execFileSync(
          process.execPath,
          [fileURLToPath(new URL('./baseline.ts', import.meta.url)), outDir, '--only-present', '--base', missingDir],
          { encoding: 'utf8', stdio: 'pipe' },
        ),
      /does not exist/,
    );
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('CLI validates --base before --write even when targeting the same directory', () => {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-baseline-write-'));
  try {
    const baseDir = join(dir, 'base');
    writeShardedBaseline(baseDir, ENV, new Map([['css.color/a', v('same')]]));
    const outDir = join(dir, 'out');
    mkdirSync(outDir, { recursive: true });
    writeFileSync(
      join(outDir, 'outcomes-1.json'),
      JSON.stringify({ environment: ENV, outcomes: { 'css.color/a': v('differs') } }),
      'utf8',
    );
    assert.throws(() =>
      execFileSync(
        process.execPath,
        [fileURLToPath(new URL('./baseline.ts', import.meta.url)), outDir, '--only-present', '--base', baseDir, '--write', baseDir],
        { encoding: 'utf8', stdio: 'pipe' },
      ),
    );
    const after = readShardedBaseline(baseDir);
    assert.equal(after.outcomes.get('css.color/a')?.outcome, 'same');
    assert.ok(readFileSync(join(baseDir, shardFileForCase('css.color/a')), 'utf8').includes('"same"'));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('WPT shard buckets and suite-scoped regression filtering keep grammar and WPT separate', () => {
  assert.equal(shardFileForCase('wpt/css/CSS2/normal-flow/a.xht'), 'css-css2.json');
  assert.equal(shardFileForCase('wpt/css/css-align/a.html'), 'css-a-c.json');
  assert.equal(shardFileForCase('wpt/css/css-flexbox/b.html'), 'css-d-f.json');
  assert.equal(shardFileForCase('wpt/css/css-grid/c.html'), 'css-g-l.json');
  assert.equal(shardFileForCase('wpt/css/css-page/d.html'), 'css-m-r.json');
  assert.equal(shardFileForCase('wpt/css/css-tables/e.html'), 'css-s-t.json');
  assert.equal(shardFileForCase('wpt/css/css-values/f.html'), 'css-u-z.json');
  assert.equal(shardFileForCase('wpt/html/rendering/g.html'), 'html.json');

  const combined = {
    'css.gap/basic': { from: 'same' as const, to: 'differs' as const, reason: 'grammar note' },
    'wpt/css/css-flexbox/gap.html': { from: 'same' as const, to: 'refused' as const, reason: 'wpt note' },
  };
  assert.deepEqual(Object.keys(filterRegressionsForSuite(combined, 'grammar')), ['css.gap/basic']);
  assert.deepEqual(Object.keys(filterRegressionsForSuite(combined, 'wpt')), ['wpt/css/css-flexbox/gap.html']);
});
