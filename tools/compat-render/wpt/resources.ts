import { existsSync, readFileSync, statSync } from 'node:fs';
import { dirname, posix, relative, resolve } from 'node:path';
import type { Resource } from '../host.ts';
import { extractTagAttributes, stripHtmlComments } from './features.ts';

const MAX_STYLESHEET_DEPTH = 16;
const WPT_HARNESS_LINK_RELS = new Set(['match', 'mismatch', 'reviewer']);

const ENTITY_MAP: Record<string, string> = {
  '&amp;': '&',
  '&lt;': '<',
  '&gt;': '>',
  '&quot;': '"',
  '&#39;': "'",
  '&apos;': "'",
};

function findTagEnd(html: string, start: number): number {
  let quote: '"' | "'" | undefined;
  for (let i = start + 1; i < html.length; i++) {
    const ch = html[i];
    if (quote) {
      if (ch === quote) quote = undefined;
    } else if (ch === '"' || ch === "'") {
      quote = ch;
    } else if (ch === '>') {
      return i;
    }
  }
  return -1;
}

function isTagNameBoundary(ch: string | undefined): boolean {
  return ch === undefined || ch === '>' || ch === '/' || /\s/.test(ch);
}

function removeStyleAttributesFromTag(tagSource: string): string {
  const nameMatch = tagSource.match(/^<([a-zA-Z][a-zA-Z0-9:-]*)(?=[\s/>])/);
  if (!nameMatch) return tagSource;
  const headerLen = nameMatch[0].length;
  const body = tagSource.slice(headerLen, -1);
  if (!/style/i.test(body)) return tagSource;

  const attrRe = /(\s+)([a-zA-Z_:][a-zA-Z0-9_.:-]*)(?:\s*=\s*(?:"[^"]*"|'[^']*'|[^\s"'=<>`]+))?/g;
  let result = '';
  let last = 0;
  let changed = false;
  let match: RegExpExecArray | null;
  while ((match = attrRe.exec(body)) !== null) {
    if (match[2].toLowerCase() === 'style') {
      result += body.slice(last, match.index);
      last = match.index + match[0].length;
      changed = true;
    }
  }
  if (!changed) return tagSource;
  result += body.slice(last);
  return `<${nameMatch[1]}${result}>`;
}

export function stripWptHarnessLinks(html: string): string {
  let out = '';
  let at = 0;
  while (at < html.length) {
    const lt = html.indexOf('<', at);
    if (lt < 0) {
      out += html.slice(at);
      break;
    }
    out += html.slice(at, lt);

    if (html.startsWith('<!--', lt)) {
      const end = html.indexOf('-->', lt + 4);
      if (end < 0) {
        out += html.slice(lt);
        break;
      }
      out += html.slice(lt, end + 3);
      at = end + 3;
      continue;
    }

    const gt = findTagEnd(html, lt);
    if (gt < 0) {
      out += html.slice(lt);
      break;
    }

    const tag = html.slice(lt, gt + 1);
    if (html.slice(lt, lt + 5).toLowerCase() === '<link' && isTagNameBoundary(html[lt + 5])) {
      const attrs = extractTagAttributes(html.slice(lt + 5, gt));
      const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
      if (relTokens.length > 0 && relTokens.every((tok) => WPT_HARNESS_LINK_RELS.has(tok))) {
        at = gt + 1;
        continue;
      }
    }

    out += tag;
    at = gt + 1;
  }
  return out;
}

function decodeAttrEntities(value: string): string {
  return value.replace(/&(?:amp|lt|gt|quot|#39|apos);/g, (entity) => ENTITY_MAP[entity] ?? entity);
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
  const lowerHtml = html.toLowerCase();
  let out = '';
  let at = 0;

  while (at < html.length) {
    const lt = html.indexOf('<', at);
    if (lt < 0) {
      out += html.slice(at);
      break;
    }
    out += html.slice(at, lt);

    if (html.startsWith('<!--', lt)) {
      const end = html.indexOf('-->', lt + 4);
      if (end < 0) {
        out += html.slice(lt);
        break;
      }
      out += html.slice(lt, end + 3);
      at = end + 3;
      continue;
    }

    if (lowerHtml.startsWith('<?xml-stylesheet', lt) && (html[lt + 16] === '?' || /\s/.test(html[lt + 16] ?? ''))) {
      const end = html.indexOf('?>', lt + 2);
      if (end < 0) break;
      at = end + 2;
      continue;
    }

    const gt = findTagEnd(html, lt);
    if (gt < 0) {
      out += html.slice(lt);
      break;
    }

    if (lowerHtml.startsWith('<style', lt) && isTagNameBoundary(html[lt + 6])) {
      const closeStart = lowerHtml.indexOf('</style', gt + 1);
      if (closeStart < 0) break;
      const closeGt = html.indexOf('>', closeStart + 7);
      if (closeGt < 0) break;
      at = closeGt + 1;
      continue;
    }

    if (lowerHtml.startsWith('<link', lt) && isTagNameBoundary(html[lt + 5])) {
      const attrs = extractTagAttributes(html.slice(lt + 5, gt));
      const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
      if (relTokens.includes('stylesheet')) {
        at = gt + 1;
        continue;
      }
    }

    out += removeStyleAttributesFromTag(html.slice(lt, gt + 1));
    at = gt + 1;
  }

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
