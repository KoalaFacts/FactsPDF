import { existsSync, mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { parseArgs } from 'node:util';
import { generateGrammarSuite, type GrammarManifest } from './grammar/generate.ts';
import type { Outcome, Verdict } from './judge.ts';
import type { MergeCounts, ShardEnvironment, ShardOutput } from './merge.ts';
import { importWptSuite, type WptManifest } from './wpt/import.ts';

export interface ApprovedRegression {
  from: Outcome;
  to: Outcome;
  reason: string;
}

export interface BaselineShard {
  environment: ShardEnvironment;
  outcomes: Record<string, Verdict>;
}

const OUTCOME_RANK: Record<Outcome, number> = {
  same: 4,
  refused: 3,
  differs: 2,
  timeout: 1,
  crash: 0,
  'no judge': -1,
};

export function outcomeRank(verdict: Verdict): number {
  return OUTCOME_RANK[verdict.outcome] ?? -1;
}

export function wptShardFileForCase(name: string): string {
  const rel = name.startsWith('wpt/') ? name.slice('wpt/'.length) : name;
  if (rel.startsWith('html/')) return 'html.json';
  if (rel.startsWith('css/')) {
    const spec = rel.slice('css/'.length).split('/')[0] ?? '';
    if (spec === 'CSS2') return 'css-css2.json';
    const normalized = spec.replace(/^css-/i, '').toLowerCase();
    const ch = normalized.slice(0, 1);
    if (ch >= 'a' && ch <= 'c') return 'css-a-c.json';
    if (ch >= 'd' && ch <= 'f') return 'css-d-f.json';
    if (ch >= 'g' && ch <= 'l') return 'css-g-l.json';
    if (ch >= 'm' && ch <= 'r') return 'css-m-r.json';
    if (ch >= 's' && ch <= 't') return 'css-s-t.json';
    if (ch >= 'u' && ch <= 'z') return 'css-u-z.json';
    return 'css-other.json';
  }
  return 'other.json';
}

export function shardFileForCase(name: string): string {
  if (name.startsWith('wpt/')) return wptShardFileForCase(name);
  if (name.startsWith('atrule.')) return 'atrule.json';
  if (name.startsWith('selector.')) return 'selector.json';
  if (name.startsWith('function.')) return 'function.json';
  if (name.startsWith('html.')) return 'html.json';
  if (name.startsWith('attr.')) return 'attr.json';
  if (name.startsWith('script.')) return 'script.json';
  if (name.startsWith('css.')) {
    const ch = name.slice(4, 5).toLowerCase();
    if (ch >= 'a' && ch <= 'c') return 'css-a-c.json';
    if (ch >= 'd' && ch <= 'g') return 'css-d-g.json';
    if (ch >= 'h' && ch <= 'o') return 'css-h-o.json';
    if (ch >= 'p' && ch <= 's') return 'css-p-s.json';
    return 'css-t-z.json';
  }
  return 'other.json';
}

function sameEnvironment(a: ShardEnvironment, b: ShardEnvironment): boolean {
  return (
    a.chromium === b.chromium &&
    a.pdfjs === b.pdfjs &&
    a.comparator === b.comparator &&
    a.fonts === b.fonts
  );
}

function sameVerdictShape(a: Verdict, b: Verdict): boolean {
  return (
    a.outcome === b.outcome &&
    a.code === b.code &&
    Boolean(a.inert) === Boolean(b.inert) &&
    Boolean(a.ignored) === Boolean(b.ignored) &&
    a.blocked === b.blocked
  );
}

export function collectShardOutcomes(
  shards: readonly ShardOutput[],
  expectedCaseNames?: readonly string[],
): {
  environment: ShardEnvironment | undefined;
  outcomes: Map<string, Verdict>;
  counts: MergeCounts;
  problems: string[];
} {
  const outcomes = new Map<string, Verdict>();
  const problems: string[] = [];
  const counts: MergeCounts = {
    total: 0,
    same: 0,
    differs: 0,
    refused: 0,
    crash: 0,
    timeout: 0,
    noJudge: 0,
    inert: 0,
    ignored: 0,
    blocked: 0,
  };

  if (shards.length === 0) {
    problems.push('No shard outcome files found.');
    return { environment: undefined, outcomes, counts, problems };
  }

  const environment = shards[0].environment;
  for (let i = 1; i < shards.length; i++) {
    if (!sameEnvironment(environment, shards[i].environment)) {
      problems.push(`Environment mismatch between shard 0 and shard ${i}.`);
    }
  }

  const expectedSet = expectedCaseNames ? new Set(expectedCaseNames) : undefined;
  for (const shard of shards) {
    for (const [name, verdict] of Object.entries(shard.outcomes)) {
      if (outcomes.has(name)) {
        problems.push(`Duplicate case across shards: ${name}`);
        continue;
      }
      if (expectedSet && !expectedSet.has(name)) {
        problems.push(`Unexpected case not in grammar suite: ${name}`);
      }
      outcomes.set(name, verdict);
      counts.total++;
      switch (verdict.outcome) {
        case 'same':
          counts.same++;
          break;
        case 'differs':
          counts.differs++;
          break;
        case 'refused':
          counts.refused++;
          break;
        case 'crash':
          counts.crash++;
          problems.push(`${name}: crash${verdict.message ? ` (${verdict.message})` : ''}`);
          break;
        case 'timeout':
          counts.timeout++;
          problems.push(`${name}: timeout`);
          break;
        case 'no judge':
          counts.noJudge++;
          break;
      }
      if (verdict.inert) counts.inert++;
      if (verdict.ignored) counts.ignored++;
      if (verdict.blocked !== undefined) counts.blocked++;
    }
  }

  if (expectedCaseNames) {
    for (const name of expectedCaseNames) {
      if (!outcomes.has(name)) {
        problems.push(`Missing case from shard outputs: ${name}`);
      }
    }
  }

  if (counts.total > 0 && counts.noJudge * 1000 > counts.total) {
    const pct = ((counts.noJudge / counts.total) * 100).toFixed(3);
    problems.push(`no judge rate ${pct}% (${counts.noJudge}/${counts.total}) exceeds 0.1% limit`);
  }

  return { environment, outcomes, counts, problems };
}

/** Every case whose verdict is not the committed one, the ones that got worse first. */
export function checkBaselineMatch(
  actual: ReadonlyMap<string, Verdict>,
  baseline: ReadonlyMap<string, Verdict>,
): string[] {
  const worse: string[] = [];
  const problems: string[] = [];
  for (const [name, verdict] of actual) {
    const expected = baseline.get(name);
    if (!expected) {
      problems.push(`${name}: missing from committed baseline (found ${verdict.outcome})`);
      continue;
    }
    if (!sameVerdictShape(verdict, expected)) {
      const actualDesc = verdict.code ? `${verdict.outcome} (${verdict.code})` : verdict.outcome;
      const baseDesc = expected.code ? `${expected.outcome} (${expected.code})` : expected.outcome;
      const list = outcomeRank(verdict) < outcomeRank(expected) ? worse : problems;
      list.push(`${name}: engine produced ${actualDesc}, baseline has ${baseDesc}`);
    }
  }
  for (const name of baseline.keys()) {
    if (!actual.has(name)) {
      problems.push(`${name}: present in baseline but missing from actual outcomes`);
    }
  }
  return [...worse, ...problems];
}

export function checkRegressions(
  actual: ReadonlyMap<string, Verdict>,
  base: ReadonlyMap<string, Verdict>,
  regressions: Readonly<Record<string, ApprovedRegression>>,
): string[] {
  const problems: string[] = [];
  const used = new Set<string>();

  for (const [name, verdict] of actual) {
    if (verdict.outcome === 'crash' || verdict.outcome === 'timeout') {
      problems.push(`${name}: ${verdict.outcome} is never allowed`);
      continue;
    }
    const prev = base.get(name);
    if (!prev) continue;
    if (verdict.outcome === 'no judge' || prev.outcome === 'no judge') continue;

    if (outcomeRank(verdict) < outcomeRank(prev)) {
      const entry = regressions[name];
      if (!entry) {
        problems.push(`${name}: regressed ${prev.outcome} -> ${verdict.outcome} without approval in regressions.json`);
      } else if (entry.from !== prev.outcome || entry.to !== verdict.outcome || entry.reason.trim().length === 0) {
        problems.push(`${name}: regression entry (${entry.from} -> ${entry.to}) does not match (${prev.outcome} -> ${verdict.outcome}) with non-empty reason`);
      } else {
        used.add(name);
      }
    }
  }

  for (const name of Object.keys(regressions)) {
    if (!used.has(name)) {
      problems.push(`${name}: unused regression approval in regressions.json`);
    }
  }
  return problems;
}

/**
 * The approvals this change adds. One the base already has was spent when it merged: it neither
 * approves a new regression nor counts as unused.
 */
export function newApprovals(
  regressions: Readonly<Record<string, ApprovedRegression>>,
  base: Readonly<Record<string, ApprovedRegression>>,
): Record<string, ApprovedRegression> {
  return Object.fromEntries(
    Object.entries(regressions).filter(([name, entry]) => {
      const spent = base[name];
      return !spent || spent.from !== entry.from || spent.to !== entry.to || spent.reason !== entry.reason;
    }),
  );
}

export function filterRegressionsForSuite(
  regressions: Readonly<Record<string, ApprovedRegression>>,
  suite: 'grammar' | 'wpt',
): Record<string, ApprovedRegression> {
  const filtered: Record<string, ApprovedRegression> = {};
  for (const [key, entry] of Object.entries(regressions)) {
    const isWpt = key.startsWith('wpt/');
    if ((suite === 'wpt') === isWpt) {
      filtered[key] = entry;
    }
  }
  return filtered;
}

export function writeShardedBaseline(
  dir: string,
  environment: ShardEnvironment,
  outcomes: ReadonlyMap<string, Verdict>,
  manifest?: GrammarManifest | WptManifest,
  support?: Readonly<Record<string, boolean>>,
): string[] {
  mkdirSync(dir, { recursive: true });
  const grouped = new Map<string, Record<string, Verdict>>();
  for (const name of [...outcomes.keys()].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0))) {
    const file = shardFileForCase(name);
    let rec = grouped.get(file);
    if (!rec) {
      rec = {};
      grouped.set(file, rec);
    }
    rec[name] = outcomes.get(name)!;
  }

  for (const existing of readdirSync(dir)) {
    if (
      existing.endsWith('.json') &&
      existing !== 'manifest.json' &&
      existing !== 'support.json' &&
      existing !== 'regressions.json' &&
      !grouped.has(existing)
    ) {
      rmSync(join(dir, existing), { force: true });
    }
  }

  const written: string[] = [];
  for (const file of [...grouped.keys()].sort()) {
    const payload: BaselineShard = { environment, outcomes: grouped.get(file)! };
    writeFileSync(join(dir, file), `${JSON.stringify(payload, null, 2)}\n`, 'utf8');
    written.push(file);
  }
  if (manifest) {
    writeFileSync(join(dir, 'manifest.json'), `${JSON.stringify({ environment, ...manifest }, null, 2)}\n`, 'utf8');
    written.push('manifest.json');
  }
  if (support) {
    writeFileSync(join(dir, 'support.json'), `${JSON.stringify(support, null, 2)}\n`, 'utf8');
    written.push('support.json');
  }
  return written;
}

