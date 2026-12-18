import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { assertManifest, isSubsequence, normalizeText, preservesSourceTokens, sha256, sourceVisibleText } from './model.ts';
import { fillRect, makeRaster, strictPixelDiff } from './visual.ts';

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

test('strict pixel diff accepts rounding noise but detects shifts, missing rules and colour changes', () => {
  const a = makeRaster(120, 80);
  fillRect(a, 10, 20, 40, 2, [20, 30, 40]);
  assert.equal(strictPixelDiff(a, a).differentPixels, 0);
  const noise = { width: a.width, height: a.height, data: new Uint8Array(a.data) };
  for (let i = 0; i < noise.data.length; i += 4) noise.data[i] = Math.min(255, noise.data[i] + 4);
  assert.equal(strictPixelDiff(a, noise).differentPixels, 0);
  const shifted = makeRaster(120, 80);
  fillRect(shifted, 11, 20, 40, 2, [20, 30, 40]);
  assert.ok(strictPixelDiff(a, shifted).differentPct > 0);
  const recoloured = makeRaster(120, 80);
  fillRect(recoloured, 10, 20, 40, 2, [20, 30, 140]);
  assert.ok(strictPixelDiff(a, recoloured).differentPct > 0);
  const smaller = makeRaster(118, 80);
  assert.equal(strictPixelDiff(a, smaller).widthMismatch, true);
  assert.ok(strictPixelDiff(a, smaller).differentPixels >= 160);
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
