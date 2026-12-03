import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { basename, join, posix, relative, resolve } from 'node:path';
import type { Case } from '../cases.ts';
import type { Resource } from '../host.ts';
import { hash } from '../store.ts';
import {
  extractHelpLinks,
  extractTagAttributes,
  featuresFromHelpLinks,
  forEachStartTag,
  specOfRelPath,
  stripHtmlComments,
} from './features.ts';
import { WPT_COMMIT, WPT_TEST_ROOTS } from './pin.ts';
import {
  WPT_ORIGIN,
  collectWptResources,
  resolveDocumentBaseUrl,
  stripAuthorCss,
  stripWptHarnessLinks,
} from './resources.ts';

export type ExclusionReason =
  | 'crash'
  | 'manual'
  | 'testharness'
  | 'server-substitution'
  | 'javascript'
  | 'embedded-or-media'
  | 'animation'
  | 'scrollbars';

export type WptKind = 'reftest' | 'print-reftest' | 'visual';

export interface WptCase extends Case {
  urlPath: string;
  contentType: 'text/html; charset=utf-8' | 'application/xhtml+xml; charset=utf-8';
  rawDocument: true;
  inertControl?: string;
  spec: string;
  kind: WptKind;
  features: string[];
}

export interface WptManifest {
  wptCommit: string;
  importerHash: string;
  counts: {
    discovered: number;
    imported: number;
    skippedSupport: number;
    excludedTotal: number;
    byKind: Record<WptKind, number>;
    bySpec: Record<string, { total: number; reftest: number; 'print-reftest': number; visual: number }>;
  };
  excluded: Record<ExclusionReason, number>;
  byFeature: Record<string, string[]>;
  printReftests: string[];
  visualTests: string[];
}

const SKIP_DIRS = new Set([
  'support',
  'resources',
  'reference',
  'references',
  'ref',
  'tools',
  'helpers',
  'common',
  'fixtures',
  'include',
  'includes',
  'data',
  'media',
  'images',
  'fonts',
  '.git',
]);

const TEST_EXTENSIONS = ['.html', '.htm', '.xht', '.xhtml'] as const;

function hasTestExtension(fileName: string): boolean {
  const lower = fileName.toLowerCase();
  return TEST_EXTENSIONS.some((ext) => lower.endsWith(ext));
}

function isXhtml(relPath: string): boolean {
  const lower = relPath.toLowerCase();
  return lower.endsWith('.xht') || lower.endsWith('.xhtml');
}

function isSupportOrRefFilename(fileName: string): boolean {
  return (
    /(?:-ref|-notref|-iframe|-frame|-helper|-sub|-support|-inc)\.(?:html?|xht|xhtml)$/i.test(fileName) ||
    /^(?:ref|reference|notref)-/i.test(fileName) ||
    /-ref-/i.test(fileName) ||
    /^support[-_.]/i.test(fileName)
  );
}

function extractRefLinks(cleanedHtml: string, xhtml: boolean): string[] {
  const refs: string[] = [];
  forEachStartTag(
    cleanedHtml,
    (tagName, attrText) => {
      if (tagName !== 'link') return;
      const attrs = extractTagAttributes(attrText);
      const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
      if ((relTokens.includes('match') || relTokens.includes('mismatch')) && attrs.href) {
        const href = attrs.href.trim();
        if (href && !href.startsWith('#')) {
          refs.push(href);
        }
      }
    },
    { isXhtml: xhtml, skipRawTextBodies: true },
  );
  return refs;
}

function resolveRefTarget(docBaseUrl: URL, href: string): string | undefined {
  let resolved: URL;
  try {
    resolved = new URL(href, docBaseUrl);
  } catch {
    return undefined;
  }
  if (resolved.origin !== WPT_ORIGIN) return undefined;
  let decoded: string;
  try {
    decoded = decodeURIComponent(resolved.pathname);
  } catch {
    return undefined;
  }
  const normalized = posix.normalize(decoded.replace(/^\/+/, ''));
  if (!normalized || normalized.startsWith('..') || normalized.endsWith('/')) return undefined;
  return normalized;
}

