import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { Gap } from './gaps.ts';
import type { Verdict } from './judge.ts';
import { mergeShardOutputs, type MergeResult, type ShardOutput } from './merge.ts';

const baseEnv = { chromium: '156.0.0.0', pdfjs: '6.4.299', comparator: '2', fonts: 'hash1' };

function shard(outcomes: Record<string, Verdict>, env = baseEnv): ShardOutput {
  return { environment: env, outcomes };
}

test('clean merge aggregates counts across shards with <= 0.1% no judge', () => {
  const cases = Array.from({ length: 1000 }, (_, i) => `a/c${i}`);
  const firstHalf: Record<string, Verdict> = {};
  const secondHalf: Record<string, Verdict> = {};
  for (let i = 0; i < 500; i++) {
    if (i === 0) firstHalf[cases[i]] = { outcome: 'no judge' };
    else if (i === 1) firstHalf[cases[i]] = { outcome: 'same', inert: true };
    else if (i === 2) firstHalf[cases[i]] = { outcome: 'differs', ignored: true };
    else firstHalf[cases[i]] = { outcome: 'same' };
  }
  for (let i = 500; i < 1000; i++) {
    if (i === 500) secondHalf[cases[i]] = { outcome: 'refused', code: 'FPDF1201', message: 'no', blocked: 'FPDF1202' };
    else secondHalf[cases[i]] = { outcome: 'same' };
  }

  const gaps: Record<string, Gap> = {
    'a/c2': { outcome: 'differs', reason: 'ignored decl' },
    'a/c500': { outcome: 'refused', code: 'FPDF1201', reason: 'blocked by grid' },
  };
  const statuses = new Map([['a', 'partial']]);
  const res: MergeResult = mergeShardOutputs([shard(firstHalf), shard(secondHalf)], cases, gaps, statuses);
  assert.deepEqual(res.problems, []);
  assert.equal(res.counts.total, 1000);
  assert.equal(res.counts.same, 997);
  assert.equal(res.counts.differs, 1);
  assert.equal(res.counts.refused, 1);
  assert.equal(res.counts.noJudge, 1);
  assert.equal(res.counts.inert, 1);
  assert.equal(res.counts.ignored, 1);
  assert.equal(res.counts.blocked, 1);
});

test('merge fails on differing environments between shards', () => {
  const res = mergeShardOutputs(
    [shard({ 'a/1': { outcome: 'same' } }), shard({ 'a/2': { outcome: 'same' } }, { ...baseEnv, chromium: '157.0.0.0' })],
    ['a/1', 'a/2'],
    {},
    new Map([['a', 'full']]),
  );
  assert.ok(res.problems.some((p) => /environment/i.test(p)));
});

test('merge fails when a case is missing or appears in two shards', () => {
  const missing = mergeShardOutputs([shard({ 'a/1': { outcome: 'same' } })], ['a/1', 'a/2'], {}, new Map([['a', 'full']]));
  assert.ok(missing.problems.some((p) => /missing.*a\/2/i.test(p)));

  const dup = mergeShardOutputs(
    [shard({ 'a/1': { outcome: 'same' } }), shard({ 'a/1': { outcome: 'same' } })],
    ['a/1'],
    {},
    new Map([['a', 'full']]),
  );
  assert.ok(dup.problems.some((p) => /duplicate.*a\/1/i.test(p)));
});

test('merge fails on crash or timeout even if no other gap exists', () => {
  const crashed = mergeShardOutputs(
    [shard({ 'a/1': { outcome: 'crash', message: 'boom' } })],
    ['a/1'],
    {},
    new Map([['a', 'partial']]),
  );
  assert.ok(crashed.problems.some((p) => /crash/i.test(p)));

  const timedOut = mergeShardOutputs(
    [shard({ 'a/1': { outcome: 'timeout' } })],
    ['a/1'],
    {},
    new Map([['a', 'partial']]),
  );
  assert.ok(timedOut.problems.some((p) => /timeout/i.test(p)));
});

test('merge fails when more than 0.1% of cases are no judge', () => {
  const cases = Array.from({ length: 1000 }, (_, i) => `a/c${i}`);
  const outcomes: Record<string, Verdict> = {};
  for (let i = 0; i < 1000; i++) {
    outcomes[cases[i]] = i < 2 ? { outcome: 'no judge' } : { outcome: 'same' };
  }
  const res = mergeShardOutputs([shard(outcomes)], cases, {}, new Map([['a', 'partial']]));
  assert.ok(res.problems.some((p) => /no judge.*0\.1%/i.test(p)));
});

test('merge rejects empty shards, unexpected cases, and crashes even when updating gaps', () => {
  const empty = mergeShardOutputs([], ['a/1'], {}, new Map([['a', 'full']]));
  assert.ok(empty.problems.some((p) => /no shard/i.test(p)));

  const unexpected = mergeShardOutputs(
    [shard({ 'a/1': { outcome: 'same' }, 'a/extra': { outcome: 'same' } })],
    ['a/1'],
    {},
    new Map([['a', 'full']]),
  );
  assert.ok(unexpected.problems.some((p) => /unexpected.*a\/extra/i.test(p)));

  const updateWithCrash = mergeShardOutputs(
    [shard({ 'a/1': { outcome: 'crash', message: 'boom' } })],
    ['a/1'],
    {},
    new Map([['a', 'partial']]),
    { checkGapsAndStatuses: false },
  );
  assert.ok(updateWithCrash.problems.some((p) => /crash/i.test(p)));
});

test('merge surfaces checkGaps and checkStatuses violations', () => {
  const res = mergeShardOutputs(
    [shard({ 'a/1': { outcome: 'differs' } })],
    ['a/1'],
    {},
    new Map([['a', 'full']]),
  );
  assert.ok(res.problems.some((p) => /expected the same as Chrome/.test(p)));
  assert.ok(res.problems.some((p) => /recorded as full/.test(p)));
});
