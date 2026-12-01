// Renders every case of tests/compat with the FactsPDF CLI and with Chromium, and compares the pages.
//
// A case that is not the same as Chrome must be listed in tests/compat/known-gaps.json, and a listed case that has
// become the same fails too, so the list can only shrink. --update-gaps rewrites the list; a case that differs without
// an error needs its reason written by hand.
//
//   node run.ts --cli <FactsPDF.Cli executable> [--only <text>] [--update-gaps] [--out <folder>]
import { execFile } from 'node:child_process';
import { mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { parseArgs, promisify } from 'node:util';
import { chromium, type Browser, type Page } from 'playwright';
import { checkGaps, checkStatuses, comparePages, differentPixels, type Gap, type Outcome, type Raster } from './compare.ts';

const { values: options } = parseArgs({
  options: { cli: { type: 'string' }, only: { type: 'string' }, out: { type: 'string' }, 'update-gaps': { type: 'boolean' } },
});
if (!options.cli) throw new Error('--cli is required');
const cli = resolve(options.cli);
const root = resolve(import.meta.dirname, '../..');
const casesFolder = join(root, 'tests/compat');
const pdfjs = join(import.meta.dirname, 'node_modules/pdfjs-dist');
const fonts = join(import.meta.dirname, 'node_modules/dejavu-fonts-ttf/ttf');
const FACES: [file: string, option: string, weight: string, style: string][] = [
  ['DejaVuSans.ttf', '--font', 'normal', 'normal'],
  ['DejaVuSans-Bold.ttf', '--font-bold', 'bold', 'normal'],
  ['DejaVuSans-Oblique.ttf', '--font-italic', 'normal', 'italic'],
  ['DejaVuSans-BoldOblique.ttf', '--font-bold-italic', 'bold', 'italic'],
];
const ORIGIN = 'http://compat.invalid';
const DPI = 144;
const PAGE_STYLE = '@page{size:300pt 400pt;margin:20pt}';

function documentOf(body: string, style: string): string {
  return `<!doctype html><html><head><meta charset="utf-8"><title>case</title><style>${style}</style></head><body>${body}</body></html>`;
}

/** Case name (row/case) to its body markup. */
function readCases(): Map<string, string> {
  const cases = new Map<string, string>();
  for (const file of readdirSync(casesFolder).filter((name) => name.endsWith('.json') && name !== 'known-gaps.json').sort()) {
    const rows: Record<string, Record<string, string>> = JSON.parse(readFileSync(join(casesFolder, file), 'utf8'));
    for (const [row, entries] of Object.entries(rows))
      for (const [name, body] of Object.entries(entries)) {
        if (cases.has(`${row}/${name}`)) throw new Error(`Duplicate case ${row}/${name}`);
        cases.set(`${row}/${name}`, body);
      }
  }
  return cases;
}

async function serve(page: Page): Promise<void> {
  await page.route(`${ORIGIN}/**`, async (route) => {
    const path = new URL(route.request().url()).pathname;
    if (path === '/') return route.fulfill({ contentType: 'text/html', body: '<!doctype html>' });
    const [, folder, ...rest] = path.split('/');
    const base = folder === 'pdfjs' ? pdfjs : folder === 'fonts' ? fonts : undefined;
    if (!base || rest.includes('..')) return route.fulfill({ status: 404 });
    return route.fulfill({
      path: join(base, ...rest),
      contentType: path.endsWith('js') ? 'text/javascript' : 'application/octet-stream',
    });
  });
}

/** One browser page that rasterises PDFs with pdf.js. */
async function openReader(browser: Browser): Promise<(pdf: Buffer) => Promise<Raster[]>> {
  const page = await browser.newPage();
  await serve(page);
  await page.goto(`${ORIGIN}/`);
  await page.evaluate(async (origin) => {
    const library = await import(`${origin}/pdfjs/build/pdf.min.mjs`);
    library.GlobalWorkerOptions.workerSrc = `${origin}/pdfjs/build/pdf.worker.min.mjs`;
    (globalThis as any).pdfjs = library;
  }, ORIGIN);
  return async (pdf) => {
    const pages = await page.evaluate(async ({ base64, dpi }) => {
      const library = (globalThis as any).pdfjs;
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
        for (let at = 0; at < pixels.length; at += 32768) binary += String.fromCharCode(...pixels.subarray(at, at + 32768));
        result.push({ width: canvas.width, height: canvas.height, base64: btoa(binary) });
      }
      await loading.destroy();
      return result;
    }, { base64: pdf.toString('base64'), dpi: DPI });
    return pages.map((raster) => ({ width: raster.width, height: raster.height, data: Buffer.from(raster.base64, 'base64') }));
  };
}

const FACE_STYLE = FACES.map(([file, , weight, style]) =>
  `@font-face{font-family:F;src:url(${ORIGIN}/fonts/${file});font-weight:${weight};font-style:${style}}`).join('');

