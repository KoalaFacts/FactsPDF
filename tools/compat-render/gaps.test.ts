import assert from 'node:assert/strict';
import { test } from 'node:test';
import { checkGaps, isPassing, type Gap } from './gaps.ts';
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
