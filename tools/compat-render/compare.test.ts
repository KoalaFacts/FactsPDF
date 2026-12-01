import assert from 'node:assert/strict';
import { test } from 'node:test';
import { checkGaps, checkStatuses, comparePages, type Raster } from './compare.ts';

function page(...boxes: [x: number, y: number, width: number, height: number, grey: number][]): Raster {
  const raster = { width: 100, height: 100, data: new Uint8Array(40000).fill(255) };
  for (const [left, top, width, height, grey] of boxes)
    for (let y = top; y < top + height; y++)
      for (let x = left; x < left + width; x++) raster.data.fill(grey, (y * 100 + x) * 4, (y * 100 + x) * 4 + 3);
  return raster;
}

test('a shift within a point is the same page and a larger one is not', () => {
  const box = page([20, 20, 40, 10, 0]);
  assert.equal(comparePages([box], [page([21, 22, 40, 10, 0])]), 'same');
  assert.equal(comparePages([box], [page([20, 25, 40, 10, 0])]), 'differs');
});

test('a missing clip, box, colour or page differs, whichever side has it', () => {
  const clipped = page([20, 20, 10, 10, 0]);
  const unclipped = page([20, 20, 40, 10, 0]);
  assert.equal(comparePages([clipped], [unclipped]), 'differs');
  assert.equal(comparePages([unclipped], [clipped]), 'differs');
  assert.equal(comparePages([clipped], [page([20, 20, 10, 10, 160])]), 'differs');
  assert.equal(comparePages([clipped], [clipped, page()]), 'differs');
  assert.equal(comparePages([page()], [page([20, 20, 60, 60, 0xdd])]), 'differs');
  assert.equal(comparePages([page([20, 20, 60, 60, 128])], [page([20, 20, 60, 60, 140])]), 'differs');
});

test('a missing hairline differs and an antialiasing seam does not', () => {
  const hairline = page([20, 20, 60, 1, 0], [20, 21, 60, 1, 127]);
  assert.equal(comparePages([page()], [hairline]), 'differs');
  const box = page([20, 20, 40, 40, 0]);
  assert.equal(comparePages([box], [page([20, 20, 40, 40, 0], [40, 20, 1, 40, 90])]), 'same');
});

test('the gap list can only shrink', () => {
  const outcomes = new Map([['a/x', 'same'], ['a/y', 'FPDF1201'], ['a/z', 'differs']]);
  assert.deepEqual(checkGaps(outcomes, {
    'a/y': { outcome: 'FPDF1201', reason: 'r' }, 'a/z': { outcome: 'differs', reason: 'r' },
  }), []);
  assert.equal(checkGaps(outcomes, {}).length, 2);
  const one = (outcome: string, gap: string, reason = 'r') =>
    checkGaps(new Map([['a/y', outcome]]), { 'a/y': { outcome: gap, reason } })[0];
  assert.match(one('same', 'differs'), /remove it/);
  assert.match(one('differs', 'FPDF1201'), /says FPDF1201/);
  assert.match(one('differs', 'differs', ' '), /no reason/);
  assert.match(checkGaps(new Map(), { 'a/y': { outcome: 'differs', reason: 'r' } })[0], /without a case/);
});

test('a recorded status must fit what the cases show', () => {
  const statuses = new Map([['a', 'full'], ['b', 'none'], ['c', 'partial']]);
  const fitting = new Map([['a/x', 'same'], ['b/x', 'FPDF1201'], ['c/x', 'same'], ['c/y', 'differs']]);
  assert.deepEqual(checkStatuses(fitting, statuses), []);
  assert.equal(checkStatuses(new Map([['a/x', 'differs']]), statuses).length, 1);
  assert.equal(checkStatuses(new Map([['b/x', 'same']]), statuses).length, 1);
  assert.equal(checkStatuses(new Map([['d/x', 'same']]), statuses).length, 1);
});
