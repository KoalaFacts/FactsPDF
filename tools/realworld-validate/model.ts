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

export const REVIEW_POLICY = 'real-world-visual-v1';

export function sha256(data: Uint8Array | string): string {
  return createHash('sha256').update(data).digest('hex');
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
  }
}

function decodeEntities(text: string): string {
  return text.replace(/&(#x[0-9a-f]+|#\d+|nbsp|amp|lt|gt|quot|apos|copy|reg|trade|mdash|ndash|hellip|euro|pound|yen|cent);/gi, (whole, body: string) => {
    const lower = body.toLowerCase();
    if (lower.startsWith('#x')) return String.fromCodePoint(Number.parseInt(lower.slice(2), 16));
    if (lower.startsWith('#')) return String.fromCodePoint(Number.parseInt(lower.slice(1), 10));
    switch (lower) {
      case 'nbsp': return '\u00a0';
      case 'amp': return '&';
      case 'lt': return '<';
      case 'gt': return '>';
      case 'quot': return '"';
      case 'apos': return "'";
      case 'copy': return '\u00a9';
      case 'reg': return '\u00ae';
      case 'trade': return '\u2122';
      case 'mdash': return '\u2014';
      case 'ndash': return '\u2013';
      case 'hellip': return '\u2026';
      case 'euro': return '\u20ac';
      case 'pound': return '\u00a3';
      case 'yen': return '\u00a5';
      case 'cent': return '\u00a2';
      default: return whole;
    }
  });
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
  lineGeometry: { text: string; x: number; baseline: number; itemCount: number }[];
}

export interface PdfInspection {
  pages: number;
  fullText: string;
  pageData: PdfPageInspection[];
  title: string | null;
}

export interface StrictDiff {
  widthMismatch: boolean;
  heightMismatch: boolean;
  differentPixels: number;
  overlapPixels: number;
  totalPixels: number;
  differentPct: number;
  meanAbsChannelDelta: number;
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
  orderedPatternsMatched: boolean;
  humanReview: boolean;
}

export interface VisualPageMetric extends StrictDiff {
  page: number;
}

export interface DocumentResult {
  case: CaseSpec;
  status: 'passed' | 'needs-human-review' | 'failed' | 'refused';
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
  visual: {
    aggregateDifferentPct: number | null;
    maxPageDifferentPct: number | null;
    meanAbsChannelDelta: number | null;
    pages: VisualPageMetric[];
  };
  humanReview: HumanReview | null;
  evidence: {
    factsPdf: string | null;
    chromePdf: string | null;
    factsPages: string[];
    chromePages: string[];
  };
  error: string | null;
}