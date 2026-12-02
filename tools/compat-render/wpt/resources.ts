import { existsSync, readFileSync, statSync } from 'node:fs';
import { dirname, posix, relative, resolve } from 'node:path';
import type { Resource } from '../host.ts';
import { extractTagAttributes, stripHtmlComments } from './features.ts';

const MAX_STYLESHEET_DEPTH = 16;
const WPT_HARNESS_LINK_RELS = new Set(['match', 'mismatch', 'reviewer']);

export function stripWptHarnessLinks(html: string): string {
  return html.replace(/<!--[\s\S]*?-->|<link\b([^<>]*?)>/gi, (full, attrText?: string) => {
    if (attrText === undefined) return full;
    const attrs = extractTagAttributes(attrText);
    const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
    if (relTokens.length === 0) return full;
    return relTokens.every((tok) => WPT_HARNESS_LINK_RELS.has(tok)) ? '' : full;
  });
}

function decodeAttrEntities(value: string): string {
  return value
    .replaceAll('&amp;', '&')
    .replaceAll('&lt;', '<')
    .replaceAll('&gt;', '>')
    .replaceAll('&quot;', '"')
    .replaceAll('&#39;', "'")
    .replaceAll('&apos;', "'");
}

function isIgnoredScheme(ref: string): boolean {
  const trimmed = ref.trim();
  if (!trimmed || trimmed.startsWith('#') || trimmed.startsWith('//')) return true;
  return /^(?:data|blob|http|https|javascript|mailto|about|file):/i.test(trimmed);
}

function isExistingFile(absPath: string, fileExistsCache?: Map<string, boolean>): boolean {
  const cached = fileExistsCache?.get(absPath);
  if (cached !== undefined) return cached;
  let ok = false;
  if (existsSync(absPath)) {
    try {
      ok = statSync(absPath).isFile();
    } catch {
      ok = false;
    }
  }
  fileExistsCache?.set(absPath, ok);
  return ok;
}

function resolveLocalFile(
  wptRootAbs: string,
  baseRelDir: string,
  rawRef: string,
  fileExistsCache?: Map<string, boolean>,
): { name: string; path: string; url: string } | undefined {
  const name = decodeAttrEntities(rawRef.trim());
  if (!name || isIgnoredScheme(name)) return undefined;

  const withoutHash = name.split('#')[0];
  const pathOnly = withoutHash.split('?')[0];
  if (!pathOnly) return undefined;

  const normalizedUrlPath = pathOnly.startsWith('/')
    ? posix.normalize(pathOnly.slice(1))
    : posix.normalize(posix.join(baseRelDir === '.' ? '' : baseRelDir, pathOnly));

  if (!normalizedUrlPath || normalizedUrlPath === '.' || normalizedUrlPath.startsWith('../') || normalizedUrlPath === '..') {
    return undefined;
  }

  const absPath = resolve(wptRootAbs, normalizedUrlPath);
  const relCheck = relative(wptRootAbs, absPath);
  if (relCheck.startsWith('..') || !isExistingFile(absPath, fileExistsCache)) return undefined;

  const fullUrl =
    '/' +
    normalizedUrlPath +
    (withoutHash.includes('?') ? withoutHash.slice(withoutHash.indexOf('?')) : '');

  return { name, path: absPath, url: fullUrl };
}