export function readShardedBaseline(dir: string): {
  environment: ShardEnvironment | undefined;
  outcomes: Map<string, Verdict>;
} {
  if (!existsSync(dir)) return { environment: undefined, outcomes: new Map() };
  const files = readdirSync(dir)
    .filter((f) => f.endsWith('.json') && f !== 'manifest.json' && f !== 'support.json' && f !== 'regressions.json')
    .sort();
  const outcomes = new Map<string, Verdict>();
  let environment: ShardEnvironment | undefined;

  for (const file of files) {
    const parsed = JSON.parse(readFileSync(join(dir, file), 'utf8')) as BaselineShard;
    if (!environment) environment = parsed.environment;
    else if (!sameEnvironment(environment, parsed.environment)) {
      throw new Error(`Baseline file ${file} environment mismatches previous shards.`);
    }
    for (const [name, verdict] of Object.entries(parsed.outcomes)) {
      if (outcomes.has(name)) throw new Error(`Duplicate case ${name} in baseline shard ${file}`);
      outcomes.set(name, verdict);
    }
  }
  return { environment, outcomes };
}

export function readRequiredShardedBaseline(
  dir: string,
  flag = 'Baseline',
): {
  environment: ShardEnvironment;
  outcomes: Map<string, Verdict>;
} {
  if (!existsSync(dir)) {
    throw new Error(`${flag} directory does not exist: ${dir}`);
  }
  const data = readShardedBaseline(dir);
  if (!data.environment || data.outcomes.size === 0) {
    throw new Error(`${flag} directory contains no baseline outcome shards: ${dir}`);
  }
  return { environment: data.environment, outcomes: data.outcomes };
}

