import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';

export interface FontFaceSpec {
  family: string;
  path: string;
  weight?: number;
  style?: 'normal' | 'italic';
}

export interface ResourceBinding {
  kind: 'stylesheet' | 'image' | 'fontResource';
  /** Exact href, src or @font-face URL text used by the HTML/CSS input. */
  name: string;
  /** Local file path relative to the repository root. */
  path: string;
  /** Whether the real CLI can bind this resource (simple image names only); browser-only assets omit it. */
  cli?: boolean;
}

export interface CaseSpec {
  id: string;
  title: string;
  category: string;
  split: 'dev' | 'holdout';
  source: string;
  description: string;
  fonts?: FontFaceSpec[];
  /** Also register the first regular/bold/italic/bold-italic faces as the CLI default chain (for documents without font-family). */
  defaultFontRoles?: boolean;
  cliArgs?: string[];
  referenceCss?: string;
  bindings?: ResourceBinding[];
  orderedPatterns?: string[];
  expectedTextFile?: string;
  notes?: string;
}

export interface Manifest {
  schemaVersion: 1;
  kind: 'seed-regression' | 'public-real-sample' | 'representative-sample';
  name: string;
  description: string;
  cases: CaseSpec[];
}

export interface HumanReview {
  sourceSha256: string;
  factsPdfSha256: string;
  chromePdfSha256: string;
  reviewer: string;
  date: string;
  verdict: 'pass' | 'fail';
  notes: string;
}

export interface ReviewLedger {
  schemaVersion: 1;
  reviews: Record<string, HumanReview[]>;
}

export const REVIEW_POLICY = 'real-world-visual-v2';

export function sha256(data: Uint8Array | string): string {
  return createHash('sha256').update(data).digest('hex');
}

/** Hash of a PDF without its creation and modification times, so printing the same page again keeps its reviews. */
export function pdfContentSha256(pdf: Uint8Array): string {
  const text = Buffer.from(pdf).toString('latin1').replace(/\/(CreationDate|ModDate)\s*\([^)]*\)/g, '/$1()');
  return sha256(Buffer.from(text, 'latin1'));
}

export function sha256File(path: string): string {
  return sha256(readFileSync(path));
}

export function assertManifest(value: unknown): asserts value is Manifest {
  const manifest = value as Partial<Manifest> | undefined;
  if (!manifest || manifest.schemaVersion !== 1) throw new Error('Real-world manifest needs schemaVersion 1.');
  if (manifest.kind !== 'seed-regression' && manifest.kind !== 'public-real-sample' && manifest.kind !== 'representative-sample') {
    throw new Error('Real-world manifest kind must be seed-regression, public-real-sample or representative-sample.');
  }
  if (!Array.isArray(manifest.cases) || manifest.cases.length === 0) throw new Error('Real-world manifest has no cases.');
  const ids = new Set<string>();
  for (const item of manifest.cases) {
    const c = item as Partial<CaseSpec>;
    if (!c.id || ids.has(c.id)) throw new Error(`Missing or duplicate real-world case id: ${c.id}`);
    ids.add(c.id);
    if (!c.title || !c.category || !c.source || !c.description) throw new Error(`Incomplete real-world case: ${c.id}`);
    if (c.split !== 'dev' && c.split !== 'holdout') throw new Error(`Case ${c.id} must be dev or holdout.`);
    for (const face of c.fonts ?? []) {
      if (!face.family || !face.path) throw new Error(`Case ${c.id} has an incomplete font face.`);
    }
    // The Chrome reference prints on A4 with the CLI's default margins, so these options would compare two different
    // papers. A page width and height stay allowed: filings use them for Chrome's own rounding of A4.
    const paper = (c.cliArgs ?? []).find((arg) => /^--(page-size|landscape|margin)$/.test(arg));
    if (paper) throw new Error(`Case ${c.id} sets ${paper}, which the Chrome reference does not get; use an @page rule instead.`);
  }
}