function stripCssComments(css: string): string {
  return css.replace(/\/\*[\s\S]*?\*\//g, '');
}

function extractCssUrls(text: string): string[] {
  const urls: string[] = [];
  const urlRe = /url\(\s*(?:"([^"]*)"|'([^']*)'|([^)\s"']+))\s*\)/gi;
  let match: RegExpExecArray | null;
  while ((match = urlRe.exec(text)) !== null) {
    const ref = (match[1] ?? match[2] ?? match[3] ?? '').trim();
    if (ref) urls.push(ref);
  }
  return urls;
}

function extractSrcsetUrls(srcset: string): string[] {
  const urls: string[] = [];
  for (const part of srcset.split(',')) {
    const candidate = part.trim().split(/\s+/)[0];
    if (candidate) urls.push(candidate);
  }
  return urls;
}

function extractCssReferences(css: string): { kind: 'stylesheet' | 'font' | 'asset'; ref: string }[] {
  const stripped = stripCssComments(css);
  const refs: { kind: 'stylesheet' | 'font' | 'asset'; ref: string }[] = [];

  const withoutAtRuleBlocks = stripped.replace(/@import\s+(?:url\(\s*(?:"([^"]*)"|'([^']*)'|([^)\s"']+))\s*\)|"([^"]*)"|'([^']*)')[^;]*;/gi, (_m, a, b, c, d, e) => {
    const ref = (a ?? b ?? c ?? d ?? e ?? '').trim();
    if (ref) refs.push({ kind: 'stylesheet', ref });
    return ' ';
  });

  const withoutFontFaces = withoutAtRuleBlocks.replace(/@font-face\b[^{]*\{([^}]*)\}/gi, (_m, body: string) => {
    for (const ref of extractCssUrls(body)) {
      refs.push({ kind: 'font', ref });
    }
    return ' ';
  });

  for (const ref of extractCssUrls(withoutFontFaces)) {
    refs.push({ kind: 'asset', ref });
  }

  return refs;
}

export function stripAuthorCss(html: string): string {
  let out = html.replace(/<style\b[^>]*>[\s\S]*?<\/style>/gi, '');
  out = out.replace(/<\?xml-stylesheet\b[^>]*\?>/gi, '');
  out = out.replace(/<link\b([^<>]*?)>/gi, (full, attrText: string) => {
    const attrs = extractTagAttributes(attrText);
    const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
    return relTokens.includes('stylesheet') ? '' : full;
  });
  out = out.replace(/<([a-zA-Z][a-zA-Z0-9:-]*)(?=[\s/>])((?:"[^"]*"|'[^']*'|[^"'<>])*)>/g, (full, tag: string, rest: string) => {
    if (!/\bstyle\s*=/i.test(rest)) return full;
    const strippedRest = rest.replace(
      /(\s+)([a-zA-Z_:][a-zA-Z0-9_.:-]*)(?:\s*=\s*(?:"[^"]*"|'[^']*'|[^\s"'=<>`]+))?/g,
      (attrMatch, _ws: string, name: string) => (name.toLowerCase() === 'style' ? '' : attrMatch),
    );
    return `<${tag}${strippedRest}>`;
  });
  return out;
}

export function collectWptResources(
  wptRoot: string,
  relPath: string,
  html: string,
  stylesheetTextCache?: Map<string, string>,
  fileExistsCache?: Map<string, boolean>,
): { resources: Resource[]; stylesheetContents: string[] } {
  const wptRootAbs = resolve(wptRoot);
  const relPosix = relPath.replace(/\\/g, '/');
  const htmlDirRel = posix.dirname(relPosix);

  const byKey = new Map<string, Resource>();
  const stylesheetContents: string[] = [];
  const visitedSheets = new Set<string>();

  const addResource = (kind: Resource['kind'], baseDirRel: string, rawRef: string): Resource | undefined => {
    const resolved = resolveLocalFile(wptRootAbs, baseDirRel, rawRef, fileExistsCache);
    if (!resolved) return undefined;
    const key = `${kind}\0${resolved.name}\0${resolved.url}\0${resolved.path}`;
    let entry = byKey.get(key);
    if (!entry) {
      entry = { kind, name: resolved.name, path: resolved.path, url: resolved.url };
      byKey.set(key, entry);
    }
    return entry;
  };

  const scanStylesheet = (sheetAbsPath: string, sheetRelUrl: string, depth: number): void => {
    if (depth > MAX_STYLESHEET_DEPTH || visitedSheets.has(sheetAbsPath)) return;
    visitedSheets.add(sheetAbsPath);

    let cssText = stylesheetTextCache?.get(sheetAbsPath);
    if (cssText === undefined) {
      cssText = readFileSync(sheetAbsPath, 'utf8');
      stylesheetTextCache?.set(sheetAbsPath, cssText);
    }
    stylesheetContents.push(cssText);

    const sheetDirRel = posix.dirname(sheetRelUrl.replace(/^\//, ''));
    for (const ref of extractCssReferences(cssText)) {
      const added = addResource(ref.kind, sheetDirRel, ref.ref);
      if (added && ref.kind === 'stylesheet' && added.url) {
        scanStylesheet(added.path, added.url, depth + 1);
      }
    }
  };

  const cleanedHtml = stripHtmlComments(html);

  const xmlSheetRe = /<\?xml-stylesheet\b([^?]*)\?>/gi;
  let xmlMatch: RegExpExecArray | null;
  while ((xmlMatch = xmlSheetRe.exec(cleanedHtml)) !== null) {
    const attrs = extractTagAttributes(xmlMatch[1]);
    if (attrs.href) {
      const added = addResource('stylesheet', htmlDirRel, attrs.href);
      if (added?.url) scanStylesheet(added.path, added.url, 1);
    }
  }

  const linkRe = /<link\b([^<>]*?)>/gi;
  let linkMatch: RegExpExecArray | null;
  while ((linkMatch = linkRe.exec(cleanedHtml)) !== null) {
    const attrs = extractTagAttributes(linkMatch[1]);
    const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
    if (relTokens.includes('stylesheet') && attrs.href) {
      const added = addResource('stylesheet', htmlDirRel, attrs.href);
      if (added?.url) scanStylesheet(added.path, added.url, 1);
    }
  }

  const imgRe = /<img\b([^<>]*?)>/gi;
  let imgMatch: RegExpExecArray | null;
  while ((imgMatch = imgRe.exec(cleanedHtml)) !== null) {
    const attrs = extractTagAttributes(imgMatch[1]);
    if (attrs.src) addResource('image', htmlDirRel, attrs.src);
    if (attrs.srcset) {
      for (const candidate of extractSrcsetUrls(attrs.srcset)) {
        addResource('image', htmlDirRel, candidate);
      }
    }
  }

  const sourceRe = /<source\b([^<>]*?)>/gi;
  let sourceMatch: RegExpExecArray | null;
  while ((sourceMatch = sourceRe.exec(cleanedHtml)) !== null) {
    const attrs = extractTagAttributes(sourceMatch[1]);
    if (attrs.srcset) {
      for (const candidate of extractSrcsetUrls(attrs.srcset)) {
        addResource('image', htmlDirRel, candidate);
      }
    }
  }

  const styleBlockRe = /<style\b[^>]*>([\s\S]*?)<\/style>/gi;
  let styleMatch: RegExpExecArray | null;
  while ((styleMatch = styleBlockRe.exec(cleanedHtml)) !== null) {
    for (const ref of extractCssReferences(styleMatch[1])) {
      const added = addResource(ref.kind, htmlDirRel, ref.ref);
      if (added && ref.kind === 'stylesheet' && added.url) {
        scanStylesheet(added.path, added.url, 1);
      }
    }
  }

  const startTagRe = /<[a-zA-Z][a-zA-Z0-9:-]*(?=[\s/>])((?:"[^"]*"|'[^']*'|[^"'<>])*)>/g;
  let tagMatch: RegExpExecArray | null;
  while ((tagMatch = startTagRe.exec(cleanedHtml)) !== null) {
    const rest = tagMatch[1];
    if (!/\bstyle\s*=/i.test(rest)) continue;
    const attrs = extractTagAttributes(rest);
    if (attrs.style) {
      for (const ref of extractCssReferences(attrs.style)) {
        const added = addResource(ref.kind, htmlDirRel, ref.ref);
        if (added && ref.kind === 'stylesheet' && added.url) {
          scanStylesheet(added.path, added.url, 1);
        }
      }
    }
  }

  const resources = [...byKey.values()].sort((a, b) => {
    if (a.kind !== b.kind) return a.kind < b.kind ? -1 : 1;
    if (a.name !== b.name) return a.name < b.name ? -1 : 1;
    const ua = a.url ?? '';
    const ub = b.url ?? '';
    if (ua !== ub) return ua < ub ? -1 : 1;
    return a.path < b.path ? -1 : a.path > b.path ? 1 : 0;
  });

  return { resources, stylesheetContents };
}
