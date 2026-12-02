import assert from 'node:assert/strict';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { parseArgs } from 'node:util';
import { inflateSync } from 'node:zlib';
import { chromium, type Browser } from 'playwright';
import { comparePages, differentPixels, type Raster } from './compare.ts';
import { loadEnvironment, writeFontConfig, writeHostEnvironment } from './environment.ts';
import { HostPool } from './host.ts';

const { values: options } = parseArgs({
  options: { host: { type: 'string' } },
});
if (!options.host) throw new Error('--host is required');
const hostPath = resolve(options.host);

const ORIGIN = 'http://compat.invalid';
const DPI = 144;
const pdfjs = join(import.meta.dirname, 'node_modules/pdfjs-dist');

const HTML = `<!doctype html>
<html>
<head>
  <meta charset="utf-8">
  <title>font environment check</title>
  <style>
    @page { size: 300pt 400pt; margin: 20pt; }
    p { margin: 0 0 6pt 0; font-size: 12pt; }
  </style>
</head>
<body>
  <p>Default family text</p>
  <p style="font-family: serif">Serif text</p>
  <p style="font-family: sans-serif">Sans-serif text</p>
  <p style="font-family: monospace">Monospace text</p>
  <p style="font-family: Arial">Arial text</p>
  <p style="font-family: 'Times New Roman'">Times New Roman text</p>
  <p style="font-family: 'Unknown Family'">Unknown family text</p>
  <p>&#x2605;</p>
</body>
</html>`;

function extractPdfFontNames(pdf: Buffer): string[] {
  const names = new Set<string>();
  const scan = (text: string): void => {
    for (const match of text.matchAll(/\/BaseFont\s*\/([^\s/<>\[\]()]+)/g)) {
      names.add(match[1]);
    }
  };
  const latin1 = pdf.toString('latin1');
  scan(latin1);
  for (const match of latin1.matchAll(/stream\r?\n([\s\S]*?)endstream/g)) {
    try {
      scan(inflateSync(Buffer.from(match[1], 'latin1')).toString('latin1'));
    } catch {
      // Skip non-flate streams.
    }
  }
  return [...names].sort();
}

async function openReader(browser: Browser): Promise<(pdf: Buffer) => Promise<Raster[]>> {
  const page = await browser.newPage();
  await page.route('**/*', async (route) => {
    const url = new URL(route.request().url());
    if (url.origin !== ORIGIN) return route.abort();
    if (url.pathname === '/') return route.fulfill({ contentType: 'text/html', body: '<!doctype html>' });
    const [, folder, ...rest] = url.pathname.split('/');
    if (folder !== 'pdfjs' || rest.includes('..')) return route.fulfill({ status: 404 });
    return route.fulfill({
      path: join(pdfjs, ...rest),
      contentType: url.pathname.endsWith('js') || url.pathname.endsWith('mjs') ? 'text/javascript' : 'application/octet-stream',
    });
  });
  await page.goto(`${ORIGIN}/`);
  await page.evaluate(async (origin) => {
    const library = await import(`${origin}/pdfjs/build/pdf.min.mjs`);
    library.GlobalWorkerOptions.workerSrc = `${origin}/pdfjs/build/pdf.worker.min.mjs`;
    (globalThis as Record<string, unknown>).pdfjs = library;
  }, ORIGIN);

  return async (pdf: Buffer) => {
    const pages = await page.evaluate(async ({ base64, dpi }) => {
      const library = (globalThis as Record<string, any>).pdfjs;
      const bytes = Uint8Array.from(atob(base64), (character) => character.charCodeAt(0));
      const loading = library.getDocument({ data: bytes, disableFontFace: true });
      const pdfDocument = await loading.promise;
      const result: { width: number; height: number; base64: string }[] = [];
      for (let number = 1; number <= pdfDocument.numPages; number++) {
        const pdfPage = await pdfDocument.getPage(number);
        const viewport = pdfPage.getViewport({ scale: dpi / 72 });
        const canvas = document.createElement('canvas');
        canvas.width = Math.round(viewport.width);
        canvas.height = Math.round(viewport.height);
        await pdfPage.render({ canvas, viewport }).promise;
        const pixels = canvas.getContext('2d')!.getImageData(0, 0, canvas.width, canvas.height).data;
        let binary = '';
        for (let at = 0; at < pixels.length; at += 32768) {
          binary += String.fromCharCode(...pixels.subarray(at, at + 32768));
        }
        result.push({ width: canvas.width, height: canvas.height, base64: btoa(binary) });
      }
      await loading.destroy();
      return result;
    }, { base64: pdf.toString('base64'), dpi: DPI });

    return pages.map((raster) => ({
      width: raster.width,
      height: raster.height,
      data: Buffer.from(raster.base64, 'base64'),
    }));
  };
}