/** A misspelt verdict must not count as a finished review. */
export function assertReviewLedger(value: unknown): asserts value is ReviewLedger {
  const ledger = value as Partial<ReviewLedger> | undefined;
  if (!ledger || ledger.schemaVersion !== 1 || typeof ledger.reviews !== 'object' || ledger.reviews === null) {
    throw new Error('Review ledger needs schemaVersion 1 and reviews.');
  }
  for (const [id, entries] of Object.entries(ledger.reviews)) {
    if (!Array.isArray(entries)) throw new Error(`Reviews of ${id} must be a list.`);
    for (const entry of entries as Partial<HumanReview>[]) {
      if (entry.verdict !== 'pass' && entry.verdict !== 'fail') throw new Error(`A review of ${id} needs the verdict pass or fail.`);
      if (!entry.sourceSha256 || !entry.factsPdfSha256 || !entry.chromePdfSha256 || !entry.reviewer || !entry.date) {
        throw new Error(`A review of ${id} is incomplete.`);
      }
    }
  }
}

const NAMED_ENTITIES: Readonly<Record<string, string>> = {
  nbsp: '\u00a0', amp: '&', lt: '<', gt: '>', quot: '"', apos: "'",
  copy: '\u00a9', reg: '\u00ae', trade: '\u2122', sect: '\u00a7', para: '\u00b6', deg: '\u00b0', middot: '\u00b7',
  lsquo: '\u2018', rsquo: '\u2019', sbquo: '\u201a', ldquo: '\u201c', rdquo: '\u201d', bdquo: '\u201e', laquo: '\u00ab', raquo: '\u00bb',
  mdash: '\u2014', ndash: '\u2013', hellip: '\u2026', bull: '\u2022', dagger: '\u2020', shy: '\u00ad',
  ensp: '\u2002', emsp: '\u2003', thinsp: '\u2009', zwnj: '\u200c', zwj: '\u200d',
  euro: '\u20ac', pound: '\u00a3', yen: '\u00a5', cent: '\u00a2', times: '\u00d7', divide: '\u00f7', plusmn: '\u00b1', minus: '\u2212',
  frac12: '\u00bd', frac14: '\u00bc', frac34: '\u00be',
};

function decodeEntities(text: string): string {
  return text.replace(/&(?:#x([0-9a-f]+)|#(\d+)|([a-z][a-z0-9]*));/gi, (whole, hex?: string, decimal?: string, name?: string) => {
    if (hex) return String.fromCodePoint(Number.parseInt(hex, 16));
    if (decimal) return String.fromCodePoint(Number.parseInt(decimal, 10));
    return NAMED_ENTITIES[name!] ?? whole;
  });
}

/** Adds the reference-only style without moving the doctype, which would switch Chrome to quirks mode. */
export function withReferenceStyle(html: string, style: string): string {
  const headEnd = html.search(/<\/head\s*>/i);
  const doctype = html.search(/<!doctype\b/i);
  const at = headEnd >= 0 ? headEnd : doctype >= 0 ? html.indexOf('>', doctype) + 1 : 0;
  return html.slice(0, at) + style + html.slice(at);
}

/**
 * Gives Chrome the CLI's default paper: A4 with 36pt margins. Chrome rounds a paper size from the print options to
 * whole points, which moves the edge where it cuts the page's content; a page rule keeps the exact size. The rule
 * comes first, so page rules of the document still win.
 */
export function withDefaultPaper(html: string): string {
  const doctype = html.search(/<!doctype\b/i);
  const at = doctype >= 0 ? html.indexOf('>', doctype) + 1 : 0;
  return `${html.slice(0, at)}<style>@page { size: 210mm 297mm; margin: 36pt; }</style>${html.slice(at)}`;
}

/** Removes HTML comments in one forward scan; an unterminated comment runs to the end, as in a browser. */
function withoutComments(html: string): string {
  const kept: string[] = [];
  let from = 0;
  for (let start = html.indexOf('<!--'); start >= 0; start = html.indexOf('<!--', from)) {
    kept.push(html.slice(from, start));
    const end = html.indexOf('-->', start + 4);
    if (end < 0) return kept.join('');
    from = end + 3;
  }
  kept.push(html.slice(from));
  return kept.join('');
}

