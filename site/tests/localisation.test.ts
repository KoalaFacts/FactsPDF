import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  readLocale,
  saveLocale,
  statusLabels,
  productStatusLabels,
  areaLabels,
  exclusionLabels,
} from '../src/localisation.ts';
import { AREAS, PRODUCT_STATUSES, STATUSES } from '../src/model.ts';

const read = (path: string) => readFileSync(new URL(path, import.meta.url), 'utf8');
const han = /[\u3400-\u9fff]/u;

test('first paint and no-script fallback are English and reference report.json', () => {
  const html = read('../index.html');
  assert.match(html, /<html lang="en">/);
  assert.match(html, /Loading measured compatibility report/);
  assert.match(html, /data\/report\.json/);
  assert.doesNotMatch(html, han);
});

test('English is the default locale and storage failures never throw', () => {
  assert.equal(readLocale(), 'en');
  assert.equal(readLocale({ getItem: () => null }), 'en');
  assert.equal(readLocale({ getItem: () => 'zh' }), 'zh');
  assert.equal(readLocale({ getItem: () => 'en' }), 'en');
  assert.equal(readLocale({ getItem: () => 'unexpected' }), 'en');
  assert.equal(readLocale({ getItem: () => { throw new Error('blocked'); } }), 'en');
  assert.doesNotThrow(() => saveLocale('zh', { setItem: () => { throw new Error('blocked'); } }));
  let stored: [string, string] | undefined;
  saveLocale('zh', { setItem: (key, value) => { stored = [key, value]; } });
  assert.deepEqual(stored, ['factspdf.locale', 'zh']);
});

test('all status, area, product, and WPT exclusion labels have both English and Chinese strings', () => {
  for (const s of STATUSES) {
    assert.ok(statusLabels.en[s] && !han.test(statusLabels.en[s]));
    assert.ok(statusLabels.zh[s] && han.test(statusLabels.zh[s]));
  }
  for (const s of PRODUCT_STATUSES) {
    assert.ok(productStatusLabels.en[s]);
    assert.ok(productStatusLabels.zh[s]);
  }
  for (const a of AREAS) {
    assert.ok(areaLabels.en[a] && !han.test(areaLabels.en[a]));
    assert.ok(areaLabels.zh[a]);
  }
  for (const reason of [
    'javascript',
    'testharness',
    'crash',
    'manual',
    'server-substitution',
    'embedded-or-media',
    'scrollbars',
    'animation',
  ]) {
    assert.ok(exclusionLabels.en[reason] && !han.test(exclusionLabels.en[reason]));
    assert.ok(exclusionLabels.zh[reason] && han.test(exclusionLabels.zh[reason]));
  }
});
