import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { comparableText, assertManifest, assertReviewLedger, isSubsequence, largestLineOffset, normalizeText, pdfContentSha256, preservesSourceTokens, sha256, sourceVisibleText, withDefaultPaper, withReferenceStyle, type PdfPageInspection } from './model.ts';
import { fillRect, isVisibleDefect, makeRaster, pageDefects } from './visual.ts';

test('visible source text excludes head/style/script/comments and decodes entities', () => {
  const html = '<!doctype html><html><head><title>Hidden</title><style>p{color:red}</style></head><body><!-- note --><p>Fish &amp; chips &euro;5</p><script>bad()</script></body></html>';
  const text = normalizeText(sourceVisibleText(html));
  assert.equal(text, normalizeText('Fish & chips €5'));
});

test('content comparison ignores layout whitespace only and protects against drops/reordering', () => {
  assert.equal(normalizeText('A\n  B\u00adC\u200bD'), 'ABCD');
  assert.equal(isSubsequence('INV2026', '1.INV2026(extra generated list marker)'), true);
  assert.equal(isSubsequence('INV2026', 'INV2062'), false);
  assert.equal(isSubsequence('ACC', 'AXXCC'), true);
  assert.equal(isSubsequence('ABC', 'ACB'), false);
});

test('source token preservation detects dropped words but tolerates generated marks and geometry order', () => {
  const source = '<p>Invoice INV-2026-1048 total EUR 1,735.44</p>';
  const text = sourceVisibleText(source);
  assert.equal(preservesSourceTokens(text, 'INV-2026-1048 Invoice EUR 1,735.44 total'), true);
  assert.equal(preservesSourceTokens(text, '••• Invoice INV-2026-1048 EUR 1,735.44 total'), true);
  assert.equal(preservesSourceTokens(text, 'Invoice INV-2026-1048 total EUR 1,735.44'), true);
  assert.equal(preservesSourceTokens(text, 'Invoice INV-2026-1048 total EUR'), false);
});

test('typographic entities decode to the characters a page prints', () => {
  assert.equal(sourceVisibleText('<p>&ldquo;KO&rdquo; company&rsquo;s &#8226; &bull; &unknown;</p>').trim(), '\u201cKO\u201d company\u2019s \u2022 \u2022 &unknown;');
});

test('a reprint of the same page keeps its hash, changed content does not', () => {
  const pdf = (date: string, text: string) => Buffer.from(`%PDF-1.4\n<</CreationDate (D:${date})\n/ModDate (D:${date})>>\n(${text}) Tj\n%%EOF`, 'latin1');
  assert.equal(pdfContentSha256(pdf('20261220', 'total 5')), pdfContentSha256(pdf('20261222', 'total 5')));
  assert.notEqual(pdfContentSha256(pdf('20261220', 'total 5')), pdfContentSha256(pdf('20261220', 'total 6')));
});

test('the largest line move covers starts, ends and baselines', () => {
  const page = (x: number, right: number, baseline: number): PdfPageInspection =>
    ({ width: 595, height: 842, text: 'a', lines: ['a'], lineGeometry: [{ text: 'a', x, right, baseline, itemCount: 1 }] });
  assert.equal(largestLineOffset([page(10, 50, 700)], [page(10, 50, 700)])?.offset, 0);
  assert.equal(largestLineOffset([page(10, 50, 697)], [page(10, 50, 700)])?.offset, 3);
  assert.equal(largestLineOffset([page(10, 54, 700)], [page(10, 50, 700)])?.offset, 4);
  assert.equal(largestLineOffset([page(10, 50, 700), page(12, 50, 700)], [page(10, 50, 700), page(10, 50, 700)])?.page, 2);
});

test('a right edge that is a trailing space is not compared', () => {
  // Chrome ends "inner " with the space before the next table cell; FactsPDF ends the run at the last letter.
  const page = (right: number, rightIsSpace: boolean): PdfPageInspection =>
    ({ width: 595, height: 842, text: 'a', lines: ['a'], lineGeometry: [{ text: 'a', slanted: '', x: 10, right, rightIsSpace, baseline: 700, itemCount: 1 }] });
  assert.equal(largestLineOffset([page(50, false)], [page(55, true)])?.offset, 0);
  assert.equal(largestLineOffset([page(50, false)], [page(55, false)])?.offset, 5);
});

test('page comparison ignores a 1pt move and reports moved, missing and recoloured rules', () => {
  const page = (y: number | null, colour: [number, number, number] = [20, 30, 40]) => {
    const raster = makeRaster(120, 80);
    if (y !== null) fillRect(raster, 10, y, 60, 2, colour);
    return raster;
  };
  assert.equal(isVisibleDefect(pageDefects(page(20), page(20))), false);
  assert.equal(isVisibleDefect(pageDefects(page(20), page(22))), false);
  assert.equal(isVisibleDefect(pageDefects(page(20), page(26))), true);
  assert.equal(isVisibleDefect(pageDefects(page(20), page(null))), true);
  assert.equal(isVisibleDefect(pageDefects(page(null), page(20))), true);
  assert.equal(isVisibleDefect(pageDefects(page(20), page(20, [20, 30, 140]))), true);
  assert.equal(isVisibleDefect(pageDefects(makeRaster(120, 80), makeRaster(112, 80))), true);
});

