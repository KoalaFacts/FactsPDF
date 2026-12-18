import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { spawnSync } from 'node:child_process';
import { dirname, extname, relative, resolve } from 'node:path';
import { Chromium, PRINT_OPTIONS } from '../compat-render/chromium.ts';
import { Store } from '../compat-render/store.ts';
import { loadEnvironment } from '../compat-render/environment.ts';
import { encodePng } from '../compat-render/png.ts';
import { inspectPdf } from './pdf.ts';
import { strictPixelDiff } from './visual.ts';
import {
  assertManifest,
  isPdfHeader,
  preservesSourceTokens,
  normalizeLine,
  normalizeText,
  sha256,
  sha256File,
  sourceVisibleText,
  type CaseSpec,
  type DocumentResult,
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
const calibrationPath = resolve(root, 'artifacts/real-validation/calibration.json');
const calibration = existsSync(calibrationPath) ? JSON.parse(readFileSync(calibrationPath, 'utf8')) : null;
const compatPackage = JSON.parse(readFileSync(resolve(root, 'tools/compat-render/package.json'), 'utf8'));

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
  const chromeHtml = source.includes('</head>') ? source.replace('</head>', `${referenceStyle}</head>`) : `${referenceStyle}${source}`;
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
      // Chrome's own default paper is US Letter, while the CLI defaults to A4 with 36pt margins.
      // Documents that declare @page keep their CSS page geometry; all others print on the CLI default.
      const chromePdf = await chromium.print(chromeHtml, resources, /@page\b/i.test(chromeHtml)
        ? undefined
        : { printOptions: { ...PRINT_OPTIONS, width: '8.267in', height: '11.692917in', margin: { top: '0.5in', right: '0.5in', bottom: '0.5in', left: '0.5in' } } });
      if (!chromePdf) throw new Error('Chromium print returned no PDF.');
      writeFileSync(chromePdfPath, chromePdf);
      chromePdfBytes = new Uint8Array(chromePdf);
      chromeInspection = await inspectPdf(chromePdfBytes);
    } catch (failure) {
      error = `${error ? error + ' ' : ''}Chrome reference failed: ${failure instanceof Error ? failure.message : String(failure)}`;
      chromeInspection = null;
    }
  }

  const factsNorm = factsInspection ? normalizeText(factsInspection.fullText) : '';
  const chromeNorm = chromeInspection ? normalizeText(chromeInspection.fullText) : '';
  const textMatchesSource = Boolean(factsInspection) && preservesSourceTokens(expectedSource, factsInspection.fullText);
  const textMatchesChrome = Boolean(factsInspection && chromeInspection) && factsNorm === chromeNorm;
  const chromeReferenceTextMatchesSource = Boolean(chromeInspection) && preservesSourceTokens(expectedSource, chromeInspection.fullText);
  const pageCountEqual = Boolean(factsInspection && chromeInspection && factsInspection.pages === chromeInspection.pages);
  let lineBreaksEqual = pageCountEqual;
  let lineDifference: DocumentResult['lineDifference'] = null;
  if (pageCountEqual && factsInspection && chromeInspection) {
    for (let i = 0; i < factsInspection.pages; i++) {
      const fa = factsInspection.pageData[i].lines.map(normalizeLine).filter((line) => line.length > 0);
      const ca = chromeInspection.pageData[i].lines.map(normalizeLine).filter((line) => line.length > 0);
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

  const visualPages: VisualPageMetric[] = [];
  if (factsPdfBytes && chromePdfBytes) {
    try {
      const sharedPages = Math.min(factsInspection?.pages ?? 0, chromeInspection?.pages ?? 0);
      // Rasterizing every page of a real 100+ page filing exhausts the review buffer. Text, page count
      // and line checks still cover every page; visual evidence is sampled evenly for huge documents.
      const sampledPages = sharedPages > 8
        ? [...new Set(Array.from({ length: 6 }, (_, index) => 1 + Math.round(index * (sharedPages - 1) / 5)))]
        : sharedPages > 0 ? Array.from({ length: sharedPages }, (_, index) => index + 1) : undefined;
      const factsRasters = await chromium.raster(Buffer.from(factsPdfBytes), sampledPages);
      const chromeRasters = await chromium.raster(Buffer.from(chromePdfBytes), sampledPages);
      mkdirSync(resolve(caseOut, 'factspdf-pages'), { recursive: true });
      mkdirSync(resolve(caseOut, 'chrome-pages'), { recursive: true });
      for (let i = 0; i < factsRasters.length; i++) {
        const page = sampledPages?.[i] ?? i + 1;
        const name = `factspdf-pages/page-${String(page).padStart(2, '0')}.png`;
        factsPngs.push(name);
        writeFileSync(resolve(caseOut, name), encodePng(factsRasters[i]));
      }
      for (let i = 0; i < chromeRasters.length; i++) {
        const page = sampledPages?.[i] ?? i + 1;
        const name = `chrome-pages/page-${String(page).padStart(2, '0')}.png`;
        chromePngs.push(name);
        writeFileSync(resolve(caseOut, name), encodePng(chromeRasters[i]));
      }
      for (let i = 0; i < Math.min(factsRasters.length, chromeRasters.length); i++) {
        visualPages.push({ page: sampledPages?.[i] ?? i + 1, ...strictPixelDiff(chromeRasters[i], factsRasters[i]) });
      }
    } catch (failure) {
      // Visual rasters are diagnostic evidence; a raster-budget limit must not invalidate PDF/text checks.
      factsPngs.length = 0;
      chromePngs.length = 0;
    }
  }
  const visualTotal = visualPages.reduce((sum, page) => sum + page.totalPixels, 0);
  const visualDifferent = visualPages.reduce((sum, page) => sum + page.differentPixels, 0);
  const visualAggregatePct = visualTotal > 0 ? visualDifferent / visualTotal : null;
  const visualMaxPct = visualPages.length > 0 ? Math.max(...visualPages.map((page) => page.differentPct)) : null;
  const visualMeanAbs = visualPages.length > 0 ? visualPages.reduce((sum, page) => sum + page.meanAbsChannelDelta, 0) / visualPages.length : null;

  const factsPdfSha256 = factsPdfBytes ? sha256(factsPdfBytes) : null;
  const chromePdfSha256 = chromePdfBytes ? sha256(chromePdfBytes) : null;
  const review = (reviewLedger.reviews[spec.id] ?? []).find((entry) =>
    entry.sourceSha256 === sourceSha256 && entry.factsPdfSha256 === factsPdfSha256 && entry.chromePdfSha256 === chromePdfSha256) ?? null;
  const humanReview: HumanReview | null = review && review.verdict === 'pass' ? review : null;
  if (review && review.verdict === 'fail') error = `${error ? error + ' ' : ''}Human review failed: ${review.notes}`;

  const checks: DocumentResult['checks'] = {
    cli: cliOk,
    factsPdfValid: Boolean(factsInspection),
    chromeReference: Boolean(chromeInspection),
    pageCountEqual,
    textMatchesSource,
    textMatchesChrome,
    chromeReferenceTextMatchesSource,
    lineBreaksEqual,
    orderedPatternsMatched,
    humanReview: Boolean(humanReview),
  };
  const machineChecks = [checks.cli, checks.factsPdfValid, checks.chromeReference, checks.pageCountEqual, checks.textMatchesSource, checks.textMatchesChrome, checks.lineBreaksEqual, checks.orderedPatternsMatched];
  const machinePass = machineChecks.every(Boolean) && !error;
  const failureReasons: string[] = [];
  if (!checks.cli) failureReasons.push(cliCode ? `CLI refused with ${cliCode}` : `CLI exited ${cliExitCode}`);
  else {
    if (!checks.factsPdfValid) failureReasons.push('FactsPDF output is unreadable or incomplete');
    if (!checks.chromeReference) failureReasons.push('Chrome reference print/inspection failed');
    if (checks.chromeReference && !checks.pageCountEqual) failureReasons.push(`page count differs (FactsPDF ${factsInspection?.pages ?? '?'} vs Chrome ${chromeInspection?.pages ?? '?'})`);
    if (factsInspection && !checks.textMatchesSource) failureReasons.push('searchable text is missing words or numbers from the source');
    if (factsInspection && chromeInspection && !checks.textMatchesChrome) failureReasons.push('searchable text differs from Chrome reference');
    if (!checks.lineBreaksEqual) failureReasons.push('line breaking differs from Chrome reference');
    if (!checks.orderedPatternsMatched) failureReasons.push('required ordered content patterns are missing');
  }
  if (humanReview?.verdict === 'fail') failureReasons.push(`human review failed: ${humanReview.notes}`);
  if (error) failureReasons.push(error);

  let status: DocumentResult['status'];
  if (!cliOk) status = cliCode ? 'refused' : 'failed';
  else if (!machinePass) status = 'failed';
  else if (humanReview) status = 'passed';
  else status = 'needs-human-review';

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
    visual: {
      aggregateDifferentPct: visualAggregatePct,
      maxPageDifferentPct: visualMaxPct,
      meanAbsChannelDelta: visualMeanAbs,
      pages: visualPages,
    },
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
  needsHumanReview: results.filter((r) => r.status === 'needs-human-review').length,
  failed: results.filter((r) => r.status === 'failed').length,
  refused: results.filter((r) => r.status === 'refused').length,
};
const evaluated = results.length;
const machinePassed = results.filter((r) => r.machinePass).length;
const fullyReviewed = results.every((r) => r.humanReview !== null || !r.machinePass);
const passRate = evaluated > 0 ? counts.passed / evaluated : null;
const report = {
  schemaVersion: 1,
  policy: 'real-world-visual-v1',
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
    calibrationAllPassed: calibration?.allPassed ?? false,
  },
  summary: {
    documents: evaluated,
    counts,
    machinePassed,
    machinePassRate: evaluated > 0 ? machinePassed / evaluated : null,
    passedWithHumanReview: counts.passed,
    passedRate: passRate,
    rateMeaningful: manifest.kind !== 'seed-regression' && fullyReviewed && counts.passed > 0,
  },
  results,
};
writeFileSync(resolve(outDir, 'report.json'), JSON.stringify(report, null, 2) + '\n');

