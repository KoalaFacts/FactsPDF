import assert from 'node:assert/strict';
import { test } from 'node:test';
import type { Raster } from './compare.ts';
import type { Rendered } from './host.ts';
import { judge } from './judge.ts';

function boxPage(x: number, grey = 0): Raster {
  const raster: Raster = { width: 100, height: 100, data: new Uint8Array(100 * 100 * 4).fill(255) };
  for (let y = 20; y < 40; y++) {
    for (let px = x; px < x + 20; px++) {
      const at = (y * 100 + px) * 4;
      raster.data[at] = grey;
      raster.data[at + 1] = grey;
      raster.data[at + 2] = grey;
    }
  }
  return raster;
}

const base = boxPage(20);
const shifted1 = boxPage(21);
const moved40 = boxPage(60);
const pdf: Rendered = { kind: 'pdf', pdf: Buffer.from('%PDF-') };
const refused = (code: string, message = 'unsupported'): Rendered => ({ kind: 'refused', code, message });
const crash = (message = 'boom'): Rendered => ({ kind: 'crash', message });
const timeout: Rendered = { kind: 'timeout' };

test('an ignored declaration differs even when the tolerant comparison accepts the page', () => {
  const v = judge({
    chromium: [shifted1],
    factspdf: pdf,
    pages: [base],
    control: { chromium: [base], factspdf: pdf, pages: [base] },
  });
  assert.deepEqual([v.outcome, v.ignored], ['differs', true]);
});

test('a declaration without effect in Chromium is inert and still compared', () => {
  const v = judge({
    chromium: [base],
    factspdf: pdf,
    pages: [moved40],
    control: { chromium: [base], factspdf: pdf, pages: [base] },
  });
  assert.deepEqual([v.outcome, v.inert], ['differs', true]);
});

test('a refused control blocks the case and names the cause', () => {
  const v = judge({
    chromium: [base],
    factspdf: refused('FPDF1201'),
    control: { chromium: [base], factspdf: refused('FPDF1202') },
  });
  assert.deepEqual([v.outcome, v.blocked], ['refused', 'FPDF1202']);
});

test('a case that renders over a wrong control is blocked, not same', () => {
  const v = judge({
    chromium: [base],
    factspdf: pdf,
    pages: [base],
    control: { chromium: [base], factspdf: pdf, pages: [moved40] },
  });
  assert.equal(v.outcome, 'differs');
  assert.equal(v.blocked, 'differs');
});

test('a missing Chromium page on case or control is no judge, never same', () => {
  assert.equal(judge({ chromium: undefined, factspdf: pdf, pages: [base] }).outcome, 'no judge');
  assert.equal(
    judge({
      chromium: [base],
      factspdf: pdf,
      pages: [base],
      control: { chromium: undefined, factspdf: pdf, pages: [base] },
    }).outcome,
    'no judge',
  );
});

test('crash and timeout on case or control win over everything', () => {
  assert.equal(judge({ chromium: undefined, factspdf: crash('c') }).outcome, 'crash');
  assert.equal(judge({ chromium: undefined, factspdf: timeout }).outcome, 'timeout');
  assert.equal(
    judge({
      chromium: [base],
      factspdf: timeout,
      control: { chromium: [base], factspdf: crash('ctrl') },
    }).outcome,
    'crash',
  );
  assert.equal(
    judge({
      chromium: [base],
      factspdf: pdf,
      pages: [base],
      control: { chromium: [base], factspdf: timeout },
    }).outcome,
    'timeout',
  );
  assert.equal(
    judge({
      chromium: undefined,
      factspdf: timeout,
      control: { chromium: undefined, factspdf: crash('ctrl') },
    }).outcome,
    'crash',
  );
  assert.equal(
    judge({
      chromium: undefined,
      factspdf: pdf,
      control: { chromium: undefined, factspdf: timeout },
    }).outcome,
    'timeout',
  );
});

test('plain pass, inert pass, and pdf case over refused control behave accurately', () => {
  assert.deepEqual(judge({ chromium: [base], factspdf: pdf, pages: [base] }), { outcome: 'same' });
  assert.deepEqual(
    judge({
      chromium: [base],
      factspdf: pdf,
      pages: [base],
      control: { chromium: [base], factspdf: pdf, pages: [base] },
    }),
    { outcome: 'same', inert: true },
  );
  assert.deepEqual(
    judge({
      chromium: [base],
      factspdf: pdf,
      pages: [base],
      control: { chromium: [base], factspdf: refused('FPDF1202') },
    }),
    { outcome: 'differs', inert: true, blocked: 'FPDF1202' },
  );
});

test('Chromium-only inertCheck marks identical unstyled pages inert without blocked or ignored', () => {
  assert.deepEqual(
    judge({ chromium: [base], factspdf: pdf, pages: [base], inertCheck: { chromium: [base] } }),
    { outcome: 'same', inert: true },
  );
  assert.deepEqual(
    judge({ chromium: [base], factspdf: pdf, pages: [moved40], inertCheck: { chromium: [base] } }),
    { outcome: 'differs', inert: true },
  );
  assert.deepEqual(
    judge({ chromium: [base], factspdf: refused('FPDF1202'), inertCheck: { chromium: [base] } }),
    { outcome: 'refused', code: 'FPDF1202', message: 'unsupported', inert: true },
  );
  assert.deepEqual(
    judge({ chromium: [moved40], factspdf: pdf, pages: [moved40], inertCheck: { chromium: [base] } }),
    { outcome: 'same' },
  );
  assert.equal(
    judge({ chromium: [base], factspdf: pdf, pages: [base], inertCheck: { chromium: undefined } }).outcome,
    'no judge',
  );
});
