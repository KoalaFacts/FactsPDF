import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { parseArgs } from 'node:util';
import { documentOf, inShard, readCases, type Case } from './cases.ts';
import { Chromium, WPT_PRINT_OPTIONS, type PrintRequestOptions } from './chromium.ts';
import { COMPARATOR_VERSION, type Raster } from './compare.ts';
import { loadEnvironment, writeHostEnvironment } from './environment.ts';
import { type GeneratedCase } from './grammar/css-cases.ts';
import { generateGrammarSuite, type GrammarManifest } from './grammar/generate.ts';
import { HostPool, selectHostResources, type Rendered, type Resource } from './host.ts';
import { judge, type Verdict } from './judge.ts';
import { encodePng } from './png.ts';
import { hash, Store } from './store.ts';
import { importWptSuite, type WptCase, type WptManifest } from './wpt/import.ts';
import { xhtmlAsHtml } from './wpt/features.ts';
import { WPT_AHEM_RELPATH } from './wpt/pin.ts';

function parseShard(spec: string | undefined): { index: number; count: number } {
  if (!spec) return { index: 1, count: 1 };
  const match = spec.match(/^(\d+)\/(\d+)$/);
  if (!match) throw new Error(`Invalid --shard '${spec}', expected '<index>/<count>'.`);
  const index = Number(match[1]);
  const count = Number(match[2]);
  if (!Number.isInteger(count) || count < 1 || !Number.isInteger(index) || index < 1 || index > count) {
    throw new Error(`Invalid shard specification '${spec}'.`);
  }
  return { index, count };
}

function digestRendered(rendered: Rendered): string {
  return rendered.kind === 'pdf'
    ? hash('pdf', rendered.pdf)
    : hash('non-pdf', rendered.kind, 'code' in rendered ? rendered.code : '', 'message' in rendered ? rendered.message : '');
}

const { values: options } = parseArgs({
  options: {
    host: { type: 'string' },
    store: { type: 'string' },
    out: { type: 'string' },
    shard: { type: 'string' },
    only: { type: 'string' },
    workers: { type: 'string' },
    suite: { type: 'string' },
    wpt: { type: 'string' },
    'no-differs': { type: 'boolean' },
  },
});

if (!options.host) throw new Error('--host is required');
if (!options.store) throw new Error('--store is required');
if (!options.out) throw new Error('--out is required');

const writeDiffers = !options['no-differs'];
const suite = options.suite ?? 'project';
if (suite !== 'project' && suite !== 'grammar' && suite !== 'wpt') {
  throw new Error(`Invalid --suite '${suite}', expected 'project', 'grammar', or 'wpt'.`);
}
if (suite === 'wpt' && !options.wpt) {
  throw new Error('--wpt is required when --suite is wpt.');
}

const hostPath = resolve(options.host);
const storeDir = resolve(options.store);
const outDir = resolve(options.out);
const wptDir = options.wpt ? resolve(options.wpt) : undefined;
const { index: shardIndex, count: shardCount } = parseShard(options.shard);
const workers = options.workers ? Number(options.workers) : 4;
if (!Number.isInteger(workers) || workers < 1) throw new RangeError('--workers must be a positive integer.');

const root = resolve(import.meta.dirname, '../..');
const casesFolder = join(root, 'tests/compat');
const pkg = JSON.parse(readFileSync(join(import.meta.dirname, 'package.json'), 'utf8')) as {
  devDependencies: Record<string, string>;
};
const pdfjsVersion = pkg.devDependencies['pdfjs-dist'];
if (!pdfjsVersion) throw new Error('pdfjs-dist version missing from package.json');

let allCases: (Case | GeneratedCase | WptCase)[];
let grammarManifest: GrammarManifest | undefined;
let wptManifest: WptManifest | undefined;
if (suite === 'grammar') {
  const generated = await generateGrammarSuite();
  allCases = generated.cases;
  grammarManifest = generated.manifest;
} else if (suite === 'wpt') {
  const imported = importWptSuite(wptDir!);
  allCases = imported.cases;
  wptManifest = imported.manifest;
} else {
  allCases = readCases(casesFolder);
}
const cases = allCases.filter(
  (item) => inShard(item.name, shardIndex, shardCount) && (!options.only || item.name.includes(options.only)),
);

