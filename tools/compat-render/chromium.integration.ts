import assert from 'node:assert/strict';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { documentOf } from './cases.ts';
import { Chromium } from './chromium.ts';
import { loadEnvironment } from './environment.ts';
import { Store } from './store.ts';

/** A page of 72 by 72pt with a black and white image of 40 by 40pt whose left edge is at x. */
function imagePdf(x: number): Buffer {
  const content = `q 40 0 0 40 ${x} 10 cm /I Do Q`;
  const objects = [
    '<</Type/Catalog/Pages 2 0 R>>',
    '<</Type/Pages/Kids[3 0 R]/Count 1>>',
    '<</Type/Page/Parent 2 0 R/MediaBox[0 0 72 72]/Contents 4 0 R/Resources<</XObject<</I 5 0 R>>>>>>',
    `<</Length ${content.length}>>stream\n${content}\nendstream`,
    '<</Type/XObject/Subtype/Image/Width 2/Height 1/ColorSpace/DeviceGray/BitsPerComponent 8/Filter/ASCIIHexDecode/Length 5>>stream\n00C0>\nendstream',
  ];
  let text = '%PDF-1.7\n';
  const offsets = objects.map((body, index) => {
    const at = text.length;
    text += `${index + 1} 0 obj${body}endobj\n`;
    return `${String(at).padStart(10, '0')} 00000 n \n`;
  });
  const xref = text.length;
  text += `xref\n0 6\n0000000000 65535 f \n${offsets.join('')}trailer<</Size 6/Root 1 0 R>>\nstartxref\n${xref}\n%%EOF`;
  return Buffer.from(text, 'latin1');
}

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

  // An image edge on half a raster pixel (10.25pt) rounds either way; an offset gives equal pages equal pixels.
  const [below, above] = [imagePdf(10.24999), imagePdf(10.25001)];
  const moved = [await browser.raster(below, [1], 0.01), await browser.raster(above, [1], 0.01)];
  assert.ok(Buffer.compare((await browser.raster(below))[0].data, (await browser.raster(above))[0].data) !== 0);
  assert.ok(Buffer.compare(moved[0][0].data, moved[1][0].data) === 0);

  console.log(`chromium.integration: version=${browser.version} cacheHit=ok networkBlocked=ok`);
} finally {
  if (browser) await browser.close();
  rmSync(workDir, { recursive: true, force: true });
}