const workDir = mkdtempSync(join(tmpdir(), 'factspdf-env-integration-'));
let browser: Browser | undefined;
let pool: HostPool | undefined;

try {
  const env = loadEnvironment();
  const hostEnvPath = join(workDir, 'host-env.json');
  const fcPath = join(workDir, 'fonts.conf');
  writeHostEnvironment(hostEnvPath, env);
  writeFontConfig(fcPath, env, join(workDir, 'fc-cache'));

  const hostCommand = hostPath.endsWith('.dll') ? ['dotnet', hostPath, hostEnvPath] : [hostPath, hostEnvPath];
  pool = new HostPool({ command: hostCommand, size: 1, timeoutMs: 20_000 });

  browser = await chromium.launch({
    args: ['--font-render-hinting=none'],
    env: { ...process.env, FONTCONFIG_FILE: fcPath },
  });

  const factsRendered = await pool.render({ id: 'env-check', html: HTML, resources: [] });
  assert.equal(factsRendered.kind, 'pdf', `FactsPDF failed: ${JSON.stringify(factsRendered)}`);

  const printer = await browser.newPage();
  await printer.route('**/*', async (route) => {
    const url = new URL(route.request().url());
    if (url.origin === ORIGIN && url.pathname === '/') {
      return route.fulfill({ contentType: 'text/html', body: '<!doctype html>' });
    }
    return route.abort();
  });
  await printer.goto(`${ORIGIN}/`);
  await printer.setContent(HTML, { waitUntil: 'load' });
  await printer.evaluate(() => document.fonts.ready.then(() => undefined));
  const chromePdf = await printer.pdf({ preferCSSPageSize: true, printBackground: true, displayHeaderFooter: false });
  await printer.close();

  const read = await openReader(browser);
  const chromePages = await read(chromePdf);
  const factsPages = await read(factsRendered.pdf);
  const chromeFonts = extractPdfFontNames(chromePdf);
  const factsFonts = extractPdfFontNames(factsRendered.pdf);

  const outcome = comparePages(chromePages, factsPages);
  const diffs = chromePages.map((page, index) => (factsPages[index] ? differentPixels(page, factsPages[index]) : 'missing'));
  console.log(`outcome=${outcome} diffPixels=${diffs.join(',')}`);
  console.log(`chromeFonts=${JSON.stringify(chromeFonts)}`);
  console.log(`factsFonts=${JSON.stringify(factsFonts)}`);

  assert.equal(outcome, 'same', `Pages differed: pixels=${diffs.join(',')}`);
  for (const [label, fonts] of [
    ['Chromium', chromeFonts],
    ['FactsPDF', factsFonts],
  ] as const) {
    assert.ok(fonts.length >= 3, `Expected ${label} PDF to embed DejaVu fonts, got ${JSON.stringify(fonts)}`);
    for (const fontName of fonts) {
      assert.match(fontName, /^(?:[A-Z]{6}\+)?DejaVu/, `Unexpected non-DejaVu font in ${label}: ${fontName}`);
    }
    const stripped = fonts.map((name) => name.replace(/^[A-Z]{6}\+/, ''));
    for (const expected of ['DejaVuSerif', 'DejaVuSans', 'DejaVuSansMono']) {
      assert.ok(stripped.includes(expected), `Expected ${label} PDF to include ${expected}, got ${JSON.stringify(fonts)}`);
    }
  }
} finally {
  if (pool) await pool.close();
  if (browser) await browser.close();
  rmSync(workDir, { recursive: true, force: true });
}