/** Visible source text for the default exact-content check. Generated CSS content and shadow DOM are not included. */
export function sourceVisibleText(html: string): string {
  const withoutHidden = withoutComments(html)
    .replace(/<(head|style|script|template|noscript|title)\b[^>]*>[\s\S]*?<\/\1\s*>/gi, ' ');
  return decodeEntities(withoutHidden.replace(/<[^>]*>/g, ' '));
}

/** Exact-content comparison ignores layout whitespace, soft hyphens and zero-width joiners only. */
export function normalizeText(text: string): string {
  return text.normalize('NFC').replace(/[\s\u00ad\u200b-\u200d\ufeff]+/g, '');
}

export function normalizeLine(line: string): string {
  return normalizeText(line);
}

const RIGHT_TO_LEFT = /[\u0590-\u08ff\ufb1d-\ufdff\ufe70-\ufeff]/;

/** One line (or a whole text) in the form two PDFs are compared in. Chrome writes Arabic as presentation
 * forms (the shaped glyphs' own code points, a lam-alef ligature as one of them) and in the order the glyphs
 * stand on the page, where FactsPDF writes the letters in reading order. So the presentation forms become
 * their letters, and text that holds a right-to-left letter is compared by its characters whatever their
 * order. A missing, extra or different character still differs, and text without such a letter is exact. */
export function comparableText(text: string): string {
  const letters = normalizeText(text).replace(/[\ufb50-\ufdff\ufe70-\ufefc]+/g, (forms) => forms.normalize('NFKC'));
  return RIGHT_TO_LEFT.test(letters) ? [...letters].sort().join('') : letters;
}

/** True when every normalized source character occurs in the rendered text in the same order.
 * Browsers add generated ordered-list markers and may expand ligatures; exact Chrome text equality is
 * checked separately, so this guard prevents source content from being dropped or reordered. */
export function isSubsequence(needle: string, haystack: string): boolean {
  if (needle.length === 0) return true;
  let index = 0;
  for (let i = 0; i < haystack.length && index < needle.length; i++) if (haystack[i] === needle[index]) index++;
  return index === needle.length;
}

/** Verifies that every word/number token from the source occurs at least as many times in the
 * rendered text. Geometry-based PDF reading order can differ from DOM order inside table rows, so
 * exact rendered order is checked against the Chrome reference; this guard catches dropped content. */
export function preservesSourceTokens(sourceText: string, renderedText: string): boolean {
  const tokenize = (value: string): string[] => value.normalize('NFC').match(/[\p{L}\p{N}]+/gu) ?? [];
  const available = new Map<string, number>();
  for (const token of tokenize(renderedText)) available.set(token, (available.get(token) ?? 0) + 1);
  for (const token of tokenize(sourceText)) {
    const count = available.get(token) ?? 0;
    if (count === 0) return false;
    available.set(token, count - 1);
  }
  return true;
}

export function isPdfHeader(bytes: Uint8Array): boolean {
  if (bytes.length < 16) return false;
  const head = Buffer.from(bytes.subarray(0, 8)).toString('latin1');
  const tail = Buffer.from(bytes.subarray(Math.max(0, bytes.length - 1024))).toString('latin1');
  return head.startsWith('%PDF-') && tail.includes('%%EOF');
}

export interface PdfPageInspection {
  width: number;
  height: number;
  text: string;
  lines: string[];
  lineGeometry: { text: string; slanted: string; x: number; right: number; rightIsSpace?: boolean; baseline: number; itemCount: number }[];
}

export interface PdfInspection {
  pages: number;
  fullText: string;
  pageData: PdfPageInspection[];
  title: string | null;
}

/** Pixels of one page pair that a reader could see differ; see visual.ts. */
export interface PageDefects {
  sizeMismatch: boolean;
  solidBlocks: number;
  missingInk: number;
  /** Places where one page has more ink than the other: a dotted, thinner or paler rule, for example. */
  unevenInk: number;
  /** Places where a rule is unbroken on one page and dotted or dashed on the other. */
  brokenRules: number;
}

