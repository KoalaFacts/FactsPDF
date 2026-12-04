import test, { before, after } from 'node:test';
import assert from 'node:assert/strict';
import { readFile, readdir, mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { build } from 'vite';
import { JSDOM } from 'jsdom';
import { filterFeatures } from '../src/model.ts';

let output: string;
let bundle: string;
let report: any;
const settled = () => new Promise((resolve) => setImmediate(resolve));

before(async () => {
  output = await mkdtemp(join(tmpdir(), 'factspdf-site-test-'));
  await build({ build: { outDir: output, emptyOutDir: true }, logLevel: 'error' });
  report = JSON.parse(await readFile(join(output, 'data/report.json'), 'utf8'));
  const filename = (await readdir(join(output, 'assets'))).find((name) => name.endsWith('.js'))!;
  bundle = await readFile(join(output, 'assets', filename), 'utf8');
});

after(async () => {
  if (output) await rm(output, { recursive: true, force: true });
});

async function loadSite(t: any, { data = report, url = 'https://example.test/FactsPDF/', language = 'en' as string | null } = {}) {
  const dom = new JSDOM('<div id="app"></div>', { url, runScripts: 'outside-only' });
  t.after(() => dom.window.close());
  const { window } = dom;
  if (language) window.localStorage.setItem('factspdf.locale', language);
  const errors: string[] = [];
  window.console.error = (...args: unknown[]) => {
    errors.push(args.map(String).join(' '));
  };
  t.after(() => assert.deepEqual(errors, [], 'no reactive rendering errors'));
  (window as any).fetch = async () => ({ ok: true, json: async () => data });
  window.HTMLDialogElement.prototype.showModal = function () { (this as any).open = true; };
  window.HTMLDialogElement.prototype.close = function () { (this as any).open = false; };
  window.eval(bundle);
  for (let attempt = 0; attempt < 100 && !window.document.querySelector('[data-score],[role=alert]'); attempt++) {
    await new Promise((resolve) => setTimeout(resolve, 10));
  }
  await settled();
  return window;
}

test('production template mounts computed report, score, and reactive table without errors', async (t) => {
  const window = await loadSite(t);
  const document = window.document;
  assert.equal(document.querySelector('[role="alert"]')?.textContent, undefined);
  assert.equal(document.querySelector('[data-score]')?.textContent, `${(report.summary.score * 100).toFixed(1)}%`);
  assert.equal(document.querySelector('[data-total]')?.textContent, `${report.summary.featuresVerified} / ${report.summary.featuresInScore}`);
  assert.equal(document.querySelector('[data-feature-count]')?.textContent, String(report.summary.featuresTotal));
  assert.equal(document.querySelectorAll('.table-wrap tbody tr').length, 25);

  const query = document.querySelector('#query') as any;
  query.value = 'FPDF1202';
  query.dispatchEvent(new window.Event('input', { bubbles: true }));
  await settled();
  const expectedHits = filterFeatures(report.features, { q: 'FPDF1202' });
  assert.equal(document.querySelector('.results-heading h2 span')?.textContent, String(expectedHits.length));
});

test('source report JSON download and v2 format notice are reachable outside mobile-hidden sidebar', async (t) => {
  const window = await loadSite(t);
  const link = [...window.document.querySelectorAll('a[download="FactsPDF-report.json"]')]
    .find((node) => !node.closest('.sidebar'));
  assert.ok(link, 'report JSON download link must remain in main controls');
  assert.equal(link.getAttribute('href'), '/FactsPDF/data/report.json');
  assert.match(window.document.querySelector('.format-notice')?.textContent ?? '', /report v2/i);
});

test('section tabs switch between Features, WPT Specs, Product, and Project cases', async (t) => {
  const window = await loadSite(t);
  const tabs = [...window.document.querySelectorAll('.sec-tab')];
  assert.equal(tabs.length, 4);
  (tabs[1] as HTMLButtonElement).click();
  await settled();
  assert.equal(window.document.querySelectorAll('.data-table tbody tr').length, report.wptSpecs.length);
  (tabs[2] as HTMLButtonElement).click();
  await settled();
  assert.equal(window.document.querySelectorAll('.data-table tbody tr').length, 36);
  (tabs[3] as HTMLButtonElement).click();
  await settled();
  assert.match(window.document.body.textContent ?? '', new RegExp(String(report.projectCases.cases)));
});

test('opening and closing details preserves history and list route', async (t) => {
  const window = await loadSite(t, { url: 'https://example.test/FactsPDF/?utm=ignored' });
  (window.document.querySelector('.feature-button') as HTMLButtonElement).click();
  await settled();
  assert.equal((window.document.querySelector('dialog') as HTMLDialogElement).open, true);
  const featureHash = window.location.hash;
  assert.match(featureHash, /feature=/);
  const changed = new Promise((resolve) => window.addEventListener('hashchange', resolve, { once: true }));
  (window.document.querySelector('dialog .close') as HTMLButtonElement).click();
  await Promise.race([changed, new Promise((resolve) => setTimeout(resolve, 100))]);
  assert.equal(window.location.hash.includes('feature='), false);
});

test('differ comparison omits nonexistent PNG requests when page counts differ', async (t) => {
  const modified = structuredClone(report);
  const sample = modified.features.find((f: any) => f.differs.length > 0);
  assert.ok(sample);
  sample.differs[0].pages = { chrome: 2, factspdf: 1 };
  const window = await loadSite(t, { data: modified, url: `https://example.test/FactsPDF/#feature=${encodeURIComponent(sample.id)}` });
  const imgs = [...window.document.querySelectorAll('.differ-images img')].map((img) => img.getAttribute('src'));
  assert.ok(imgs.some((s) => s?.endsWith('factspdf-1.png')));
  assert.ok(imgs.some((s) => s?.endsWith('chrome-1.png')));
  assert.ok(imgs.some((s) => s?.endsWith('chrome-2.png')));
  assert.equal(imgs.some((s) => s?.endsWith('factspdf-2.png')), false, 'must not request missing factspdf-2.png');
  assert.match(window.document.querySelector('.differ-pair figure.missing-page')?.textContent ?? '', /No page 2 rendered/);
});
