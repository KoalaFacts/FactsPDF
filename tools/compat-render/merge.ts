import { mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { parseArgs } from 'node:util';
import { readCases } from './cases.ts';
import { checkGaps, checkStatuses, isPassing, type Gap } from './gaps.ts';
import type { Outcome, Verdict } from './judge.ts';

export interface ShardEnvironment {
  chromium: string;
  pdfjs: string;
  comparator: string;
  fonts: string;
}

export interface ShardOutput {
  environment: ShardEnvironment;
  outcomes: Record<string, Verdict>;
}

export interface MergeCounts {
  total: number;
  same: number;
  differs: number;
  refused: number;
  crash: number;
  timeout: number;
  noJudge: number;
  inert: number;
  ignored: number;
  blocked: number;
}

export interface MergeResult {
  environment: ShardEnvironment | undefined;
  outcomes: Map<string, Verdict>;
  counts: MergeCounts;
  problems: string[];
}

function emptyCounts(): MergeCounts {
  return {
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
}

function countOutcome(counts: MergeCounts, outcome: Outcome, verdict: Verdict): void {
  counts.total++;
  switch (outcome) {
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
      break;
    case 'timeout':
      counts.timeout++;
      break;
    case 'no judge':
      counts.noJudge++;
      break;
  }
  if (verdict.inert) counts.inert++;
  if (verdict.ignored) counts.ignored++;
  if (verdict.blocked !== undefined) counts.blocked++;
}

function sameEnvironment(a: ShardEnvironment, b: ShardEnvironment): boolean {
  return (
    a.chromium === b.chromium &&
    a.pdfjs === b.pdfjs &&
    a.comparator === b.comparator &&
    a.fonts === b.fonts
  );
}

export function mergeShardOutputs(
  shards: readonly ShardOutput[],
  expectedCaseNames: readonly string[],
  gaps: Readonly<Record<string, Gap>>,
  statuses: ReadonlyMap<string, string>,
  options: { checkGapsAndStatuses?: boolean } = {},
): MergeResult {
  const counts = emptyCounts();
  const outcomes = new Map<string, Verdict>();
  const problems: string[] = [];

  if (shards.length === 0) {
    problems.push('No shard outcome files found.');
    return { environment: undefined, outcomes, counts, problems };
  }

  const environment = shards[0].environment;
  for (let i = 1; i < shards.length; i++) {
    if (!sameEnvironment(environment, shards[i].environment)) {
      problems.push(
        `Environment mismatch between shard 0 (${JSON.stringify(environment)}) and shard ${i} (${JSON.stringify(shards[i].environment)}).`,
      );
    }
  }

  const expectedSet = new Set(expectedCaseNames);
  for (const shard of shards) {
    for (const [name, verdict] of Object.entries(shard.outcomes)) {
      if (outcomes.has(name)) {
        problems.push(`Duplicate case across shards: ${name}`);
        continue;
      }
      if (!expectedSet.has(name)) {
        problems.push(`Unexpected case not in cases folder: ${name}`);
      }
      outcomes.set(name, verdict);
      countOutcome(counts, verdict.outcome, verdict);
    }
  }

  for (const name of expectedCaseNames) {
    if (!outcomes.has(name)) {
      problems.push(`Missing case from shard outputs: ${name}`);
    }
  }

  if (counts.total > 0 && counts.noJudge * 1000 > counts.total) {
    const pct = ((counts.noJudge / counts.total) * 100).toFixed(3);
    problems.push(`no judge rate ${pct}% (${counts.noJudge}/${counts.total}) exceeds 0.1% limit`);
  }

  if (options.checkGapsAndStatuses !== false) {
    problems.push(...checkGaps(outcomes, gaps), ...checkStatuses(outcomes, statuses));
  } else {
    for (const [name, verdict] of outcomes) {
      if (verdict.outcome === 'crash' || verdict.outcome === 'timeout') {
        problems.push(`${name}: ${verdict.outcome}${verdict.message ? ` (${verdict.message})` : ''}`);
      }
    }
  }

  return { environment, outcomes, counts, problems };
}

function normalizeGap(raw: { outcome: string; code?: string; reason: string }): Gap {
  if (/^FPDF\d{4}$/.test(raw.outcome)) {
    return { outcome: 'refused', code: raw.outcome, reason: raw.reason };
  }
  return {
    outcome: raw.outcome as Outcome,
    ...(raw.code !== undefined ? { code: raw.code } : {}),
    reason: raw.reason,
  };
}

if (import.meta.main) {
  const { values, positionals } = parseArgs({
    allowPositionals: true,
    options: { 'update-gaps': { type: 'boolean' } },
  });
  if (positionals.length !== 1) throw new Error('Usage: node merge.ts <out-folder> [--update-gaps]');

  const outFolder = resolve(positionals[0]);
  const root = resolve(import.meta.dirname, '../..');
  const casesFolder = join(root, 'tests/compat');
  const expectedCases = readCases(casesFolder).map((c) => c.name);
  const shardFiles = readdirSync(outFolder)
    .filter((file) => /^outcomes-\d+\.json$/.test(file))
    .sort((a, b) => a.localeCompare(b, undefined, { numeric: true }));

  const shards: ShardOutput[] = shardFiles.map((file) => JSON.parse(readFileSync(join(outFolder, file), 'utf8')));

  const gapsFile = join(casesFolder, 'known-gaps.json');
  const rawGaps = JSON.parse(readFileSync(gapsFile, 'utf8')) as Record<
    string,
    { outcome: string; code?: string; reason: string }
  >;
  const existingGaps: Record<string, Gap> = {};
  for (const [name, entry] of Object.entries(rawGaps)) {
    existingGaps[name] = normalizeGap(entry);
  }

  const snapshot = JSON.parse(readFileSync(join(root, 'site/data/compatibility.json'), 'utf8')) as {
    features: { id: string; status: string }[];
  };
  const statuses = new Map<string, string>(snapshot.features.map((row) => [row.id, row.status]));

  const updateMode = Boolean(values['update-gaps']);
  const result = mergeShardOutputs(shards, expectedCases, existingGaps, statuses, {
    checkGapsAndStatuses: !updateMode,
  });

  const c = result.counts;
  console.log(
    `Merged ${c.total} cases across ${shardFiles.length} shard(s): same=${c.same}, differs=${c.differs}, refused=${c.refused}, crash=${c.crash}, timeout=${c.timeout}, no judge=${c.noJudge}; inert=${c.inert}, ignored=${c.ignored}, blocked=${c.blocked}`,
  );

  if (result.problems.length > 0) {
    for (const problem of result.problems) console.error(problem);
    process.exitCode = 1;
  } else if (updateMode) {
    const updated: Record<string, Gap> = {};
    for (const name of [...result.outcomes.keys()].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0))) {
      const verdict = result.outcomes.get(name)!;
      if (verdict.outcome === 'no judge') {
        if (existingGaps[name]) updated[name] = existingGaps[name];
        continue;
      }
      if (isPassing(verdict)) continue;

      const prev = existingGaps[name];
      const matchesPrev =
        prev !== undefined &&
        prev.outcome === verdict.outcome &&
        (verdict.outcome !== 'refused' || prev.code === verdict.code);
      const reason = matchesPrev ? prev.reason : verdict.message ?? '';
      updated[name] = {
        outcome: verdict.outcome,
        ...(verdict.code !== undefined ? { code: verdict.code } : {}),
        reason,
      };
    }
    mkdirSync(dirname(gapsFile), { recursive: true });
    writeFileSync(gapsFile, `${JSON.stringify(updated, null, 2)}\n`, 'utf8');
    console.log(`Wrote ${Object.keys(updated).length} gaps to ${gapsFile}`);
  }
}