export interface LineOffset {
  page: number;
  text: string;
  /** Largest move of the line's start, end or baseline, in points. */
  offset: number;
}

/** Text may sit this far from Chrome's before the line counts as misplaced. */
export const POSITION_TOLERANCE_PT = 1;

function printedLines(page: PdfPageInspection): PdfPageInspection['lineGeometry'] {
  return page.lineGeometry.filter((line) => normalizeLine(line.text).length > 0);
}

/** The line furthest from its place in Chrome, for pages whose lines already hold the same text. */
export function largestLineOffset(facts: readonly PdfPageInspection[], chrome: readonly PdfPageInspection[]): LineOffset | null {
  let worst: LineOffset | null = null;
  for (let page = 0; page < Math.min(facts.length, chrome.length); page++) {
    const own = printedLines(facts[page]);
    const reference = printedLines(chrome[page]);
    for (let line = 0; line < Math.min(own.length, reference.length); line++) {
      const offset = Math.max(
        Math.abs(own[line].x - reference[line].x),
        // A right edge that is the advance of a trailing space says nothing about where the ink ends.
        own[line].rightIsSpace || reference[line].rightIsSpace ? 0 : Math.abs(own[line].right - reference[line].right),
        Math.abs(own[line].baseline - reference[line].baseline),
      );
      if (worst === null || offset > worst.offset) worst = { page: page + 1, text: reference[line].text, offset };
    }
  }
  return worst;
}

/** The first line whose italic text differs. Slanting keeps a glyph's ink in place, so page pixels cannot show it. */
export function slantDifference(facts: readonly PdfPageInspection[], chrome: readonly PdfPageInspection[]): { page: number; text: string } | null {
  for (let page = 0; page < Math.min(facts.length, chrome.length); page++) {
    const own = printedLines(facts[page]);
    const reference = printedLines(chrome[page]);
    const line = reference.findIndex((entry, index) => index < own.length && normalizeLine(entry.slanted) !== normalizeLine(own[index].slanted));
    if (line >= 0) return { page: page + 1, text: reference[line].text };
  }
  return null;
}

export interface DocumentChecks {
  cli: boolean;
  factsPdfValid: boolean;
  chromeReference: boolean;
  pageCountEqual: boolean;
  textMatchesSource: boolean;
  textMatchesChrome: boolean;
  chromeReferenceTextMatchesSource: boolean;
  lineBreaksEqual: boolean;
  linePositionsEqual: boolean;
  italicsEqual: boolean;
  orderedPatternsMatched: boolean;
  pagesLookEqual: boolean;
}

export interface VisualPageMetric extends PageDefects {
  page: number;
}

export type DocumentStatus = 'passed' | 'failed' | 'refused';

export interface DocumentResult {
  case: CaseSpec;
  status: DocumentStatus;
  machinePass: boolean;
  checks: DocumentChecks;
  failureReasons: string[];
  cliExitCode: number | null;
  cliCode: string | null;
  cliStdout: string;
  cliStderr: string;
  factsPdfSha256: string | null;
  chromePdfSha256: string | null;
  sourceSha256: string;
  factsPages: number | null;
  chromePages: number | null;
  factsPdfBytes: number | null;
  chromePdfBytes: number | null;
  factsTextLength: number | null;
  chromeTextLength: number | null;
  sourceTextLength: number;
  orderedPatternMatches: { pattern: string; index: number }[];
  lineDifference: { page: number; lineIndex: number; factsLine: string | null; chromeLine: string | null; facts: string[]; chrome: string[] } | null;
  largestLineOffset: LineOffset | null;
  /** Every page of a document that passes all other checks; a sample of a document that already failed. */
  visual: { pages: VisualPageMetric[] };
  humanReview: HumanReview | null;
  evidence: {
    factsPdf: string | null;
    chromePdf: string | null;
    factsPages: string[];
    chromePages: string[];
  };
  error: string | null;
}