function computeImporterHash(): string {
  const dir = import.meta.dirname;
  const files = readdirSync(dir)
    .filter((file) => file.endsWith('.ts') && !file.endsWith('.test.ts'))
    .sort();
  const parts: (string | Uint8Array)[] = ['wpt-importer-v1'];
  for (const file of files) {
    parts.push(file, readFileSync(join(dir, file)));
  }
  return hash(...parts);
}

function walkCandidates(wptRoot: string): string[] {
  const files: string[] = [];
  const visit = (absDir: string): void => {
    if (!existsSync(absDir)) return;
    const entries = readdirSync(absDir, { withFileTypes: true }).sort((a, b) =>
      a.name < b.name ? -1 : a.name > b.name ? 1 : 0,
    );
    for (const entry of entries) {
      const absPath = join(absDir, entry.name);
      if (entry.isDirectory()) {
        if (!SKIP_DIRS.has(entry.name.toLowerCase())) {
          visit(absPath);
        }
        continue;
      }
      if (!entry.isFile() || !hasTestExtension(entry.name)) continue;
      if (isSupportOrRefFilename(entry.name)) continue;
      files.push(relative(wptRoot, absPath).replace(/\\/g, '/'));
    }
  };

  for (const root of WPT_TEST_ROOTS) {
    visit(join(wptRoot, root));
  }
  return files.sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
}

const INERT_SCRIPT_TYPES = new Set(['application/json', 'application/ld+json', 'text/plain', 'importmap']);
const EMBEDDED_OR_MEDIA_TAGS = new Set([
  'iframe',
  'frame',
  'frameset',
  'object',
  'embed',
  'applet',
  'video',
  'audio',
  'canvas',
  'portal',
  'fencedframe',
]);