async function chromePdf(page: Page, body: string): Promise<Buffer> {
  await page.goto(`${ORIGIN}/`);
  await page.setContent(documentOf(body, `${FACE_STYLE}${PAGE_STYLE}*{font-family:F}`), { waitUntil: 'load' });
  await page.evaluate(() => document.fonts.ready.then(() => undefined));
  return page.pdf({ preferCSSPageSize: true, printBackground: true, displayHeaderFooter: false });
}

async function factsPdf(body: string, folder: string): Promise<Buffer | { code: string; message: string }> {
  const html = join(folder, 'case.html');
  const pdf = join(folder, 'case.pdf');
  rmSync(pdf, { force: true });
  writeFileSync(html, documentOf(body, PAGE_STYLE));
  const command = cli.endsWith('.dll') ? ['dotnet', cli] : [cli];
  const flags = FACES.flatMap(([file, option]) => [option, join(fonts, file)]);
  try {
    await promisify(execFile)(command[0], [...command.slice(1), html, pdf, '--untagged', ...flags], { timeout: 60_000 });
    return readFileSync(pdf);
  } catch (error) {
    const { stderr = '', stdout = '' } = error as { stderr?: string; stdout?: string };
    const failure = `${stderr}${stdout}`.match(/(FPDF\d{4}): (.*?)(?: Location: .*)?$/m);
    return failure
      ? { code: failure[1], message: failure[2].trim() }
      : { code: 'crash', message: (stderr || stdout || String(error)).slice(0, 200) };
  }
}

const cases = [...readCases()].filter(([name]) => !options.only || name.includes(options.only));
const out = resolve(options.out ?? join(tmpdir(), 'factspdf-compat'));
const outcomes = new Map<string, Outcome>();
const messages = new Map<string, string>();
const details: string[] = [];
// Headless Chromium on Linux otherwise rounds glyph advances to whole pixels, which no printed page does.
const browser = await chromium.launch({ args: ['--font-render-hinting=none'] });
console.log(`Chromium ${browser.version()}, ${cases.length} cases`);
let next = 0;

async function work(id: number): Promise<void> {
  const folder = join(out, `worker-${id}`);
  mkdirSync(folder, { recursive: true });
  const printer = await browser.newPage();
  await serve(printer);
  const read = await openReader(browser);
  while (next < cases.length) {
    const [name, body] = cases[next++];
    const actual = await factsPdf(body, folder);
    if (!Buffer.isBuffer(actual)) {
      outcomes.set(name, actual.code);
      messages.set(name, actual.message);
      continue;
    }
    const expected = await chromePdf(printer, body);
    const chromePages = await read(expected);
    const pages = await read(actual);
    const outcome = comparePages(chromePages, pages);
    outcomes.set(name, outcome);
    if (outcome === 'same') continue;
    const target = join(out, name.replaceAll('/', '__'));
    mkdirSync(target, { recursive: true });
    writeFileSync(join(target, 'chrome.pdf'), expected);
    writeFileSync(join(target, 'factspdf.pdf'), actual);
    writeFileSync(join(target, 'case.html'), documentOf(body, PAGE_STYLE));
    const pixels = chromePages.map((page, index) => (pages[index] ? differentPixels(page, pages[index]) : 'no page'));
    details.push(`${name}: ${chromePages.length} and ${pages.length} pages, different pixels ${pixels.join(', ')}`);
  }
}

await Promise.all([0, 1, 2, 3].map(work));
await browser.close();

const sorted = new Map([...outcomes].sort(([a], [b]) => (a < b ? -1 : 1)));
const same = [...sorted.values()].filter((outcome) => outcome === 'same').length;
console.log(`${same} of ${sorted.size} cases are the same as Chrome`);
for (const line of details.sort()) console.log(`  ${line}`);

const gapsFile = join(casesFolder, 'known-gaps.json');
const gaps: Record<string, Gap> = JSON.parse(readFileSync(gapsFile, 'utf8'));
if (options['update-gaps']) {
  if (options.only) throw new Error('--update-gaps needs every case');
  const updated: Record<string, Gap> = {};
  for (const [name, outcome] of sorted)
    if (outcome !== 'same') updated[name] = { outcome, reason: messages.get(name) ?? (gaps[name]?.outcome === outcome ? gaps[name].reason : '') };
  writeFileSync(gapsFile, `${JSON.stringify(updated, null, 2)}\n`);
  console.log(`Wrote ${Object.keys(updated).length} gaps`);
} else {
  const known = options.only ? Object.fromEntries(Object.entries(gaps).filter(([name]) => outcomes.has(name))) : gaps;
  const snapshot = JSON.parse(readFileSync(join(root, 'site/data/compatibility.json'), 'utf8'));
  const statuses = new Map<string, string>(snapshot.features.map((row: { id: string; status: string }) => [row.id, row.status]));
  const problems = [...checkGaps(sorted, known), ...checkStatuses(sorted, statuses)];
  for (const problem of problems) console.error(problem);
  if (problems.length > 0) process.exitCode = 1;
}