const rows = results.map((r) => {
  const badge = r.status === 'passed' ? 'PASS' : r.status === 'needs-human-review' ? 'REVIEW' : r.status === 'refused' ? 'REFUSED' : 'FAIL';
  const reasons = r.failureReasons.length ? r.failureReasons.map(escapeHtml).join('<br>') : '—';
  const pagePairs = r.evidence.chromePages.map((chrome, index) => {
    const facts = r.evidence.factsPages[index];
    return `<div class="pages"><figure><figcaption>Chrome page ${index + 1}</figcaption><img src="cases/${escapeHtml(r.case.id)}/${escapeHtml(chrome)}"></figure><figure><figcaption>FactsPDF page ${index + 1}</figcaption><img src="cases/${escapeHtml(r.case.id)}/${facts ? escapeHtml(facts) : ''}"></figure></div>`;
  }).join('\n');
  return `<section class="case ${r.status}"><h2>${badge} · ${escapeHtml(r.case.id)} — ${escapeHtml(r.case.title)}</h2>
<p><strong>Category:</strong> ${escapeHtml(r.case.category)} · <strong>Split:</strong> ${escapeHtml(r.case.split)}</p>
<p>${escapeHtml(r.case.description)}</p>
<p><strong>Pages:</strong> FactsPDF ${r.factsPages ?? '—'} / Chrome ${r.chromePages ?? '—'} · <strong>PDF size:</strong> FactsPDF ${r.factsPdfBytes ?? '—'} B / Chrome ${r.chromePdfBytes ?? '—'} B · <strong>Visible text:</strong> source ${r.sourceTextLength} / FactsPDF ${r.factsTextLength ?? '—'} / Chrome ${r.chromeTextLength ?? '—'} non-whitespace characters</p>
<p><strong>Visual diagnostic:</strong> ${r.visual.aggregateDifferentPct === null ? '—' : (r.visual.aggregateDifferentPct * 100).toFixed(2) + '% aggregate; max page ' + ((r.visual.maxPageDifferentPct ?? 0) * 100).toFixed(2) + '%'} (strict colour tolerance 8, no spatial tolerance; not a standalone pass gate)</p>
<p><strong>Failure reasons:</strong> ${reasons}</p>
<p><strong>Human review:</strong> ${r.humanReview ? `PASS by ${escapeHtml(r.humanReview.reviewer)} on ${escapeHtml(r.humanReview.date)}` : 'pending / not recorded'}</p>
<details><summary>Checks</summary><pre>${escapeHtml(JSON.stringify(r.checks, null, 2))}</pre></details>
${r.lineDifference ? `<details open><summary>First line-break difference (page ${r.lineDifference.page}, line ${r.lineDifference.lineIndex + 1})</summary><p><strong>FactsPDF:</strong> ${escapeHtml(r.lineDifference.factsLine ?? '(missing)')}</p><p><strong>Chrome:</strong> ${escapeHtml(r.lineDifference.chromeLine ?? '(missing)')}</p></details>` : ''}
<details><summary>Page evidence</summary>${pagePairs}</details></section>`;
}).join('\n');
const html = `<!doctype html><html><head><meta charset="utf-8"><title>FactsPDF real-world validation</title><style>
body{font:14px/1.5 system-ui,sans-serif;max-width:1200px;margin:24px auto;padding:0 20px;color:#172033}
h1{margin-bottom:4px}.notice{background:#fff4d6;border:1px solid #d9a400;padding:12px;border-radius:6px}
.summary{display:flex;gap:12px;flex-wrap:wrap;margin:18px 0}.card{border:1px solid #cbd5e1;border-radius:8px;padding:12px 18px;min-width:130px}
.case{border:1px solid #cbd5e1;border-radius:8px;padding:16px;margin:18px 0}.case.passed{border-left:6px solid #15803d}.case.failed,.case.refused{border-left:6px solid #b91c1c}.case.needs-human-review{border-left:6px solid #b45309}
.pages{display:grid;grid-template-columns:1fr 1fr;gap:16px;margin:12px 0}figure{margin:0}img{max-width:100%;border:1px solid #94a3b8}pre{white-space:pre-wrap;background:#f8fafc;padding:10px;overflow:auto}
</style></head><body><h1>FactsPDF real-world document validation</h1>
<p>${escapeHtml(manifest.name)} · ${escapeHtml(manifest.kind)} · generated ${escapeHtml(report.generatedAt)}</p>
<div class="notice">${escapeHtml(report.corpus.note)}${(report.corpus.representative || report.corpus.publicRealSample) && !report.summary.rateMeaningful ? ' A pass rate is not published until every machine-passing document has a matching independent human review.' : ''}</div>
<div class="summary"><div class="card"><strong>${counts.passed}</strong><br>passed (human review)</div><div class="card"><strong>${counts.needsHumanReview}</strong><br>machine pass · review pending</div><div class="card"><strong>${counts.failed}</strong><br>failed</div><div class="card"><strong>${counts.refused}</strong><br>refused</div><div class="card"><strong>${evaluated}</strong><br>documents</div></div>
${rows}<p>Generated by <code>tools/realworld-validate/run.ts</code>. Grammar feature score is deliberately not used in this report.</p></body></html>`;
writeFileSync(resolve(outDir, 'index.html'), html);
console.log(JSON.stringify({ out: outDir, summary: report.summary, results: results.map((r) => ({ id: r.case.id, status: r.status, failures: r.failureReasons, visualPct: r.visual.aggregateDifferentPct })) }, null, 2));