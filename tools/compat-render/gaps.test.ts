import assert from 'node:assert/strict';
import { test } from 'node:test';
import { checkGaps, checkStatuses, isPassing, type Gap } from './gaps.ts';
import type { Verdict } from './judge.ts';

test('blocked verdicts are never passing', () => {
  assert.equal(isPassing({ outcome: 'same' }), true);
  assert.equal(isPassing({ outcome: 'same', inert: true }), true);
  assert.equal(isPassing({ outcome: 'differs', blocked: 'differs' }), false);
  assert.equal(isPassing({ outcome: 'same', blocked: 'differs' }), false);
  assert.equal(isPassing({ outcome: 'refused', code: 'FPDF1201', message: 'm' }), false);
});

test('checkGaps enforces shrinking list, code match, reason, and hard errors', () => {
  const outcomes = new Map<string, Verdict>([
    ['a/ok', { outcome: 'same' }],
    ['a/ref', { outcome: 'refused', code: 'FPDF1201', message: 'msg' }],
    ['a/diff', { outcome: 'differs' }],
    ['a/blk', { outcome: 'differs', blocked: 'FPDF1202' }],
  ]);
  const gaps: Record<string, Gap> = {
    'a/ref': { outcome: 'refused', code: 'FPDF1201', reason: 'r' },
    'a/diff': { outcome: 'differs', reason: 'r' },
    'a/blk': { outcome: 'differs', reason: 'r' },
  };
  assert.deepEqual(checkGaps(outcomes, gaps), []);
  assert.equal(checkGaps(outcomes, {}).length, 3);
  assert.match(checkGaps(new Map([['a/x', { outcome: 'same' }]]), { 'a/x': { outcome: 'differs', reason: 'r' } })[0], /remove it/);
  assert.match(
    checkGaps(new Map([['a/x', { outcome: 'refused', code: 'FPDF1201', message: 'm' }]]), {
      'a/x': { outcome: 'refused', code: 'FPDF1202', reason: 'r' },
    })[0],
    /FPDF1202/,
  );
  assert.match(
    checkGaps(new Map([['a/x', { outcome: 'differs' }]]), { 'a/x': { outcome: 'differs', reason: ' ' } })[0],
    /no reason/,
  );
  assert.match(checkGaps(new Map([['a/x', { outcome: 'crash', message: 'err' }]]), {})[0], /crash/);
  assert.deepEqual(checkGaps(new Map([['a/x', { outcome: 'no judge' }]]), {}), []);
  assert.deepEqual(
    checkGaps(new Map([['a/x', { outcome: 'no judge' }]]), { 'a/x': { outcome: 'differs', reason: 'r' } }),
    [],
  );
  assert.match(
    checkGaps(new Map([['a/x', { outcome: 'differs' }]]), { 'a/x': { outcome: 'differs', code: 'FPDF1201', reason: 'r' } })[0],
    /FPDF1201/,
  );
  assert.match(checkGaps(new Map(), { 'a/x': { outcome: 'differs', reason: 'r' } })[0], /without a case/);
});

test('checkStatuses rejects failing full rows, blocked full rows, and all-passing none rows', () => {
  const statuses = new Map([
    ['a', 'full'],
    ['b', 'none'],
    ['c', 'partial'],
  ]);
  const ok = new Map<string, Verdict>([
    ['a/1', { outcome: 'same' }],
    ['b/1', { outcome: 'refused', code: 'FPDF1201', message: 'm' }],
    ['c/1', { outcome: 'same' }],
    ['c/2', { outcome: 'differs' }],
  ]);
  assert.deepEqual(checkStatuses(ok, statuses), []);
  assert.equal(checkStatuses(new Map([['a/1', { outcome: 'differs', blocked: 'FPDF1202' }]]), statuses).length, 1);
  assert.equal(checkStatuses(new Map([['b/1', { outcome: 'same' }]]), statuses).length, 1);
  assert.equal(checkStatuses(new Map([['unknown/1', { outcome: 'same' }]]), statuses).length, 1);
});
