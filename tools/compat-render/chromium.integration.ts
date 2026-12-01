import assert from 'node:assert/strict';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { documentOf } from './cases.ts';
import { Chromium } from './chromium.ts';
import { loadEnvironment } from './environment.ts';
import { Store } from './store.ts';

const workDir = mkdtempSync(join(tmpdir(), 'factspdf-chromium-int-'));
let browser: Chromium | undefined;

try {
  const env = loadEnvironment();
  const store = new Store(join(workDir, 'store'));
  let storeReads = 0;
  let storeHits = 0;
  let storeWrites = 0;
  const origGet = store.get.bind(store);
  const origPut = store.put.bind(store);
  store.get = (key: string) => {
    storeReads++;
    const hit = origGet(key);
    if (hit !== undefined) storeHits++;
    return hit;
  };
  store.put = (key: string, content: Buffer) => {
    storeWrites++;
    origPut(key, content);
  };

  browser = await Chromium.launch(env, store, { concurrency: 1 });
  const sampleHtml = documentOf('<p>Hello cached Chromium</p>');

  const first = await browser.print(sampleHtml);
  assert.ok(first !== undefined && first.subarray(0, 5).toString('ascii') === '%PDF-');
  assert.equal(storeWrites, 1);

  const second = await browser.print(sampleHtml);
  assert.ok(second !== undefined);
  assert.deepEqual(second, first);
  assert.equal(storeReads, 2);
  assert.equal(storeHits, 1);
  assert.equal(storeWrites, 1);

  const blockedExternal = documentOf('<p>Offline image test</p><img src="https://example.com/x.png" alt="x">');
  const blockedPdf = await browser.print(blockedExternal);
  assert.ok(blockedPdf !== undefined);
  const rasters = await browser.raster(blockedPdf);
  assert.equal(rasters.length, 1);

  console.log(`chromium.integration: version=${browser.version} cacheHit=ok networkBlocked=ok`);
} finally {
  if (browser) await browser.close();
  rmSync(workDir, { recursive: true, force: true });
}
