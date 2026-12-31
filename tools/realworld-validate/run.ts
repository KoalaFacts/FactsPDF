import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { dirname, extname, relative, resolve } from 'node:path';
import { Chromium, PRINT_OPTIONS } from '../compat-render/chromium.ts';
import { Store } from '../compat-render/store.ts';
import { loadEnvironment } from '../compat-render/environment.ts';
import { encodePng } from '../compat-render/png.ts';
import { inspectPdf } from './pdf.ts';
import { TARGET_RATE, rateReport } from './rate.ts';
import { comparatorSha256, isVisibleDefect, pageDefects } from './visual.ts';
import {
  POSITION_TOLERANCE_PT,
  REVIEW_POLICY,
  assertManifest,
  assertReviewLedger,
  isPdfHeader,
  largestLineOffset,
  pdfContentSha256,
  preservesSourceTokens,
  comparableText,
  normalizeText,
  sha256,
  sha256File,
  slantDifference,
  sourceVisibleText,
  withDefaultPaper,
  withReferenceStyle,
  type CaseSpec,
  type DocumentResult,
  type DocumentStatus,
  type HumanReview,
  type Manifest,
  type ReviewLedger,
  type VisualPageMetric,
} from './model.ts';

function option(name: string, fallback?: string): string | undefined {
  const index = process.argv.indexOf(name);
  return index >= 0 && index + 1 < process.argv.length ? process.argv[index + 1] : fallback;
}
const root = resolve(import.meta.dirname, '../..');
const corpusPath = resolve(root, option('--corpus', 'validation/realworld/manifest.json')!);
const outDir = resolve(root, option('--out', 'artifacts/realworld-validation/latest')!);
const cliPath = option('--cli') ? resolve(root, option('--cli')!) : null;
const only = option('--only');
if (!cliPath) throw new Error('Usage: node tools/realworld-validate/run.ts --cli <FactsPDF.Cli> [--corpus manifest.json] [--out dir] [--only text]');
const manifest: Manifest = JSON.parse(readFileSync(corpusPath, 'utf8'));
assertManifest(manifest);
const selected = manifest.cases.filter((item) => !only || item.id.includes(only) || item.category.includes(only));
if (selected.length === 0) throw new Error('No real-world cases matched.');

const corpusDir = dirname(corpusPath);
const reviewsPath = resolve(corpusDir, 'reviews.json');
const reviewLedger: ReviewLedger = existsSync(reviewsPath)
  ? JSON.parse(readFileSync(reviewsPath, 'utf8'))
  : { schemaVersion: 1, reviews: {} };
assertReviewLedger(reviewLedger);
const calibrationPath = resolve(root, 'artifacts/real-validation/calibration.json');
const calibration = existsSync(calibrationPath) ? JSON.parse(readFileSync(calibrationPath, 'utf8')) : null;
const compatPackage = JSON.parse(readFileSync(resolve(root, 'tools/compat-render/package.json'), 'utf8'));

// A CSS pixel is one and a half raster pixels, so image edges fall on half pixels. pdf.js rounds them to whole ones,
// and the last digits of two equal PDFs then decide the side. Both pages move off the half pixel by the same bit.
const RASTER_OFFSET = 0.01;
const RASTER_BATCH = 8;
const FAILED_DOCUMENT_SAMPLE = 6;

/** Every page when the picture decides the verdict, otherwise an even sample as evidence. */
function pagesToCompare(shared: number, all: boolean): number[] {
  if (all || shared <= FAILED_DOCUMENT_SAMPLE) return Array.from({ length: shared }, (_, index) => index + 1);
  return Array.from({ length: FAILED_DOCUMENT_SAMPLE }, (_, index) => 1 + Math.round(index * (shared - 1) / (FAILED_DOCUMENT_SAMPLE - 1)));
}

function clean(text: string | null | undefined, limit = 3000): string {
  const value = (text ?? '').trim();
  if (value.length <= limit) return value;
  const half = Math.floor(limit / 2);
  return `${value.slice(0, half)}\n...\n${value.slice(-half)}`;
}
function escapeHtml(value: string): string {
  return value.replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;').replaceAll('"', '&quot;');
}
function casePath(path: string): string {
  return resolve(root, path);
}