const WPT_SUB_RE = /\{\{\s*(?:hosts|ports|domains|location|GET|headers|fs|vars)\b|\{\{[a-zA-Z0-9_.\[\]():'"\s,-]+\}\}/;
const ANIMATION_RE =
  /@keyframes\b|\banimation-name\s*:|\banimation-duration\s*:|\banimation\s*:(?!\s*none\b)|\btransition-property\s*:|\btransition-duration\s*:|\btransition\s*:(?!\s*none\b)|\b(?:view|scroll)-timeline\b|<(?:animate|animateTransform|animateMotion|set)\b/i;
const SCROLLBAR_RE =
  /::-webkit-scrollbar|\bscrollbar-(?:gutter|width|color)\b|\bscroll-snap-|\boverscroll-behavior\b|\bscroll-behavior\b|\boverflow(?:-[xy])?\s*:\s*scroll\b/i;

function extractMetaFlags(cleanedHtml: string, xhtml: boolean): Set<string> {
  const flags = new Set<string>();
  forEachStartTag(
    cleanedHtml,
    (tagName, attrText) => {
      if (tagName !== 'meta') return;
      const attrs = extractTagAttributes(attrText);
      if ((attrs.name ?? '').toLowerCase() === 'flags' && attrs.content) {
        for (const token of attrs.content.toLowerCase().split(/\s+/)) {
          if (token) flags.add(token);
        }
      }
    },
    { isXhtml: xhtml, skipRawTextBodies: true },
  );
  return flags;
}

function detectHtmlExclusion(
  relPath: string,
  cleanedHtml: string,
  flags: ReadonlySet<string>,
  xhtml: boolean,
): ExclusionReason | undefined {
  const baseName = basename(relPath);

  if (/\.(?:sub|https|h2|window|any|worker)\./i.test(baseName) || WPT_SUB_RE.test(cleanedHtml)) {
    return 'server-substitution';
  }

  if (flags.has('interact')) {
    return 'manual';
  }

  let hasJsTagOrAttr = false;
  let hasEmbeddedOrMedia = false;
  forEachStartTag(
    cleanedHtml,
    (tagName, attrText) => {
      let attrs: Record<string, string> | undefined;
      if (tagName === 'script') {
        attrs = extractTagAttributes(attrText);
        const scriptType = (attrs.type ?? '').trim().toLowerCase();
        if (!INERT_SCRIPT_TYPES.has(scriptType)) {
          hasJsTagOrAttr = true;
        }
      } else if (EMBEDDED_OR_MEDIA_TAGS.has(tagName)) {
        hasEmbeddedOrMedia = true;
      }

      if (!hasJsTagOrAttr && /\bon[a-z]/i.test(attrText)) {
        attrs ??= extractTagAttributes(attrText);
        for (const key of Object.keys(attrs)) {
          if (/^on[a-z]+$/.test(key)) {
            hasJsTagOrAttr = true;
            break;
          }
        }
      }
    },
    { isXhtml: xhtml, skipRawTextBodies: true },
  );

  if (
    flags.has('dom') ||
    hasJsTagOrAttr ||
    /\bjavascript:/i.test(cleanedHtml) ||
    /\breftest-wait\b/i.test(cleanedHtml)
  ) {
    return 'javascript';
  }

  if (hasEmbeddedOrMedia) {
    return 'embedded-or-media';
  }

  if (
    flags.has('animated') ||
    /(?:^|\/)(?:animations?|css-animations|css-transitions|scroll-animations|web-animations|css-image-animation)(?:\/|$)/i.test(
      relPath,
    ) ||
    ANIMATION_RE.test(cleanedHtml)
  ) {
    return 'animation';
  }

  if (
    flags.has('scroll') ||
    /(?:^|\/)(?:css-scrollbars|css-scroll-snap|css-overscroll-behavior|css-scroll-anchoring|scroll-state|scroll-markers|scroll-initial-target|scrollsnapchange|scrollsnapchanging)(?:\/|$)/i.test(
      relPath,
    ) ||
    SCROLLBAR_RE.test(cleanedHtml)
  ) {
    return 'scrollbars';
  }

  return undefined;
}

function detectCssExclusion(combinedCss: string): ExclusionReason | undefined {
  if (!combinedCss) return undefined;
  if (WPT_SUB_RE.test(combinedCss)) return 'server-substitution';
  if (ANIMATION_RE.test(combinedCss)) return 'animation';
  if (SCROLLBAR_RE.test(combinedCss)) return 'scrollbars';
  return undefined;
}

function hashWptResources(resources: readonly Resource[], digestCache: Map<string, string>): string {
  if (resources.length === 0) return 'none';
  const parts: string[] = [];
  for (const r of resources) {
    let bytesDigest = digestCache.get(r.path);
    if (!bytesDigest) {
      bytesDigest = hash('resource-bytes-v1', readFileSync(r.path));
      digestCache.set(r.path, bytesDigest);
    }
    parts.push(r.kind, r.name, r.url ?? '', bytesDigest);
  }
  return hash(...parts);
}

function extractCharsetFromContentType(value: string): string | undefined {
  const match = value.match(/;\s*charset\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s;]+))/i);
  const label = (match?.[1] ?? match?.[2] ?? match?.[3] ?? '').trim();
  return label || undefined;
}

function detectCharsetFromHeaders(headersContent: string): string | undefined {
  for (const line of headersContent.split(/\r?\n/)) {
    const colon = line.indexOf(':');
    if (colon < 0) continue;
    if (line.slice(0, colon).trim().toLowerCase() === 'content-type') {
      const charset = extractCharsetFromContentType(line.slice(colon + 1));
      if (charset) return charset;
    }
  }
  return undefined;
}

function detectDocumentCharset(bytes: Uint8Array, options: { isXhtml: boolean; headersContent?: string }): string | undefined {
  if (options.headersContent) {
    const headerCharset = detectCharsetFromHeaders(options.headersContent);
    if (headerCharset) return headerCharset;
  }

  const head = Buffer.from(bytes.subarray(0, Math.min(bytes.length, 1024))).toString('latin1');
  if (options.isXhtml) {
    const xmlMatch = head.match(/^\s*<\?xml\b[^?]*\bencoding\s*=\s*(?:"([^"]*)"|'([^']*)')/i);
    const enc = (xmlMatch?.[1] ?? xmlMatch?.[2] ?? '').trim();
    return enc || undefined;
  }

  let foundCharset: string | undefined;
  forEachStartTag(
    head,
    (tagName, attrText) => {
      if (foundCharset !== undefined || tagName !== 'meta') return;
      const attrs = extractTagAttributes(attrText);
      let label = attrs.charset?.trim();
      if (!label && (attrs['http-equiv'] ?? '').trim().toLowerCase() === 'content-type' && attrs.content) {
        label = extractCharsetFromContentType(attrs.content);
      }
      if (label) {
        foundCharset = /^utf-?16(?:le|be)?$/i.test(label) ? 'utf-8' : label;
      }
    },
    { isXhtml: false },
  );
  return foundCharset;
}

export function decodeWptDocument(
  bytes: Uint8Array,
  options: { isXhtml: boolean; headersContent?: string },
): string | undefined {
  if (bytes.length >= 3 && bytes[0] === 0xef && bytes[1] === 0xbb && bytes[2] === 0xbf) {
    try {
      return new TextDecoder('utf-8', { fatal: true }).decode(bytes);
    } catch {
      return undefined;
    }
  }
  if (bytes.length >= 2 && bytes[0] === 0xfe && bytes[1] === 0xff) {
    try {
      return new TextDecoder('utf-16be', { fatal: true }).decode(bytes);
    } catch {
      return undefined;
    }
  }
  if (bytes.length >= 2 && bytes[0] === 0xff && bytes[1] === 0xfe) {
    try {
      return new TextDecoder('utf-16le', { fatal: true }).decode(bytes);
    } catch {
      return undefined;
    }
  }

  const declared = detectDocumentCharset(bytes, options);
  if (declared) {
    try {
      return new TextDecoder(declared, { fatal: true }).decode(bytes);
    } catch {
      try {
        return new TextDecoder('utf-8', { fatal: true }).decode(bytes);
      } catch {
        return undefined;
      }
    }
  }

  try {
    return new TextDecoder('utf-8', { fatal: true }).decode(bytes);
  } catch {
    return undefined;
  }
}

function hasUnsupportedDocumentHeaders(headersContent: string, xhtml: boolean): boolean {
  const expectedMime = xhtml ? 'application/xhtml+xml' : 'text/html';
  for (const rawLine of headersContent.split(/\r?\n/)) {
    const line = rawLine.trim();
    if (!line) continue;
    const colon = line.indexOf(':');
    if (colon < 0) return true;
    const name = line.slice(0, colon).trim().toLowerCase();
    const val = line.slice(colon + 1).trim();
    if (name === 'cache-control' || name === 'timing-allow-origin') continue;
    if (name === 'access-control-allow-origin' && val === '*') continue;
    if (name === 'content-type') {
      const mime = val.split(';')[0].trim().toLowerCase();
      if (mime !== expectedMime) return true;
      continue;
    }
    return true;
  }
  return false;
}

export function importWptSuite(
  wptDir: string,
  options: { commit?: string } = {},
): { cases: WptCase[]; manifest: WptManifest } {
  const wptRoot = resolve(wptDir);
  const candidates = walkCandidates(wptRoot);

  const htmlCache = new Map<string, string>();
  const reftestFiles = new Set<string>();
  const refTargets = new Set<string>();

  for (const relPath of candidates) {
    const absPath = join(wptRoot, relPath);
    const bytes = readFileSync(absPath);
    const headersPath = `${absPath}.headers`;
    const headersContent = existsSync(headersPath) ? readFileSync(headersPath, 'utf8') : undefined;
    const xhtmlDoc = isXhtml(relPath);
    if (headersContent !== undefined && hasUnsupportedDocumentHeaders(headersContent, xhtmlDoc)) continue;
    const html = decodeWptDocument(bytes, { isXhtml: xhtmlDoc, headersContent });
    if (html === undefined) continue;
    htmlCache.set(relPath, html);
    const cleanedHtml = stripHtmlComments(html, { isXhtml: xhtmlDoc });
    const refs = extractRefLinks(cleanedHtml, xhtmlDoc);
    if (refs.length > 0) {
      reftestFiles.add(relPath);
      const docBaseUrl = resolveDocumentBaseUrl(relPath, cleanedHtml, xhtmlDoc);
      for (const refHref of refs) {
        const target = resolveRefTarget(docBaseUrl, refHref);
        if (target) refTargets.add(target);
      }
    }
  }

  const excluded: Record<ExclusionReason, number> = {
    crash: 0,
    manual: 0,
    testharness: 0,
    'server-substitution': 0,
    javascript: 0,
    'embedded-or-media': 0,
    animation: 0,
    scrollbars: 0,
  };

  let skippedSupport = 0;
  const stylesheetTextCache = new Map<string, string | null>();
  const fileExistsCache = new Map<string, boolean>();
  const resourceDigestCache = new Map<string, string>();
  const cases: WptCase[] = [];
  const byFeatureMap = new Map<string, string[]>();
  const byKind: Record<WptKind, number> = {
    reftest: 0,
    'print-reftest': 0,
    visual: 0,
  };
  const bySpec: Record<string, { total: number; reftest: number; 'print-reftest': number; visual: number }> = {};
  const printReftests: string[] = [];
  const visualTests: string[] = [];

  for (const relPath of candidates) {
    const html = htmlCache.get(relPath);
    if (html === undefined) {
      skippedSupport++;
      continue;
    }
    const hasMatchOrMismatch = reftestFiles.has(relPath);

    if (refTargets.has(relPath) && !hasMatchOrMismatch) {
      skippedSupport++;
      continue;
    }

    const baseName = basename(relPath);
    if (/(?:^|[-_.])crash(?:[-_.]|$)/i.test(baseName) || /(?:^|\/)crashtests?(?:\/|$)/i.test(relPath)) {
      excluded.crash++;
      continue;
    }
    if (/(?:^|[-_.])manual(?:[-_.]|$)/i.test(baseName) || /(?:^|\/)manual(?:\/|$)/i.test(relPath)) {
      excluded.manual++;
      continue;
    }
    const xhtml = isXhtml(relPath);
    const cleanedHtml = stripHtmlComments(html, { isXhtml: xhtml });
    if (/testharness(?:report)?\.js/i.test(cleanedHtml)) {
      excluded.testharness++;
      continue;
    }

    const isPrintReftest =
      /(?:-print|\.print)\.(?:html?|xht|xhtml)$/i.test(baseName) ||
      (/(?:^|\/)print(?:\/|$)/i.test(relPath) && hasMatchOrMismatch);
    const helpLinks = extractHelpLinks(cleanedHtml, { isXhtml: xhtml });
    let kind: WptKind;
    if (isPrintReftest) {
      kind = 'print-reftest';
    } else if (hasMatchOrMismatch) {
      kind = 'reftest';
    } else if (/-visual\.(?:html?|xht|xhtml)$/i.test(baseName) || helpLinks.length > 0) {
      kind = 'visual';
    } else {
      skippedSupport++;
      continue;
    }

    const flags = extractMetaFlags(cleanedHtml, xhtml);
    const htmlExclusion = detectHtmlExclusion(relPath, cleanedHtml, flags, xhtml);
    if (htmlExclusion) {
      excluded[htmlExclusion]++;
      continue;
    }

    const { resources, stylesheetContents, unsupportedStylesheetEncoding, hasServerGeneratedResource } = collectWptResources(
      wptRoot,
      relPath,
      html,
      stylesheetTextCache,
      fileExistsCache,
      { isXhtml: xhtml },
    );
    if (hasServerGeneratedResource) {
      excluded['server-substitution']++;
      continue;
    }
    if (unsupportedStylesheetEncoding) {
      skippedSupport++;
      continue;
    }
    const cssExclusion = stylesheetContents.length > 0 ? detectCssExclusion(stylesheetContents.join('\n')) : undefined;
    if (cssExclusion) {
      excluded[cssExclusion]++;
      continue;
    }

    const caseHtml = stripWptHarnessLinks(html, { isXhtml: xhtml });
    const inertControl = stripAuthorCss(caseHtml, { isXhtml: xhtml });
    const contentType: WptCase['contentType'] = xhtml
      ? 'application/xhtml+xml; charset=utf-8'
      : 'text/html; charset=utf-8';
    const spec = specOfRelPath(relPath);
    const features = featuresFromHelpLinks(helpLinks);
    const name = `wpt/${relPath}`;
    const caseHash = hash(
      'wpt-case-v1',
      relPath,
      contentType,
      caseHtml,
      inertControl,
      hashWptResources(resources, resourceDigestCache),
    );

    cases.push({
      name,
      html: caseHtml,
      urlPath: relPath,
      contentType,
      rawDocument: true,
      inertControl,
      resources,
      hash: caseHash,
      spec,
      kind,
      features,
    });

    byKind[kind]++;
    const specBucket = (bySpec[spec] ??= { total: 0, reftest: 0, 'print-reftest': 0, visual: 0 });
    specBucket.total++;
    specBucket[kind]++;
    if (kind === 'print-reftest') printReftests.push(name);
    if (kind === 'visual') visualTests.push(name);
    for (const feature of features) {
      (byFeatureMap.get(feature) ?? byFeatureMap.set(feature, []).get(feature)!).push(name);
    }
  }

  const excludedTotal = Object.values(excluded).reduce((a, b) => a + b, 0);
  const byFeature: Record<string, string[]> = {};
  for (const key of [...byFeatureMap.keys()].sort()) {
    byFeature[key] = byFeatureMap.get(key)!;
  }

  const sortedBySpec: Record<string, { total: number; reftest: number; 'print-reftest': number; visual: number }> = {};
  for (const key of Object.keys(bySpec).sort()) {
    sortedBySpec[key] = bySpec[key];
  }

  const manifest: WptManifest = {
    wptCommit: options.commit ?? WPT_COMMIT,
    importerHash: computeImporterHash(),
    counts: {
      discovered: candidates.length,
      imported: cases.length,
      skippedSupport,
      excludedTotal,
      byKind,
      bySpec: sortedBySpec,
    },
    excluded,
    byFeature,
    printReftests,
    visualTests,
  };

  return { cases, manifest };
}

if (import.meta.main) {
  const dir = process.argv[2] ?? '.wpt-checkout';
  const { manifest } = importWptSuite(dir);
  const topSpecs = Object.entries(manifest.counts.bySpec)
    .sort(([, a], [, b]) => b.total - a.total)
    .slice(0, 15)
    .map(([spec, counts]) => ({ spec, ...counts }));
  console.log(
    JSON.stringify(
      {
        wptCommit: manifest.wptCommit,
        importerHash: manifest.importerHash,
        counts: {
          discovered: manifest.counts.discovered,
          imported: manifest.counts.imported,
          skippedSupport: manifest.counts.skippedSupport,
          excludedTotal: manifest.counts.excludedTotal,
          byKind: manifest.counts.byKind,
        },
        excluded: manifest.excluded,
        featureCount: Object.keys(manifest.byFeature).length,
        topSpecs,
      },
      null,
      2,
    ),
  );
}