mkdirSync(outDir, { recursive: true });
const env =
  suite === 'wpt'
    ? (() => {
        const ahemPath = join(wptDir!, WPT_AHEM_RELPATH);
        return loadEnvironment({
          extraFamilies: [
            { name: 'Ahem', regular: ahemPath, bold: ahemPath, italic: ahemPath, boldItalic: ahemPath },
          ],
        });
      })()
    : loadEnvironment();
const store = new Store(storeDir);
const hostEnvPath = join(outDir, `.host-env-${shardIndex}.json`);
writeHostEnvironment(hostEnvPath, env);

const hostCommand = hostPath.endsWith('.dll') ? ['dotnet', hostPath, hostEnvPath] : [hostPath, hostEnvPath];
const pool = new HostPool({ command: hostCommand, size: workers, timeoutMs: 20_000 });
let browser: Chromium | undefined;

const startedAt = Date.now();
const outcomes = new Map<string, Verdict>();
const foreign: string[] = [];
let compared = 0;
let cachedVerdicts = 0;
let next = 0;

interface RenderedArtifact {
  html: string;
  rendered: Rendered;
  chromeKey: string;
  chromePdf: Buffer | undefined;
}

async function runSide(
  activeBrowser: Chromium,
  id: string,
  body: string,
  resources: readonly Resource[],
  rawDocument: boolean,
  printOptions?: PrintRequestOptions,
): Promise<{
  html: string;
  rendered: Rendered;
  chromeKey: string;
}> {
  const html = rawDocument ? body : documentOf(body);
  const hostResources = selectHostResources(resources);
  // Chromium reads an XHTML case as XML; the engine parses HTML only, so it gets the HTML reading of the same file.
  const hostHtml = printOptions?.contentType?.startsWith('application/xhtml+xml') ? xhtmlAsHtml(html) : html;
  const rendered = await pool.render({ id, html: hostHtml, resources: hostResources });
  const chromeKey = activeBrowser.pageKey(html, resources, printOptions);
  return { html, rendered, chromeKey };
}

async function rasterIfNeeded(activeBrowser: Chromium, pdf: Buffer | undefined): Promise<Raster[] | undefined> {
  if (pdf === undefined) return undefined;
  for (let attempt = 0; attempt < 2; attempt++) {
    try {
      return await activeBrowser.raster(pdf);
    } catch {
      // Retry once on transient pdf.js failure; twice yields no judge.
    }
  }
  return undefined;
}