mkdirSync(outDir, { recursive: true });
mkdirSync(resolve(outDir, 'cases'), { recursive: true });
const chromium = await Chromium.launch(loadEnvironment(), new Store(resolve(outDir, '.chromium-cache')), { concurrency: 1 });

async function runCase(spec: CaseSpec): Promise<DocumentResult> {
  const caseOut = resolve(outDir, 'cases', spec.id);
  mkdirSync(caseOut, { recursive: true });
  const sourcePath = casePath(spec.source);
  const sourceBytes = readFileSync(sourcePath);
  const sourceSha256 = sha256(sourceBytes);
  const source = sourceBytes.toString('utf8');
  const expectedSource = spec.expectedTextFile
    ? readFileSync(casePath(spec.expectedTextFile), 'utf8')
    : sourceVisibleText(source);
  const expectedNorm = normalizeText(expectedSource);
  const factsPdfPath = resolve(caseOut, 'factspdf.pdf');
  const chromePdfPath = resolve(caseOut, 'chrome.pdf');
  const factsPngs: string[] = [];
  const chromePngs: string[] = [];

  const faces = spec.fonts ?? [];
  const cliFontArgs: string[] = [];
  for (const face of faces) cliFontArgs.push('--font-face', casePath(face.path));
  if (spec.defaultFontRoles) {
    const regular = faces.find((f) => f.style !== 'italic' && Number(f.weight ?? 400) === 400) ?? faces[0];
    const bold = faces.find((f) => f.style !== 'italic' && Number(f.weight ?? 400) === 700);
    const italic = faces.find((f) => f.style === 'italic' && Number(f.weight ?? 400) === 400);
    const boldItalic = faces.find((f) => f.style === 'italic' && Number(f.weight ?? 400) === 700);
    if (regular) cliFontArgs.push('--font', casePath(regular.path));
    if (bold) cliFontArgs.push('--font-bold', casePath(bold.path));
    if (italic) cliFontArgs.push('--font-italic', casePath(italic.path));
    if (boldItalic) cliFontArgs.push('--font-bold-italic', casePath(boldItalic.path));
  }
  for (const binding of spec.bindings ?? []) {
    if (binding.cli === false) continue;
    const local = casePath(binding.path);
    if (binding.kind === 'stylesheet') cliFontArgs.push('--stylesheet', `${binding.name}=${local}`);
    else if (binding.kind === 'image') cliFontArgs.push('--image', `${binding.name}=${local}`);
    else cliFontArgs.push('--font-resource', `${binding.name}=${local}`);
  }
  const extraCliArgs = (spec.cliArgs ?? []).map((arg) => arg
    .replaceAll('{root}', root)
    .replaceAll('{out}', caseOut)
    .replaceAll('{source}', sourcePath)
    .replaceAll('{corpus}', corpusDir));
  const cliCommand = extname(cliPath!).toLowerCase() === '.dll' ? 'dotnet' : cliPath!;
  const cliInvocation = cliCommand === 'dotnet'
    ? ['dotnet', [cliPath!, sourcePath, factsPdfPath, '--overwrite', ...cliFontArgs, ...extraCliArgs]]
    : [cliPath!, [sourcePath, factsPdfPath, '--overwrite', ...cliFontArgs, ...extraCliArgs]];
  const run = spawnSync(cliInvocation[0] as string, cliInvocation[1] as string[], { encoding: 'utf8', timeout: 120_000, cwd: root });
  const cliExitCode = run.status;
  const cliStdout = clean(run.stdout as string | undefined);
  const cliStderr = clean(run.stderr as string | undefined);
  const cliCode = /FPDF\d{4}/.exec(`${cliStdout}\n${cliStderr}`)?.[0] ?? null;
  const cliOk = cliExitCode === 0 && existsSync(factsPdfPath);

  const wrapperFonts = faces.map((face, index) => {
    const family = face.family.replaceAll('"', '\\"');
    return `@font-face { font-family: "${family}"; src: url("rw-font-${index}.ttf") format("truetype"); font-weight: ${face.weight ?? 400}; font-style: ${face.style ?? 'normal'}; }`;
  }).join('\n');
  const referenceStyle = `<style id="realworld-reference-only">\n${wrapperFonts}\n${spec.referenceCss ?? ''}\n* { -webkit-print-color-adjust: exact; print-color-adjust: exact; }\n</style>`;
  const chromeHtml = withDefaultPaper(withReferenceStyle(source, referenceStyle));
  writeFileSync(resolve(caseOut, 'chrome-input.html'), chromeHtml);
  const resources = [
    ...faces.map((face, index) => ({ kind: 'font' as const, name: `rw-font-${index}.ttf`, path: casePath(face.path) })),
    ...(spec.bindings ?? []).map((binding) => ({
      kind: binding.kind === 'fontResource' ? 'font' as const : binding.kind,
      name: binding.name,
      path: casePath(binding.path),
    })),
  ];

  let factsInspection: Awaited<ReturnType<typeof inspectPdf>> | null = null;
  let chromeInspection: Awaited<ReturnType<typeof inspectPdf>> | null = null;
  let error: string | null = null;
  let factsPdfBytes: Uint8Array | null = null;
  let chromePdfBytes: Uint8Array | null = null;

  if (existsSync(factsPdfPath)) {
    try {
      factsPdfBytes = readFileSync(factsPdfPath);
      if (!isPdfHeader(factsPdfBytes)) throw new Error('FactsPDF output is not a complete PDF file.');
      factsInspection = await inspectPdf(factsPdfBytes);
    } catch (failure) {
      error = `FactsPDF PDF inspection failed: ${failure instanceof Error ? failure.message : String(failure)}`;
      factsInspection = null;
    }
  }

  if (cliOk) {
    try {
      // Chrome's own default is US Letter without margins, while the CLI defaults to A4 with 36pt margins.
      // withDefaultPaper sets the exact page, and an @page rule with only a size or only a margin gets the rest from
      // there. Media queries on the width see the paper of the print options instead, so those say A4 as well.
      const chromePdf = await chromium.print(chromeHtml, resources,
        { printOptions: { ...PRINT_OPTIONS, width: '8.2581in', height: '11.6929in', margin: { top: '0.5in', right: '0.5in', bottom: '0.5in', left: '0.5in' } } });
      if (!chromePdf) throw new Error('Chromium print returned no PDF.');
      writeFileSync(chromePdfPath, chromePdf);
      chromePdfBytes = new Uint8Array(chromePdf);
      chromeInspection = await inspectPdf(chromePdfBytes);
    } catch (failure) {
      error = `${error ? error + ' ' : ''}Chrome reference failed: ${failure instanceof Error ? failure.message : String(failure)}`;
      chromeInspection = null;
    }
  }

  const factsNorm = factsInspection ? comparableText(factsInspection.fullText) : '';
  const chromeNorm = chromeInspection ? comparableText(chromeInspection.fullText) : '';
  const textMatchesChrome = Boolean(factsInspection && chromeInspection) && factsNorm === chromeNorm;
  const chromeReferenceTextMatchesSource = Boolean(chromeInspection) && preservesSourceTokens(expectedSource, chromeInspection!.fullText);
  // Words that Chrome does not print either (clipped slide text, for example) are not a FactsPDF failure.
  const textMatchesSource = Boolean(factsInspection)
    && (preservesSourceTokens(expectedSource, factsInspection!.fullText) || (Boolean(chromeInspection) && !chromeReferenceTextMatchesSource));
  const pageCountEqual = Boolean(factsInspection && chromeInspection && factsInspection.pages === chromeInspection.pages);
  let lineBreaksEqual = pageCountEqual;
  let lineDifference: DocumentResult['lineDifference'] = null;
  if (pageCountEqual && factsInspection && chromeInspection) {
    for (let i = 0; i < factsInspection.pages; i++) {
      const fa = factsInspection.pageData[i].lines.map(comparableText).filter((line) => line.length > 0);
      const ca = chromeInspection.pageData[i].lines.map(comparableText).filter((line) => line.length > 0);
      if (fa.length !== ca.length || fa.some((line, index) => line !== ca[index])) {
        lineBreaksEqual = false;
        const count = Math.max(fa.length, ca.length);
        let lineIndex = 0;
        while (lineIndex < count && fa[lineIndex] === ca[lineIndex]) lineIndex++;
        lineDifference = {
          page: i + 1,
          lineIndex,
          factsLine: lineIndex < fa.length ? fa[lineIndex] : null,
          chromeLine: lineIndex < ca.length ? ca[lineIndex] : null,
          facts: fa,
          chrome: ca,
        };
        break;
      }
    }
  }

  const lineOffset = lineBreaksEqual ? largestLineOffset(factsInspection!.pageData, chromeInspection!.pageData) : null;
  const linePositionsEqual = lineBreaksEqual && (lineOffset === null || lineOffset.offset <= POSITION_TOLERANCE_PT);

  const slant = lineBreaksEqual ? slantDifference(factsInspection!.pageData, chromeInspection!.pageData) : null;
  const italicsEqual = lineBreaksEqual && slant === null;

  const orderedPatternMatches: DocumentResult['orderedPatternMatches'] = [];
  let orderedPatternsMatched = true;
  if (factsInspection) {
    let cursor = 0;
    for (const patternText of spec.orderedPatterns ?? []) {
      const expression = new RegExp(patternText, 'g');
      expression.lastIndex = cursor;
      const match = expression.exec(factsInspection.fullText);
      if (!match) {
        orderedPatternsMatched = false;
        break;
      }
      orderedPatternMatches.push({ pattern: patternText, index: match.index });
      cursor = match.index + match[0].length;
    }
  } else {
    orderedPatternsMatched = false;
  }

  const contentChecksPass = cliOk && !error && pageCountEqual && textMatchesSource && textMatchesChrome
    && lineBreaksEqual && linePositionsEqual && italicsEqual && orderedPatternsMatched;
  const visualPages: VisualPageMetric[] = [];
  let pagesLookEqual = false;
  if (factsPdfBytes && chromePdfBytes && factsInspection && chromeInspection) {
    const pages = pagesToCompare(Math.min(factsInspection.pages, chromeInspection.pages), contentChecksPass);
    try {
      mkdirSync(resolve(caseOut, 'factspdf-pages'), { recursive: true });
      mkdirSync(resolve(caseOut, 'chrome-pages'), { recursive: true });
      for (let start = 0; start < pages.length; start += RASTER_BATCH) {
        const batch = pages.slice(start, start + RASTER_BATCH);
        const factsRasters = await chromium.raster(Buffer.from(factsPdfBytes), batch, RASTER_OFFSET);
        const chromeRasters = await chromium.raster(Buffer.from(chromePdfBytes), batch, RASTER_OFFSET);
        batch.forEach((page, index) => {
          const file = `page-${String(page).padStart(3, '0')}.png`;
          factsPngs.push(`factspdf-pages/${file}`);
          chromePngs.push(`chrome-pages/${file}`);
          writeFileSync(resolve(caseOut, `factspdf-pages/${file}`), encodePng(factsRasters[index]));
          writeFileSync(resolve(caseOut, `chrome-pages/${file}`), encodePng(chromeRasters[index]));
          visualPages.push({ page, ...pageDefects(chromeRasters[index], factsRasters[index]) });
        });
      }
      pagesLookEqual = pageCountEqual && !visualPages.some(isVisibleDefect);
    } catch (failure) {
      error = `${error ? error + ' ' : ''}Page comparison failed: ${failure instanceof Error ? failure.message : String(failure)}`;
    }
  }

  const factsPdfSha256 = factsPdfBytes ? pdfContentSha256(factsPdfBytes) : null;
  const chromePdfSha256 = chromePdfBytes ? pdfContentSha256(chromePdfBytes) : null;
  const matchingReviews = (reviewLedger.reviews[spec.id] ?? []).filter((entry) =>
    entry.sourceSha256 === sourceSha256 && entry.factsPdfSha256 === factsPdfSha256 && entry.chromePdfSha256 === chromePdfSha256);
  const humanReview: HumanReview | null = matchingReviews.find((entry) => entry.verdict === 'fail') ?? matchingReviews[0] ?? null;
  const checks: DocumentResult['checks'] = {
    cli: cliOk,
    factsPdfValid: Boolean(factsInspection),
    chromeReference: Boolean(chromeInspection),
    pageCountEqual,
    textMatchesSource,
    textMatchesChrome,
    chromeReferenceTextMatchesSource,
    lineBreaksEqual,
    linePositionsEqual,
    italicsEqual,
    orderedPatternsMatched,
    pagesLookEqual,
  };
  const machinePass = contentChecksPass && pagesLookEqual && !error;
  const failureReasons: string[] = [];
  if (!checks.cli) failureReasons.push(cliCode ? `CLI refused with ${cliCode}` : `CLI exited ${cliExitCode}`);
  else {
    if (!checks.factsPdfValid) failureReasons.push('FactsPDF output is unreadable or incomplete');
    if (!checks.chromeReference) failureReasons.push('Chrome reference print/inspection failed');
    if (checks.chromeReference && !checks.pageCountEqual) failureReasons.push(`page count differs (FactsPDF ${factsInspection?.pages ?? '?'} vs Chrome ${chromeInspection?.pages ?? '?'})`);
    if (factsInspection && !checks.textMatchesSource) failureReasons.push('searchable text is missing words or numbers from the source');
    if (factsInspection && chromeInspection && !checks.textMatchesChrome) failureReasons.push('searchable text differs from Chrome reference');
    if (!checks.lineBreaksEqual) failureReasons.push('line breaking differs from Chrome reference');
    else if (!checks.linePositionsEqual) failureReasons.push(`page ${lineOffset!.page}: a line is ${lineOffset!.offset.toFixed(2)}pt from its place in Chrome`);
    if (slant) failureReasons.push(`page ${slant.page}: italic text differs in "${clean(slant.text, 60)}"`);
    const defective = visualPages.filter(isVisibleDefect).map((page) => page.page);
    if (defective.length > 0) failureReasons.push(`visible differences on ${defective.length} of ${visualPages.length} compared pages (first: page ${defective[0]})`);
    if (!checks.orderedPatternsMatched) failureReasons.push('required ordered content patterns are missing');
  }
  if (humanReview?.verdict === 'fail') failureReasons.push(`human review failed: ${humanReview.notes}`);
  if (error) failureReasons.push(error);

  const status: DocumentStatus = !cliOk && cliCode ? 'refused' : machinePass && humanReview?.verdict !== 'fail' ? 'passed' : 'failed';

  return {
    case: spec,
    status,
    machinePass,
    checks,
    failureReasons,
    cliExitCode,
    cliCode,
    cliStdout,
    cliStderr,
    factsPdfSha256,
    chromePdfSha256,
    sourceSha256,
    factsPages: factsInspection?.pages ?? null,
    chromePages: chromeInspection?.pages ?? null,
    factsPdfBytes: factsPdfBytes?.length ?? null,
    chromePdfBytes: chromePdfBytes?.length ?? null,
    factsTextLength: factsInspection ? factsNorm.length : null,
    chromeTextLength: chromeInspection ? chromeNorm.length : null,
    sourceTextLength: expectedNorm.length,
    orderedPatternMatches,
    lineDifference,
    largestLineOffset: lineOffset,
    visual: { pages: visualPages },
    humanReview,
    evidence: {
      factsPdf: factsPdfBytes ? 'factspdf.pdf' : null,
      chromePdf: chromePdfBytes ? 'chrome.pdf' : null,
      factsPages: factsPngs,
      chromePages: chromePngs,
    },
    error,
  };
}