test('committed seed manifest is valid and uses unique case ids', () => {
  const root = resolve(import.meta.dirname, '../..');
  const manifest = JSON.parse(readFileSync(resolve(root, 'validation/realworld/manifest.json'), 'utf8'));
  assertManifest(manifest);
  assert.equal(manifest.kind, 'seed-regression');
  assert.ok(manifest.cases.length >= 5);
  for (const c of manifest.cases) {
    assert.equal(readFileSync(resolve(root, c.source)).length > 500, true, c.id);
    for (const face of c.fonts ?? []) assert.equal(readFileSync(resolve(root, face.path)).length > 1000, true, face.path);
  }
});

test('sha256 is deterministic', () => {
  assert.equal(sha256('abc'), 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad');
});

test('a review with a misspelt verdict or missing hash is rejected', () => {
  const review = { sourceSha256: 'a', factsPdfSha256: 'b', chromePdfSha256: 'c', reviewer: 'r', date: '2026-12-22', verdict: 'pass', notes: '' };
  const ledger = (entry: object) => ({ schemaVersion: 1, reviews: { doc: [entry] } });
  assert.doesNotThrow(() => assertReviewLedger(ledger(review)));
  assert.throws(() => assertReviewLedger(ledger({ ...review, verdict: 'FAIL' })), /pass or fail/);
  assert.throws(() => assertReviewLedger(ledger({ ...review, verdict: undefined })), /pass or fail/);
  assert.throws(() => assertReviewLedger(ledger({ ...review, chromePdfSha256: '' })), /incomplete/);
});

test('the reference style never moves the doctype, which would switch Chrome to quirks mode', () => {
  assert.equal(withReferenceStyle('<!doctype html><HEAD></HEAD><p>A', '<style/>'), '<!doctype html><HEAD><style/></HEAD><p>A');
  assert.equal(withReferenceStyle('<!-- made by X -->\n<!DOCTYPE html>\n<p>A', '<style/>'), '<!-- made by X -->\n<!DOCTYPE html><style/>\n<p>A');
  assert.equal(withReferenceStyle('<p>A', '<style/>'), '<style/><p>A');
});

test('the default paper comes after the doctype and before every style of the document', () => {
  const paper = '<style>@page { size: 210mm 297mm; margin: 36pt; }</style>';
  assert.equal(withDefaultPaper('<!doctype html><header>A</header>'), `<!doctype html>${paper}<header>A</header>`);
  assert.equal(withDefaultPaper('<!doctype html><html><head><style>@page { size: letter; }</style>'), `<!doctype html>${paper}<html><head><style>@page { size: letter; }</style>`);
  assert.equal(withDefaultPaper('<p>A'), `${paper}<p>A`);
});

test('paper options that the Chrome reference would not get are rejected', () => {
  const manifest = (cliArgs: string[]) => ({
    schemaVersion: 1, kind: 'seed-regression', name: 'n', description: 'd',
    cases: [{ id: 'a', title: 't', category: 'c', split: 'dev', source: 's', description: 'd', cliArgs }],
  });
  assert.doesNotThrow(() => assertManifest(manifest(['--subset-fonts'])));
  assert.throws(() => assertManifest(manifest(['--page-size', 'letter'])), /@page/);
});

test('right-to-left text is compared by its letters, whatever glyph forms and order a PDF writes them in', () => {
  // "salam" in reading order, and as Chrome writes it: presentation forms, last glyph first, lam-alef as one.
  const letters = '\u0633\u0644\u0627\u0645';
  const shaped = '\ufee1\ufefc\ufeb3';
  assert.equal(comparableText(shaped), comparableText(letters));
  assert.equal(comparableText(`${shaped} 322`), comparableText(`322 ${letters}`));
  // A missing, an extra and a different letter still differ, and so does a different number beside the text.
  assert.notEqual(comparableText('\ufee1\ufefc'), comparableText(letters));
  assert.notEqual(comparableText(`${shaped}\ufeb3`), comparableText(letters));
  assert.notEqual(comparableText('\ufee1\ufefc\ufeb7'), comparableText(letters));
  assert.notEqual(comparableText(`${shaped} 323`), comparableText(`322 ${letters}`));
  // Text without a right-to-left letter stays exact: order and ligatures count.
  assert.equal(comparableText('Total  50.00$'), 'Total50.00$');
  assert.notEqual(comparableText('50.00$ Total'), comparableText('Total 50.00$'));
  assert.notEqual(comparableText('\ufb01x'), comparableText('fix'));
});
