import assert from 'node:assert/strict';
import { test } from 'node:test';
import { comparePages, identicalPages, type Raster } from './compare.ts';

function blank(width = 120, height = 120): Raster {
  return { width, height, data: new Uint8Array(width * height * 4).fill(255) };
}

function paint(raster: Raster, ...boxes: [x: number, y: number, width: number, height: number, grey: number][]): Raster {
  for (const [left, top, width, height, grey] of boxes) {
    for (let y = top; y < top + height; y++) {
      for (let x = left; x < left + width; x++) {
        const at = (y * raster.width + x) * 4;
        raster.data[at] = grey;
        raster.data[at + 1] = grey;
        raster.data[at + 2] = grey;
      }
    }
  }
  return raster;
}

function page(...boxes: [x: number, y: number, width: number, height: number, grey: number][]): Raster {
  return paint(blank(100, 100), ...boxes);
}

function baseDocument(options: {
  dropSecondLine?: boolean;
  wordShiftX?: number;
  boxGrey?: number;
  unclipped?: boolean;
  dropHairline?: boolean;
} = {}): Raster {
  const dx = options.wordShiftX ?? 0;
  const boxes: [number, number, number, number, number][] = [
    [16, 16, 20, 10, 0],
    [44 + dx, 16, 22, 10, 0],
  ];
  if (!options.dropSecondLine) {
    boxes.push([16, 34, 48, 10, 0]);
  }
  boxes.push([16, 54, options.unclipped ? 60 : 30, 20, options.boxGrey ?? 128]);
  if (!options.dropHairline) {
    boxes.push([16, 84, 60, 1, 0], [16, 85, 60, 1, 127]);
  }
  return paint(blank(120, 120), ...boxes);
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

test('comparator catches document mutations and ignores 1px jitter or seam', () => {
  const basePage1 = baseDocument();
  const basePage2 = page([20, 20, 30, 12, 64]);

  assert.equal(comparePages([basePage1], [baseDocument({ dropSecondLine: true })]), 'differs');
  assert.equal(comparePages([basePage1], [baseDocument({ wordShiftX: 3 })]), 'differs');
  assert.equal(comparePages([basePage1], [baseDocument({ boxGrey: 136 })]), 'differs');
  assert.equal(comparePages([basePage1], [baseDocument({ unclipped: true })]), 'differs');
  assert.equal(comparePages([basePage1], [baseDocument({ dropHairline: true })]), 'differs');
  assert.equal(comparePages([basePage1, basePage2], [basePage1]), 'differs');
  assert.equal(comparePages([basePage1, basePage2], [basePage2, basePage1]), 'differs');

  const shifted = paint(
    blank(120, 120),
    [17, 17, 20, 10, 0],
    [45, 17, 22, 10, 0],
    [17, 35, 48, 10, 0],
    [17, 55, 30, 20, 128],
    [17, 85, 60, 1, 0],
    [17, 86, 60, 1, 127],
  );
  assert.equal(comparePages([basePage1], [shifted]), 'same');

  const withSeam = paint(baseDocument(), [24, 54, 1, 20, 90]);
  assert.equal(comparePages([basePage1], [withSeam]), 'same');

  const seamA = page([20, 20, 40, 40, 0], [32, 20, 1, 40, 90]);
  const seamB = page([20, 20, 40, 40, 0], [44, 20, 1, 40, 90]);
  assert.equal(comparePages([seamA], [seamB]), 'same');
});

test('identicalPages requires exact pixel equality', () => {
  const a = page([20, 20, 10, 10, 0]);
  const b = page([20, 20, 10, 10, 0]);
  const shifted1px = page([21, 20, 10, 10, 0]);
  const wider1px = paint(blank(101, 100), [20, 20, 10, 10, 0]);
  assert.equal(identicalPages([a], [b]), true);
  assert.equal(identicalPages([a], [shifted1px]), false);
  assert.equal(identicalPages([a], [wider1px]), false);
  assert.equal(identicalPages([a], [a, b]), false);
});

test('comparePages tolerates 1pt page-size quantization while catching larger deltas or painted edge strips', () => {
  const p100 = paint(blank(100, 100), [20, 20, 20, 20, 0]);
  const p101 = paint(blank(101, 100), [20, 20, 20, 20, 0]);
  const p102 = paint(blank(102, 102), [20, 20, 20, 20, 0]);
  const p103 = paint(blank(103, 100), [20, 20, 20, 20, 0]);
  const p102DarkEdge = paint(blank(102, 100), [20, 20, 20, 20, 0], [100, 20, 2, 20, 0]);
  const p101OnePxVert = paint(blank(101, 100), [100, 20, 1, 20, 0]);
  const p101OnePxHoriz = paint(blank(100, 101), [20, 100, 20, 1, 0]);
  const fullBleed100 = paint(blank(100, 100), [0, 0, 100, 100, 128]);
  const fullBleed101 = paint(blank(101, 100), [0, 0, 101, 100, 128]);
  const fullBleed102W = paint(blank(102, 100), [0, 0, 102, 100, 128]);
  const fullBleed102H = paint(blank(100, 102), [0, 0, 100, 102, 128]);
  const fullBleed102Both = paint(blank(102, 102), [0, 0, 102, 102, 128]);

  assert.equal(comparePages([p101], [p100]), 'same');
  assert.equal(comparePages([p102], [p100]), 'same');
  assert.equal(comparePages([p103], [p100]), 'differs');
  assert.equal(comparePages([p102DarkEdge], [p100]), 'differs');
  assert.equal(comparePages([p101OnePxVert], [blank(100, 100)]), 'differs');
  assert.equal(comparePages([p101OnePxHoriz], [blank(100, 100)]), 'differs');
  assert.equal(comparePages([fullBleed101], [fullBleed100]), 'same');
  assert.equal(comparePages([fullBleed102W], [fullBleed100]), 'same');
  assert.equal(comparePages([fullBleed102H], [fullBleed100]), 'same');
  assert.equal(comparePages([fullBleed102Both], [fullBleed100]), 'same');
});