async function evaluateCase(activeBrowser: Chromium, c: Case | WptCase): Promise<void> {
  const isRaw = 'rawDocument' in c && c.rawDocument;
  const printOptions: PrintRequestOptions | undefined = isRaw
    ? { urlPath: c.urlPath, contentType: c.contentType, printOptions: WPT_PRINT_OPTIONS }
    : undefined;
  const inertControlHtml = isRaw ? c.inertControl : undefined;

  const mainSide = await runSide(activeBrowser, c.name, c.html, c.resources, isRaw, printOptions);
  const controlSide =
    c.control !== undefined
      ? await runSide(activeBrowser, `${c.name}#control`, c.control, c.resources, false, undefined)
      : undefined;
  const inertSameAsMain = inertControlHtml !== undefined && inertControlHtml === mainSide.html;
  const inertChromeKey =
    inertControlHtml !== undefined
      ? inertSameAsMain
        ? mainSide.chromeKey
        : activeBrowser.pageKey(inertControlHtml, c.resources, printOptions)
      : undefined;

  const mainDigest = digestRendered(mainSide.rendered);
  const controlDigest = controlSide ? digestRendered(controlSide.rendered) : 'none';
  const controlChromeKey = controlSide ? controlSide.chromeKey : 'none';

  const verdictKey = isRaw
    ? hash(
        'verdict-wpt-v1',
        c.hash,
        mainDigest,
        mainSide.chromeKey,
        inertChromeKey ?? 'none',
        COMPARATOR_VERSION,
        pdfjsVersion,
      )
    : hash(
        'verdict-v1',
        c.hash,
        mainDigest,
        controlDigest,
        mainSide.chromeKey,
        controlChromeKey,
        COMPARATOR_VERSION,
        pdfjsVersion,
      );

  const hostFatal =
    mainSide.rendered.kind === 'crash' ||
    mainSide.rendered.kind === 'timeout' ||
    controlSide?.rendered.kind === 'crash' ||
    controlSide?.rendered.kind === 'timeout';

  let verdict: Verdict | undefined;
  let chromePdf: Buffer | undefined;
  let mainChromePages: Raster[] | undefined;
  let mainFactsPages: Raster[] | undefined;
  let controlArtifact: RenderedArtifact | undefined;

  if (hostFatal) {
    verdict = judge({
      chromium: undefined,
      factspdf: mainSide.rendered,
      control: controlSide ? { chromium: undefined, factspdf: controlSide.rendered } : undefined,
    });
  } else {
    const cached = store.get(verdictKey);
    if (cached !== undefined) {
      verdict = JSON.parse(cached.toString('utf8')) as Verdict;
      cachedVerdicts++;
    }
  }

  if (verdict === undefined) {
    compared++;
    const needSeparateInertPrint = inertControlHtml !== undefined && !inertSameAsMain;
    const [mainChrome, controlChrome, inertChrome] = await Promise.all([
      activeBrowser.print(mainSide.html, c.resources, printOptions),
      controlSide ? activeBrowser.print(controlSide.html, c.resources) : Promise.resolve(undefined),
      needSeparateInertPrint
        ? activeBrowser.print(inertControlHtml, c.resources, printOptions)
        : Promise.resolve(undefined),
    ]);
    chromePdf = mainChrome;
    if (controlSide) {
      controlArtifact = {
        html: controlSide.html,
        rendered: controlSide.rendered,
        chromeKey: controlSide.chromeKey,
        chromePdf: controlChrome,
      };
    }

    const needMainRaster =
      mainChrome !== undefined &&
      (mainSide.rendered.kind === 'pdf' || controlSide !== undefined || inertControlHtml !== undefined);
    const needControlRaster = controlSide !== undefined && controlChrome !== undefined;
    const needInertRaster = needSeparateInertPrint && inertChrome !== undefined;

    const [renderedChromePages, renderedFactsPages, controlChromePages, controlFactsPages, inertChromePages] = await Promise.all([
      needMainRaster ? rasterIfNeeded(activeBrowser, mainChrome) : Promise.resolve(mainChrome !== undefined ? [] : undefined),
      mainSide.rendered.kind === 'pdf' && needMainRaster
        ? rasterIfNeeded(activeBrowser, mainSide.rendered.pdf)
        : Promise.resolve(undefined),
      needControlRaster
        ? rasterIfNeeded(activeBrowser, controlChrome)
        : Promise.resolve(controlChrome !== undefined ? [] : undefined),
      controlSide && controlSide.rendered.kind === 'pdf' && needControlRaster
        ? rasterIfNeeded(activeBrowser, controlSide.rendered.pdf)
        : Promise.resolve(undefined),
      needInertRaster
        ? rasterIfNeeded(activeBrowser, inertChrome)
        : Promise.resolve(undefined),
    ]);
    mainChromePages = renderedChromePages;
    mainFactsPages = renderedFactsPages;

    const pdfjsFailed =
      (needMainRaster && (mainChromePages === undefined || (mainSide.rendered.kind === 'pdf' && mainFactsPages === undefined))) ||
      (needControlRaster &&
        (controlChromePages === undefined || (controlSide?.rendered.kind === 'pdf' && controlFactsPages === undefined))) ||
      (needInertRaster && inertChromePages === undefined);

    verdict = pdfjsFailed
      ? { outcome: 'no judge' }
      : judge({
          chromium: mainChromePages,
          factspdf: mainSide.rendered,
          pages: mainFactsPages,
          control: controlSide
            ? {
                chromium: controlChromePages,
                factspdf: controlSide.rendered,
                pages: controlFactsPages,
              }
            : undefined,
          inertCheck:
            inertControlHtml !== undefined
              ? { chromium: inertSameAsMain ? mainChromePages : inertChromePages }
              : undefined,
        });

    let suppliedFonts = true;
    if (verdict.outcome === 'same' || verdict.outcome === 'differs') {
      const names = new Set(
        [mainChrome, controlChrome].flatMap((pdf) => (pdf ? activeBrowser.foreignFonts(pdf, c.resources) : [])),
      );
      suppliedFonts = names.size === 0;
      if (!suppliedFonts) foreign.push(`${c.name}: ${[...names].join(', ')}`);
    }

    if (suppliedFonts && verdict.outcome !== 'crash' && verdict.outcome !== 'timeout' && verdict.outcome !== 'no judge') {
      store.put(verdictKey, Buffer.from(JSON.stringify(verdict), 'utf8'));
    }
  } else if (writeDiffers && verdict.outcome === 'differs') {
    chromePdf = await activeBrowser.print(mainSide.html, c.resources, printOptions);
    mainChromePages = chromePdf !== undefined ? await rasterIfNeeded(activeBrowser, chromePdf) : undefined;
    mainFactsPages =
      mainSide.rendered.kind === 'pdf' ? await rasterIfNeeded(activeBrowser, mainSide.rendered.pdf) : undefined;
    if (controlSide) {
      controlArtifact = {
        html: controlSide.html,
        rendered: controlSide.rendered,
        chromeKey: controlSide.chromeKey,
        chromePdf: await activeBrowser.print(controlSide.html, c.resources),
      };
    }
  }

  outcomes.set(c.name, verdict);

  if (writeDiffers && verdict.outcome === 'differs') {
    const caseKey = c.name.replaceAll('/', '__');
    const target = join(outDir, 'differs', caseKey);
    mkdirSync(target, { recursive: true });
    writeFileSync(join(target, 'case.html'), mainSide.html, 'utf8');
    if (chromePdf !== undefined) writeFileSync(join(target, 'chrome.pdf'), chromePdf);
    if (mainSide.rendered.kind === 'pdf') writeFileSync(join(target, 'factspdf.pdf'), mainSide.rendered.pdf);
    let chromePages = 0;
    if (mainChromePages && mainChromePages.length > 0) {
      for (let i = 0; i < mainChromePages.length; i++) {
        writeFileSync(join(target, `chrome-${i + 1}.png`), encodePng(mainChromePages[i]));
      }
      chromePages = mainChromePages.length;
    }
    let factspdfPages = 0;
    if (mainFactsPages && mainFactsPages.length > 0) {
      for (let i = 0; i < mainFactsPages.length; i++) {
        writeFileSync(join(target, `factspdf-${i + 1}.png`), encodePng(mainFactsPages[i]));
      }
      factspdfPages = mainFactsPages.length;
    }
    writeFileSync(
      join(target, 'meta.json'),
      `${JSON.stringify({ case: c.name, key: caseKey, chromePages, factspdfPages })}\n`,
      'utf8',
    );
    if (controlArtifact) {
      writeFileSync(join(target, 'control.html'), controlArtifact.html, 'utf8');
      if (controlArtifact.chromePdf !== undefined) writeFileSync(join(target, 'control-chrome.pdf'), controlArtifact.chromePdf);
      if (controlArtifact.rendered.kind === 'pdf') {
        writeFileSync(join(target, 'control-factspdf.pdf'), controlArtifact.rendered.pdf);
      }
    }
  }
}