if (import.meta.main) {
  const { values, positionals } = parseArgs({
    allowPositionals: true,
    options: {
      baseline: { type: 'string' },
      base: { type: 'string' },
      regressions: { type: 'string' },
      'base-regressions': { type: 'string' },
      write: { type: 'string' },
      suite: { type: 'string' },
      wpt: { type: 'string' },
      'only-present': { type: 'boolean' },
    },
  });

  if (positionals.length !== 1) {
    throw new Error(
      'Usage: node baseline.ts <out-dir> [--suite grammar|wpt] [--wpt <dir>] [--baseline <dir>] [--base <dir>] [--regressions <file>] [--base-regressions <file>] [--write <dir>] [--only-present]',
    );
  }

  const suite = values.suite ?? 'grammar';
  if (suite !== 'grammar' && suite !== 'wpt') {
    throw new Error(`Invalid --suite '${suite}', expected 'grammar' or 'wpt'.`);
  }

  const outDir = resolve(positionals[0]);
  const shardFiles = readdirSync(outDir)
    .filter((file) => /^outcomes-\d+\.json$/.test(file))
    .sort((a, b) => a.localeCompare(b, undefined, { numeric: true }));
  const shards: ShardOutput[] = shardFiles.map((file) => JSON.parse(readFileSync(join(outDir, file), 'utf8')));

  let expectedNames: string[] | undefined;
  if (!values['only-present']) {
    if (suite === 'wpt') {
      if (!values.wpt) throw new Error('--wpt is required for --suite wpt unless --only-present is set.');
      const imported = importWptSuite(resolve(values.wpt));
      expectedNames = imported.cases.map((c) => c.name);
    } else {
      const generated = await generateGrammarSuite();
      expectedNames = generated.cases.map((c) => c.name);
    }
  }

  const collected = collectShardOutcomes(shards, expectedNames);
  const c = collected.counts;
  console.log(
    `Merged ${c.total} ${suite} cases across ${shardFiles.length} shard(s): same=${c.same}, differs=${c.differs}, refused=${c.refused}, crash=${c.crash}, timeout=${c.timeout}, no judge=${c.noJudge}; inert=${c.inert}, ignored=${c.ignored}, blocked=${c.blocked}`,
  );

  const problems = [...collected.problems];
  let mismatches: string[] = [];
  const manifestPath = join(outDir, 'manifest.json');
  const supportPath = join(outDir, 'support.json');
  const manifest = existsSync(manifestPath)
    ? (JSON.parse(readFileSync(manifestPath, 'utf8')) as GrammarManifest | WptManifest)
    : undefined;
  const support = existsSync(supportPath) ? (JSON.parse(readFileSync(supportPath, 'utf8')) as Record<string, boolean>) : undefined;

  if (values.baseline) {
    const baseData = readRequiredShardedBaseline(resolve(values.baseline), '--baseline');
    if (collected.environment && !sameEnvironment(baseData.environment, collected.environment)) {
      problems.push('Committed baseline environment does not match current run environment.');
    }
    mismatches = checkBaselineMatch(collected.outcomes, baseData.outcomes);
  }

  if (values.base) {
    const mergeBase = readRequiredShardedBaseline(resolve(values.base), '--base');
    const regFile = values.regressions ? resolve(values.regressions) : undefined;
    const rawRegMap =
      regFile && existsSync(regFile)
        ? (JSON.parse(readFileSync(regFile, 'utf8')) as Record<string, ApprovedRegression>)
        : {};
    const spentRegMap = values['base-regressions']
      ? (JSON.parse(readFileSync(resolve(values['base-regressions']), 'utf8')) as Record<string, ApprovedRegression>)
      : {};
    const regMap = filterRegressionsForSuite(newApprovals(rawRegMap, spentRegMap), suite);
    problems.push(...checkRegressions(collected.outcomes, mergeBase.outcomes, regMap));
  }

  if (values.write && problems.length === 0 && mismatches.length === 0 && collected.environment) {
    const written = writeShardedBaseline(resolve(values.write), collected.environment, collected.outcomes, manifest, support);
    console.log(`Wrote sharded baseline (${written.length} files) to ${resolve(values.write)}`);
  }

  // Regressions and broken runs come first and in full: they need a fix or an approval. A stale
  // baseline only needs syncing, and its long list must not hide them.
  if (problems.length > 0) {
    console.error(`${problems.length} problem(s) to fix, or to approve in compat/regressions.json:`);
    for (const p of problems) console.error(p);
  }
  if (mismatches.length > 0) {
    console.error(`${mismatches.length} case(s) differ from the committed baseline, worse ones first:`);
    for (const p of mismatches.slice(0, 100)) console.error(p);
    if (mismatches.length > 100) console.error(`...and ${mismatches.length - 100} more.`);
    console.error('To commit this run\'s baseline: node tools/compat-render/sync-baseline.ts (needs gh, from the pull request branch).');
  }
  if (problems.length > 0 || mismatches.length > 0) process.exitCode = 1;
}