const results: DocumentResult[] = [];
for (const spec of selected) {
  console.error(`[realworld] ${spec.id}`);
  results.push(await runCase(spec));
}
await chromium.close();

const counts = {
  passed: results.filter((r) => r.status === 'passed').length,
  failed: results.filter((r) => r.status === 'failed').length,
  refused: results.filter((r) => r.status === 'refused').length,
};
const calibrated = calibration?.allPassed === true && calibration.policy === REVIEW_POLICY && calibration.comparatorSha256 === comparatorSha256();
const rate = rateReport(
  results.map((r) => ({ id: r.case.id, split: r.case.split, machinePass: r.machinePass, status: r.status, review: r.humanReview?.verdict ?? null })),
  { kind: manifest.kind, calibrated, fullCorpus: selected.length === manifest.cases.length },
);
const report = {
  schemaVersion: 2,
  policy: REVIEW_POLICY,
  generatedAt: new Date().toISOString(),
  corpus: {
    path: relative(root, corpusPath).replaceAll('\\', '/'),
    sha256: sha256File(corpusPath),
    kind: manifest.kind,
    name: manifest.name,
    description: manifest.description,
    representative: manifest.kind === 'representative-sample',
    publicRealSample: manifest.kind === 'public-real-sample',
    note: manifest.kind === 'seed-regression'
      ? 'Seed regression corpus only. This is not a representative real-world sample and must not be reported as the real-world compatibility rate.'
      : manifest.kind === 'public-real-sample'
        ? 'External real public documents fetched from their published URLs. This measures a real public-document sample; audit its composition before treating it as the production-template compatibility rate.'
        : 'Representative corpus declared by the manifest; audit its sampling before quoting the rate.',
  },
  environment: {
    chromium: chromium.version,
    pdfjs: compatPackage.devDependencies['pdfjs-dist'],
    node: process.version,
    cli: relative(root, cliPath!).replaceAll('\\', '/'),
    cliSha256: sha256File(cliPath!),
    calibrated,
  },
  summary: { documents: results.length, converted: results.filter((r) => r.checks.cli).length, counts, rate },
  results,
};
writeFileSync(resolve(outDir, 'report.json'), JSON.stringify(report, null, 2) + '\n');