try {
  browser = await Chromium.launch(env, store, { concurrency: workers });
  const activeBrowser = browser;
  await Promise.all(
    Array.from({ length: Math.min(workers, Math.max(1, cases.length)) }, async () => {
      while (next < cases.length) {
        const current = cases[next++];
        await evaluateCase(activeBrowser, current);
      }
    }),
  );

  const durationMs = Date.now() - startedAt;
  const sortedOutcomes: Record<string, Verdict> = {};
  for (const key of [...outcomes.keys()].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0))) {
    sortedOutcomes[key] = outcomes.get(key)!;
  }

  if (suite === 'grammar' && grammarManifest && shardIndex === 1) {
    writeFileSync(join(outDir, 'manifest.json'), `${JSON.stringify(grammarManifest, null, 2)}\n`, 'utf8');
    const uniqueQueries = new Map<string, string>();
    const perKey: { feature: string; alternative: string; queryKey: string }[] = [];
    for (const item of allCases as GeneratedCase[]) {
      if (!item.cssSupportsTest) continue;
      if (!uniqueQueries.has(item.cssSupportsTest)) {
        uniqueQueries.set(item.cssSupportsTest, `q${uniqueQueries.size}`);
      }
      perKey.push({
        feature: item.feature,
        alternative: item.alternative,
        queryKey: uniqueQueries.get(item.cssSupportsTest)!,
      });
    }
    const rawInputs: Record<string, string> = {};
    for (const [query, qKey] of uniqueQueries) rawInputs[qKey] = query;
    const rawSupport = await activeBrowser.supports(rawInputs);

    const aggregated = new Map<string, boolean>();
    for (const entry of perKey) {
      const ok = Boolean(rawSupport[entry.queryKey]);
      const altKey = `${entry.feature}::${entry.alternative}`;
      aggregated.set(altKey, Boolean(aggregated.get(altKey)) || ok);
      if (entry.alternative !== 'generic') {
        aggregated.set(entry.feature, Boolean(aggregated.get(entry.feature)) || ok);
      }
    }
    const sortedSupport: Record<string, boolean> = {};
    for (const key of [...aggregated.keys()].sort()) sortedSupport[key] = aggregated.get(key)!;
    writeFileSync(join(outDir, 'support.json'), `${JSON.stringify(sortedSupport, null, 2)}\n`, 'utf8');
  } else if (suite === 'wpt' && wptManifest && shardIndex === 1) {
    writeFileSync(join(outDir, 'manifest.json'), `${JSON.stringify(wptManifest, null, 2)}\n`, 'utf8');
  }

  const outFile = join(outDir, `outcomes-${shardIndex}.json`);
  const payload = {
    shard: { index: shardIndex, count: shardCount },
    environment: {
      chromium: activeBrowser.version,
      pdfjs: pdfjsVersion,
      comparator: COMPARATOR_VERSION,
      fonts: env.fontsHash,
    },
    stats: {
      cases: cases.length,
      compared,
      cachedVerdicts,
      durationMs,
    },
    outcomes: sortedOutcomes,
  };
  writeFileSync(outFile, `${JSON.stringify(payload, null, 2)}\n`, 'utf8');

  const sameCount = [...outcomes.values()].filter((v) => v.outcome === 'same' && v.blocked === undefined).length;
  console.log(
    `Shard ${shardIndex}/${shardCount}: ${sameCount} of ${outcomes.size} cases pass (${compared} compared, ${cachedVerdicts} cached, ${(durationMs / 1000).toFixed(1)}s)`,
  );
  if (foreign.length > 0) {
    console.error(
      `Chromium printed ${foreign.length} compared case(s) with fonts outside the test environment. Run tools/compat-render/install-fonts.ts once on this machine, and give a case its own fonts as plain TTF or OTF files.`,
    );
    for (const line of foreign.sort()) console.error(`  ${line}`);
    process.exitCode = 1;
  }
} finally {
  await Promise.allSettled([browser?.close(), pool.close()]);
  rmSync(hostEnvPath, { force: true });
}
