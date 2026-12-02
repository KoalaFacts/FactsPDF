import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { basename, join, posix, relative, resolve } from 'node:path';
import type { Case } from '../cases.ts';
import type { Resource } from '../host.ts';
import { hash } from '../store.ts';
import { extractHelpLinks, extractTagAttributes, featuresFromHelpLinks, specOfRelPath, stripHtmlComments } from './features.ts';
import { WPT_COMMIT, WPT_TEST_ROOTS } from './pin.ts';
import { collectWptResources, stripAuthorCss, stripWptHarnessLinks } from './resources.ts';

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

function extractRefLinks(html: string): string[] {
  const cleaned = stripHtmlComments(html);
  const refs: string[] = [];
  const linkRe = /<link\b([^<>]*?)>/gi;
  let match: RegExpExecArray | null;
  while ((match = linkRe.exec(cleaned)) !== null) {
    const attrs = extractTagAttributes(match[1]);
    const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
    if ((relTokens.includes('match') || relTokens.includes('mismatch')) && attrs.href) {
      const href = attrs.href.trim();
      if (href && !/^(?:data|http|https):/i.test(href) && !href.startsWith('#')) {
        refs.push(href.split('#')[0].split('?')[0]);
      }
    }
  }
  return refs;
}

function resolveRefTarget(fromRelPath: string, hrefPath: string): string | undefined {
  if (!hrefPath) return undefined;
  const fromDir = posix.dirname(fromRelPath.replace(/\\/g, '/'));
  const normalized = hrefPath.startsWith('/')
    ? posix.normalize(hrefPath.slice(1))
    : posix.normalize(posix.join(fromDir === '.' ? '' : fromDir, hrefPath));
  if (!normalized || normalized.startsWith('..')) return undefined;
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

function hasInlineEventHandler(cleanedHtml: string): boolean {
  if (!/\bon[a-z]/i.test(cleanedHtml)) return false;
  const startTagRe = /<[a-zA-Z][a-zA-Z0-9:-]*(?=[\s/>])((?:"[^"]*"|'[^']*'|[^"'<>])*)>/g;
  let match: RegExpExecArray | null;
  while ((match = startTagRe.exec(cleanedHtml)) !== null) {
    const attrs = extractTagAttributes(match[1]);
    for (const key of Object.keys(attrs)) {
      if (/^on[a-z]+$/.test(key)) return true;
    }
  }
  return false;
}

const WPT_SUB_RE = /\{\{\s*(?:hosts|ports|domains|location|GET|headers|fs|vars)\b|\{\{[a-zA-Z0-9_.\[\]():'"\s,-]+\}\}/;
const ANIMATION_RE =
  /@keyframes\b|\banimation-name\s*:|\banimation-duration\s*:|\banimation\s*:(?!\s*none\b)|\btransition-property\s*:|\btransition-duration\s*:|\btransition\s*:(?!\s*none\b)|\b(?:view|scroll)-timeline\b|<(?:animate|animateTransform|animateMotion|set)\b/i;
const SCROLLBAR_RE =
  /::-webkit-scrollbar|\bscrollbar-(?:gutter|width|color)\b|\bscroll-snap-|\boverscroll-behavior\b|\bscroll-behavior\b|\boverflow(?:-[xy])?\s*:\s*scroll\b/i;

function extractMetaFlags(cleanedHtml: string): Set<string> {
  const flags = new Set<string>();
  const metaRe = /<meta\b([^<>]*?)>/gi;
  let match: RegExpExecArray | null;
  while ((match = metaRe.exec(cleanedHtml)) !== null) {
    const attrs = extractTagAttributes(match[1]);
    if ((attrs.name ?? '').toLowerCase() === 'flags' && attrs.content) {
      for (const token of attrs.content.toLowerCase().split(/\s+/)) {
        if (token) flags.add(token);
      }
    }
  }
  return flags;
}

function detectHtmlExclusion(
  relPath: string,
  cleanedHtml: string,
  flags: ReadonlySet<string>,
): ExclusionReason | undefined {
  const baseName = basename(relPath);

  if (/\.(?:sub|https|h2|window|any|worker)\./i.test(baseName) || WPT_SUB_RE.test(cleanedHtml)) {
    return 'server-substitution';
  }

  if (flags.has('interact')) {
    return 'manual';
  }

  if (
    flags.has('dom') ||
    /<script\b(?![^>]*\btype\s*=\s*["']?(?:application\/(?:ld\+)?json|text\/plain|importmap)\b)/i.test(cleanedHtml) ||
    hasInlineEventHandler(cleanedHtml) ||
    /\bjavascript:/i.test(cleanedHtml) ||
    /\breftest-wait\b/i.test(cleanedHtml)
  ) {
    return 'javascript';
  }

  if (/<(?:iframe|frame|frameset|object|embed|applet|video|audio|canvas|portal|fencedframe)\b/i.test(cleanedHtml)) {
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

export function importWptSuite(
  wptDir: string,
  options: { commit?: string } = {},
): { cases: WptCase[]; manifest: WptManifest } {
  const wptRoot = resolve(wptDir);
  const candidates = walkCandidates(wptRoot);

  const htmlCache = new Map<string, string>();
  const refTargets = new Set<string>();

  for (const relPath of candidates) {
    const html = readFileSync(join(wptRoot, relPath), 'utf8');
    htmlCache.set(relPath, html);
    for (const refHref of extractRefLinks(html)) {
      const target = resolveRefTarget(relPath, refHref);
      if (target) refTargets.add(target);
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
  const stylesheetTextCache = new Map<string, string>();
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
    const html = htmlCache.get(relPath)!;
    const refs = extractRefLinks(html);
    const hasMatchOrMismatch = refs.length > 0;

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
    const cleanedHtml = stripHtmlComments(html);
    if (/testharness(?:report)?\.js/i.test(cleanedHtml)) {
      excluded.testharness++;
      continue;
    }

    const isPrintReftest =
      /(?:-print|\.print)\.(?:html?|xht|xhtml)$/i.test(baseName) ||
      (/(?:^|\/)print(?:\/|$)/i.test(relPath) && hasMatchOrMismatch);
    const helpLinks = extractHelpLinks(cleanedHtml);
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

    const flags = extractMetaFlags(cleanedHtml);
    const htmlExclusion = detectHtmlExclusion(relPath, cleanedHtml, flags);
    if (htmlExclusion) {
      excluded[htmlExclusion]++;
      continue;
    }

    const { resources, stylesheetContents } = collectWptResources(
      wptRoot,
      relPath,
      html,
      stylesheetTextCache,
      fileExistsCache,
    );
    const cssExclusion = stylesheetContents.length > 0 ? detectCssExclusion(stylesheetContents.join('\n')) : undefined;
    if (cssExclusion) {
      excluded[cssExclusion]++;
      continue;
    }

    const caseHtml = stripWptHarnessLinks(html);
    const strippedHtml = stripAuthorCss(caseHtml);
    const inertControl = strippedHtml !== caseHtml ? strippedHtml : undefined;
    const contentType: WptCase['contentType'] = isXhtml(relPath)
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
      inertControl ?? '',
      hashWptResources(resources, resourceDigestCache),
    );

    cases.push({
      name,
      html: caseHtml,
      urlPath: relPath,
      contentType,
      rawDocument: true,
      ...(inertControl !== undefined ? { inertControl } : {}),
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