const percent = (value: number | null | undefined): string => value === null || value === undefined ? '—' : `${(value * 100).toFixed(1)}%`;
const rows = results.map((r) => {
  const badge = r.status === 'passed' ? 'PASS' : r.status === 'refused' ? 'REFUSED' : 'FAIL';
  const reasons = r.failureReasons.length ? r.failureReasons.map(escapeHtml).join('<br>') : '—';
  const pagePairs = r.evidence.chromePages.map((chrome, index) => {
    const facts = r.evidence.factsPages[index];
    return `<div class="pages"><figure><figcaption>Chrome ${escapeHtml(chrome.slice(13, -4))}</figcaption><img loading="lazy" src="cases/${escapeHtml(r.case.id)}/${escapeHtml(chrome)}"></figure><figure><figcaption>FactsPDF ${escapeHtml(chrome.slice(13, -4))}</figcaption><img loading="lazy" src="cases/${escapeHtml(r.case.id)}/${facts ? escapeHtml(facts) : ''}"></figure></div>`;
  }).join('\n');
  return `<section class="case ${r.status}"><h2>${badge} · ${escapeHtml(r.case.id)} — ${escapeHtml(r.case.title)}</h2>
<p><strong>Category:</strong> ${escapeHtml(r.case.category)} · <strong>Split:</strong> ${escapeHtml(r.case.split)}</p>
<p>${escapeHtml(r.case.description)}</p>
<p><strong>Pages:</strong> FactsPDF ${r.factsPages ?? '—'} / Chrome ${r.chromePages ?? '—'} · <strong>PDF size:</strong> FactsPDF ${r.factsPdfBytes ?? '—'} B / Chrome ${r.chromePdfBytes ?? '—'} B · <strong>Visible text:</strong> source ${r.sourceTextLength} / FactsPDF ${r.factsTextLength ?? '—'} / Chrome ${r.chromeTextLength ?? '—'} non-whitespace characters</p>
<p><strong>Pages compared:</strong> ${r.visual.pages.length} · <strong>with visible differences:</strong> ${r.visual.pages.filter(isVisibleDefect).map((page) => page.page).join(', ') || 'none'} · <strong>largest line move:</strong> ${r.largestLineOffset ? r.largestLineOffset.offset.toFixed(2) + 'pt' : '—'}</p>
<p><strong>Failure reasons:</strong> ${reasons}</p>
<p><strong>Human review:</strong> ${r.humanReview ? `${r.humanReview.verdict.toUpperCase()} by ${escapeHtml(r.humanReview.reviewer)} on ${escapeHtml(r.humanReview.date)}` : 'none recorded'}</p>
<details><summary>Checks</summary><pre>${escapeHtml(JSON.stringify(r.checks, null, 2))}</pre></details>
${r.lineDifference ? `<details open><summary>First line-break difference (page ${r.lineDifference.page}, line ${r.lineDifference.lineIndex + 1})</summary><p><strong>FactsPDF:</strong> ${escapeHtml(r.lineDifference.factsLine ?? '(missing)')}</p><p><strong>Chrome:</strong> ${escapeHtml(r.lineDifference.chromeLine ?? '(missing)')}</p></details>` : ''}
<details><summary>Page evidence</summary>${pagePairs}</details></section>`;
}).join('\n');
const html = `<!doctype html><html><head><meta charset="utf-8"><title>FactsPDF real-world validation</title><style>
body{font:14px/1.5 system-ui,sans-serif;max-width:1200px;margin:24px auto;padding:0 20px;color:#172033}
h1{margin-bottom:4px}.notice{background:#fff4d6;border:1px solid #d9a400;padding:12px;border-radius:6px}
.summary{display:flex;gap:12px;flex-wrap:wrap;margin:18px 0}.card{border:1px solid #cbd5e1;border-radius:8px;padding:12px 18px;min-width:130px}
.case{border:1px solid #cbd5e1;border-radius:8px;padding:16px;margin:18px 0}.case.passed{border-left:6px solid #15803d}.case.failed,.case.refused{border-left:6px solid #b91c1c}
.pages{display:grid;grid-template-columns:1fr 1fr;gap:16px;margin:12px 0}figure{margin:0}img{max-width:100%;border:1px solid #94a3b8}pre{white-space:pre-wrap;background:#f8fafc;padding:10px;overflow:auto}
</style></head><body><h1>FactsPDF real-world document validation</h1>
<p>${escapeHtml(manifest.name)} · ${escapeHtml(manifest.kind)} · generated ${escapeHtml(report.generatedAt)}</p>
<div class="notice">${escapeHtml(report.corpus.note)}${rate.targetProven ? '' : ` The ${TARGET_RATE * 100}% target is not proven: ${escapeHtml(rate.notProvenBecause.join('; '))}.`}</div>
<div class="summary"><div class="card"><strong>${rate.passed} / ${rate.documents}</strong><br>rendered like Chrome (${rate.scope})</div><div class="card"><strong>${percent(rate.rate)}</strong><br>rate; 95% range ${percent(rate.interval95?.low)}–${percent(rate.interval95?.high)}</div><div class="card"><strong>${counts.failed}</strong><br>failed</div><div class="card"><strong>${counts.refused}</strong><br>refused</div><div class="card"><strong>${rate.audit.reviewed} / ${rate.audit.sample.length}</strong><br>audit sample reviewed</div></div>
${rows}<p>Generated by <code>tools/realworld-validate/run.ts</code>. Grammar feature score is deliberately not used in this report.</p></body></html>`;
writeFileSync(resolve(outDir, 'index.html'), html);
console.log(JSON.stringify({ out: outDir, summary: report.summary, results: results.map((r) => ({ id: r.case.id, status: r.status, failures: r.failureReasons })) }, null, 2));