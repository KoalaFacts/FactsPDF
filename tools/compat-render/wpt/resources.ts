import { existsSync, readFileSync, statSync } from 'node:fs';
import { isAbsolute, relative, resolve } from 'node:path';
import type { Resource } from '../host.ts';
import {
  NON_STYLE_RAWTEXT_ELEMENTS,
  RAWTEXT_ELEMENTS,
  extractTagAttributes,
  findClosingTagEnd,
  findTagEnd,
  forEachStartTag,
  isSelfClosingTag,
  isTagNameBoundary,
  looksLikeXhtml,
  stripHtmlComments,
  toAsciiLower,
} from './features.ts';

const ORIGIN = 'https://compat.local';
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

const HTML_C1_MAP: Record<number, number> = {
  0x80: 0x20ac,
  0x82: 0x201a,
  0x83: 0x0192,
  0x84: 0x201e,
  0x85: 0x2026,
  0x86: 0x2020,
  0x87: 0x2021,
  0x88: 0x02c6,
  0x89: 0x2030,
  0x8a: 0x0160,
  0x8b: 0x2039,
  0x8c: 0x0152,
  0x8e: 0x017d,
  0x91: 0x2018,
  0x92: 0x2019,
  0x93: 0x201c,
  0x94: 0x201d,
  0x95: 0x2022,
  0x96: 0x2013,
  0x97: 0x2014,
  0x98: 0x02dc,
  0x99: 0x2122,
  0x9a: 0x0161,
  0x9b: 0x203a,
  0x9c: 0x0153,
  0x9e: 0x017e,
  0x9f: 0x0178,
};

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
  const lower = toAsciiLower(html);
  const xhtml = looksLikeXhtml(html);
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
    if (lower.startsWith('<link', lt) && isTagNameBoundary(html[lt + 5])) {
      const attrs = extractTagAttributes(html.slice(lt + 5, gt));
      const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
      if (relTokens.length > 0 && relTokens.every((tok) => WPT_HARNESS_LINK_RELS.has(tok))) {
        at = gt + 1;
        continue;
      }
    }

    if (!xhtml && lower.startsWith('<plaintext', lt) && isTagNameBoundary(html[lt + 10])) {
      out += html.slice(lt);
      break;
    }

    let rawEnd: number | undefined;
    for (const rawName of RAWTEXT_ELEMENTS) {
      if (lower.startsWith(`<${rawName}`, lt) && isTagNameBoundary(html[lt + 1 + rawName.length])) {
        if (xhtml && isSelfClosingTag(html, lt + 1 + rawName.length, gt)) {
          rawEnd = gt + 1;
        } else {
          const closing = findClosingTagEnd(lower, rawName, gt + 1);
          rawEnd = closing ? closing.closeEnd : html.length;
        }
        break;
      }
    }
    if (rawEnd !== undefined) {
      out += html.slice(lt, rawEnd);
      at = rawEnd;
      continue;
    }

    out += tag;
    at = gt + 1;
  }
  return out;
}

function decodeNumericRef(cp: number): string {
  if (cp === 0 || cp > 0x10ffff || (cp >= 0xd800 && cp <= 0xdfff)) {
    return '\uFFFD';
  }
  return String.fromCodePoint(HTML_C1_MAP[cp] ?? cp);
}

function decodeAttrEntities(value: string): string {
  return value.replace(
    /&(?:(amp|lt|gt|quot|apos);|#(x[0-9a-fA-F]+|[0-9]+);?)/gi,
    (entity, named: string | undefined, num: string | undefined) => {
      if (named !== undefined) {
        return ENTITY_MAP[`&${named.toLowerCase()};`] ?? entity;
      }
      if (num !== undefined) {
        const cp = num[0] === 'x' || num[0] === 'X' ? Number.parseInt(num.slice(1), 16) : Number.parseInt(num, 10);
        return decodeNumericRef(cp);
      }
      return entity;
    },
  );
}

function isUtf8Label(label: string): boolean {
  return /^utf-?8$/i.test(label.trim());
}

function isBenignResponseHeader(name: string, val: string): boolean {
  if (name === 'cache-control' || name === 'timing-allow-origin') return true;
  if (name === 'access-control-allow-origin' && val === '*') return true;
  return false;
}

function hasUnsupportedStylesheetHeaders(headersPath: string): boolean {
  if (!existsSync(headersPath)) return false;
  const content = readFileSync(headersPath, 'utf8');
  for (const rawLine of content.split(/\r?\n/)) {
    const line = rawLine.trim();
    if (!line) continue;
    const colon = line.indexOf(':');
    if (colon < 0) return true;
    const name = line.slice(0, colon).trim().toLowerCase();
    const val = line.slice(colon + 1).trim();
    if (isBenignResponseHeader(name, val)) continue;
    if (name === 'content-type') {
      const mime = val.split(';')[0].trim().toLowerCase();
      if (mime !== 'text/css') return true;
      const charsetMatch = val.match(/;\s*charset\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s;]+))/i);
      const charset = (charsetMatch?.[1] ?? charsetMatch?.[2] ?? charsetMatch?.[3] ?? '').trim();
      if (charset && !isUtf8Label(charset)) return true;
      continue;
    }
    return true;
  }
  return false;
}

function hasUnsupportedResourceHeaders(headersPath: string, fileExistsCache?: Map<string, boolean>): boolean {
  if (!isExistingFile(headersPath, fileExistsCache)) return false;
  const content = readFileSync(headersPath, 'utf8');
  for (const rawLine of content.split(/\r?\n/)) {
    const line = rawLine.trim();
    if (!line) continue;
    const colon = line.indexOf(':');
    if (colon < 0) return true;
    const name = line.slice(0, colon).trim().toLowerCase();
    const val = line.slice(colon + 1).trim();
    if (isBenignResponseHeader(name, val)) continue;
    return true;
  }
  return false;
}

function readUtf8Stylesheet(sheetAbsPath: string): string | null {
  const bytes = readFileSync(sheetAbsPath);
  if (
    bytes.length >= 2 &&
    ((bytes[0] === 0xfe && bytes[1] === 0xff) || (bytes[0] === 0xff && bytes[1] === 0xfe))
  ) {
    return null;
  }

  if (hasUnsupportedStylesheetHeaders(`${sheetAbsPath}.headers`)) {
    return null;
  }

  let text: string;
  try {
    text = new TextDecoder('utf-8', { fatal: true }).decode(bytes);
  } catch {
    return null;
  }

  const atCharset = text.match(/^@charset\s+(?:"([^"]*)"|'([^']*)')/i);
  if (atCharset) {
    const label = (atCharset[1] ?? atCharset[2] ?? '').trim();
    if (label && !isUtf8Label(label)) {
      return null;
    }
  }

  return text;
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

function isServerGeneratedResourceUrl(resolved: URL): boolean {
  return (
    resolved.searchParams.has('pipe') ||
    /\.(?:py|asis|cgi|pl|php|sh)$/i.test(resolved.pathname) ||
    /\.(?:sub|h2|https)\./i.test(resolved.pathname)
  );
}

type LocalResolution =
  | { name: string; path: string; url: string; serverGenerated: false }
  | { serverGenerated: true };

function resolveLocalFile(
  wptRootAbs: string,
  baseUrl: URL,
  rawRef: string,
  fileExistsCache?: Map<string, boolean>,
): LocalResolution | undefined {
  const name = rawRef.trim();
  if (!name || isIgnoredScheme(name)) return undefined;

  let resolved: URL;
  try {
    resolved = new URL(name, baseUrl);
  } catch {
    return undefined;
  }
  if (resolved.origin !== ORIGIN) return undefined;

  const rawPath = resolved.pathname.replace(/^\/+/, '');
  if (!rawPath) return undefined;

  let diskRel: string;
  try {
    diskRel = decodeURIComponent(rawPath);
  } catch {
    return undefined;
  }
  if (!diskRel) return undefined;

  if (isServerGeneratedResourceUrl(resolved)) {
    return { serverGenerated: true };
  }

  const absPath = resolve(wptRootAbs, diskRel);
  const relCheck = relative(wptRootAbs, absPath);
  if (!relCheck || relCheck.startsWith('..') || isAbsolute(relCheck) || !isExistingFile(absPath, fileExistsCache)) {
    return undefined;
  }

  return { name, path: absPath, url: resolved.pathname + resolved.search, serverGenerated: false };
}

function stripCssComments(css: string): string {
  let out = '';
  let i = 0;
  while (i < css.length) {
    const ch = css[i];
    if (ch === '"' || ch === "'") {
      const str = parseCssString(css, i);
      if (str) {
        out += css.slice(i, str.end);
        i = str.end;
        continue;
      }
      out += ch;
      i++;
      continue;
    }
    if (ch === '\\') {
      const end = Math.min(i + 2, css.length);
      out += css.slice(i, end);
      i = end;
      continue;
    }
    if (ch === '/' && css[i + 1] === '*') {
      const end = css.indexOf('*/', i + 2);
      out += ' ';
      i = end < 0 ? css.length : end + 2;
      continue;
    }
    out += ch;
    i++;
  }
  return out;
}

function isCssWhitespace(ch: string | undefined): boolean {
  return ch === ' ' || ch === '\t' || ch === '\n' || ch === '\r' || ch === '\f';
}

function isCssIdentChar(ch: string | undefined): boolean {
  return ch !== undefined && /[a-zA-Z0-9_-]/.test(ch);
}

function decodeCssEscapes(raw: string, inQuotedString: boolean): string {
  let out = '';
  let i = 0;
  while (i < raw.length) {
    if (raw[i] !== '\\') {
      out += raw[i];
      i++;
      continue;
    }
    if (i + 1 >= raw.length) {
      out += '\uFFFD';
      break;
    }
    const next = raw[i + 1];
    if (inQuotedString && (next === '\n' || next === '\r' || next === '\f')) {
      i += next === '\r' && raw[i + 2] === '\n' ? 3 : 2;
      continue;
    }
    if (/[0-9a-fA-F]/.test(next)) {
      let j = i + 1;
      while (j < raw.length && j - (i + 1) < 6 && /[0-9a-fA-F]/.test(raw[j])) {
        j++;
      }
      const cp = Number.parseInt(raw.slice(i + 1, j), 16);
      if (j < raw.length) {
        if (raw.startsWith('\r\n', j)) j += 2;
        else if (isCssWhitespace(raw[j])) j += 1;
      }
      out += cp === 0 || cp > 0x10ffff || (cp >= 0xd800 && cp <= 0xdfff) ? '\uFFFD' : String.fromCodePoint(cp);
      i = j;
      continue;
    }
    out += next;
    i += 2;
  }
  return out;
}

function parseCssString(text: string, quotePos: number): { value: string; end: number } | undefined {
  const quote = text[quotePos];
  if (quote !== '"' && quote !== "'") return undefined;
  let i = quotePos + 1;
  while (i < text.length) {
    const ch = text[i];
    if (ch === '\\') {
      if (i + 1 < text.length && text[i + 1] === '\r' && text[i + 2] === '\n') {
        i += 3;
      } else {
        i += 2;
      }
      continue;
    }
    if (ch === quote) {
      return { value: decodeCssEscapes(text.slice(quotePos + 1, i), true), end: i + 1 };
    }
    if (ch === '\n' || ch === '\r' || ch === '\f') {
      return undefined;
    }
    i++;
  }
  return { value: decodeCssEscapes(text.slice(quotePos + 1), true), end: text.length };
}

function isCssIdentStart(text: string, pos: number): boolean {
  const ch = text[pos];
  if (!ch) return false;
  if (ch === '\\') {
    const next = text[pos + 1];
    return next !== undefined && next !== '\n' && next !== '\r' && next !== '\f';
  }
  if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || ch === '_' || ch === '-') return true;
  return text.charCodeAt(pos) >= 0x80;
}

function readCssIdent(text: string, start: number): { name: string; end: number } | undefined {
  if (!isCssIdentStart(text, start)) return undefined;
  let i = start;
  while (i < text.length) {
    const ch = text[i];
    if (ch === '\\') {
      if (i + 1 >= text.length) break;
      const escaped = text[i + 1];
      if (escaped === '\n' || escaped === '\r' || escaped === '\f') break;
      if (/[0-9a-fA-F]/.test(escaped)) {
        let j = i + 1;
        while (j < text.length && j - (i + 1) < 6 && /[0-9a-fA-F]/.test(text[j])) {
          j++;
        }
        if (j < text.length) {
          if (text.startsWith('\r\n', j)) j += 2;
          else if (isCssWhitespace(text[j])) j += 1;
        }
        i = j;
      } else {
        i += 2;
      }
      continue;
    }
    if (isCssIdentChar(ch) || text.charCodeAt(i) >= 0x80) {
      i++;
      continue;
    }
    break;
  }
  return { name: toAsciiLower(decodeCssEscapes(text.slice(start, i), false)), end: i };
}

function parseCssUrlFunction(text: string, openParenPos: number): { value: string; end: number } | undefined {
  let i = openParenPos + 1;
  while (i < text.length && isCssWhitespace(text[i])) i++;
  if (i >= text.length) return undefined;

  if (text[i] === '"' || text[i] === "'") {
    const parsed = parseCssString(text, i);
    if (!parsed) return undefined;
    let j = parsed.end;
    while (j < text.length && isCssWhitespace(text[j])) j++;
    if (text[j] !== ')') return undefined;
    return { value: parsed.value, end: j + 1 };
  }

  const tokenStart = i;
  while (i < text.length) {
    const ch = text[i];
    if (ch === '\\') {
      if (i + 1 >= text.length) return undefined;
      const escaped = text[i + 1];
      if (escaped === '\n' || escaped === '\r' || escaped === '\f') return undefined;
      if (/[0-9a-fA-F]/.test(escaped)) {
        let j = i + 1;
        while (j < text.length && j - (i + 1) < 6 && /[0-9a-fA-F]/.test(text[j])) {
          j++;
        }
        if (j < text.length) {
          if (text.startsWith('\r\n', j)) j += 2;
          else if (isCssWhitespace(text[j])) j += 1;
        }
        i = j;
      } else {
        i += 2;
      }
      continue;
    }
    if (ch === ')' || isCssWhitespace(ch)) break;
    if (ch === '"' || ch === "'" || ch === '(') return undefined;
    i++;
  }

  const rawToken = text.slice(tokenStart, i);
  while (i < text.length && isCssWhitespace(text[i])) i++;
  if (text[i] !== ')') return undefined;
  return { value: decodeCssEscapes(rawToken, false), end: i + 1 };
}

function extractImageFunctionUrls(text: string, openParenPos: number, urls: string[]): number {
  let i = openParenPos + 1;
  let depth = 1;
  while (i < text.length && depth > 0) {
    const ch = text[i];
    if (ch === '"' || ch === "'") {
      const str = parseCssString(text, i);
      if (str) {
        if (depth === 1) {
          const ref = str.value.trim();
          if (ref) urls.push(ref);
        }
        i = str.end;
        continue;
      }
      i++;
      continue;
    }
    if (isCssIdentStart(text, i) && !isCssIdentChar(text[i - 1])) {
      const ident = readCssIdent(text, i);
      if (ident) {
        if (text[ident.end] === '(') {
          if (ident.name === 'url') {
            const parsed = parseCssUrlFunction(text, ident.end);
            if (parsed) {
              const ref = parsed.value.trim();
              if (ref) urls.push(ref);
              i = parsed.end;
              continue;
            }
          }
          depth++;
          i = ident.end + 1;
          continue;
        }
        i = ident.end;
        continue;
      }
    }
    if (ch === '(') depth++;
    else if (ch === ')') depth--;
    i++;
  }
  return i;
}

function extractCssUrls(text: string): string[] {
  const urls: string[] = [];
  let i = 0;
  while (i < text.length) {
    const ch = text[i];
    if (ch === '"' || ch === "'") {
      const str = parseCssString(text, i);
      if (str) {
        i = str.end;
        continue;
      }
      i++;
      continue;
    }
    if (isCssIdentStart(text, i) && !isCssIdentChar(text[i - 1])) {
      const ident = readCssIdent(text, i);
      if (ident) {
        if (text[ident.end] === '(') {
          if (ident.name === 'url') {
            const parsed = parseCssUrlFunction(text, ident.end);
            if (parsed) {
              const ref = parsed.value.trim();
              if (ref) urls.push(ref);
              i = parsed.end;
              continue;
            }
          } else if (ident.name === 'image-set' || ident.name === '-webkit-image-set' || ident.name === 'image') {
            i = extractImageFunctionUrls(text, ident.end, urls);
            continue;
          }
        }
        i = ident.end;
        continue;
      }
    }
    i++;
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

  let withoutImports = '';
  let last = 0;
  let i = 0;
  while (i < stripped.length) {
    const ch = stripped[i];
    if (ch === '"' || ch === "'") {
      const str = parseCssString(stripped, i);
      i = str ? str.end : i + 1;
      continue;
    }
    if (ch === '@' && !isCssIdentChar(stripped[i - 1])) {
      const kw = readCssIdent(stripped, i + 1);
      if (kw?.name === 'import') {
        let j = kw.end;
        while (j < stripped.length && isCssWhitespace(stripped[j])) j++;
        let parsed: { value: string; end: number } | undefined;
        if (stripped[j] === '"' || stripped[j] === "'") {
          parsed = parseCssString(stripped, j);
        } else {
          const fn = readCssIdent(stripped, j);
          if (fn?.name === 'url' && stripped[fn.end] === '(') {
            parsed = parseCssUrlFunction(stripped, fn.end);
          }
        }
        if (parsed) {
          let end = parsed.end;
          while (end < stripped.length && stripped[end] !== ';' && stripped[end] !== '\n') {
            if (stripped[end] === '"' || stripped[end] === "'") {
              const s = parseCssString(stripped, end);
              end = s ? s.end : end + 1;
            } else {
              end++;
            }
          }
          if (stripped[end] === ';') end++;
          const ref = parsed.value.trim();
          if (ref) refs.push({ kind: 'stylesheet', ref });
          withoutImports += stripped.slice(last, i) + ' ';
          last = end;
          i = end;
          continue;
        }
      }
    }
    i++;
  }
  withoutImports += stripped.slice(last);

  let withoutFontFaces = '';
  last = 0;
  i = 0;
  while (i < withoutImports.length) {
    const ch = withoutImports[i];
    if (ch === '"' || ch === "'") {
      const str = parseCssString(withoutImports, i);
      i = str ? str.end : i + 1;
      continue;
    }
    if (ch === '@' && !isCssIdentChar(withoutImports[i - 1])) {
      const kw = readCssIdent(withoutImports, i + 1);
      if (kw?.name === 'font-face') {
        let openBrace = kw.end;
        while (openBrace < withoutImports.length && withoutImports[openBrace] !== '{' && withoutImports[openBrace] !== ';') {
          if (withoutImports[openBrace] === '"' || withoutImports[openBrace] === "'") {
            const s = parseCssString(withoutImports, openBrace);
            openBrace = s ? s.end : openBrace + 1;
          } else {
            openBrace++;
          }
        }
        if (withoutImports[openBrace] === '{') {
          let j = openBrace + 1;
          let depth = 1;
          while (j < withoutImports.length && depth > 0) {
            const c = withoutImports[j];
            if (c === '"' || c === "'") {
              const s = parseCssString(withoutImports, j);
              j = s ? s.end : j + 1;
              continue;
            }
            if (c === '{') depth++;
            else if (c === '}') depth--;
            j++;
          }
          const closeBrace = depth === 0 ? j - 1 : withoutImports.length;
          for (const ref of extractCssUrls(withoutImports.slice(openBrace + 1, closeBrace))) {
            refs.push({ kind: 'font', ref });
          }
          withoutFontFaces += withoutImports.slice(last, i) + ' ';
          last = j;
          i = j;
          continue;
        }
      }
    }
    i++;
  }
  withoutFontFaces += withoutImports.slice(last);

  for (const ref of extractCssUrls(withoutFontFaces)) {
    refs.push({ kind: 'asset', ref });
  }

  return refs;
}

function stripNonStyleRawTextBodies(cleanedHtml: string, xhtml: boolean): string {
  const lower = toAsciiLower(cleanedHtml);
  let out = '';
  let at = 0;
  while (at < cleanedHtml.length) {
    const lt = cleanedHtml.indexOf('<', at);
    if (lt < 0) {
      out += cleanedHtml.slice(at);
      break;
    }
    out += cleanedHtml.slice(at, lt);
    const gt = findTagEnd(cleanedHtml, lt);
    if (gt < 0) {
      out += cleanedHtml.slice(lt);
      break;
    }
    if (!xhtml && lower.startsWith('<plaintext', lt) && isTagNameBoundary(cleanedHtml[lt + 10])) {
      out += cleanedHtml.slice(lt, gt + 1);
      break;
    }
    let handled = false;
    for (const rawName of NON_STYLE_RAWTEXT_ELEMENTS) {
      if (lower.startsWith(`<${rawName}`, lt) && isTagNameBoundary(cleanedHtml[lt + 1 + rawName.length])) {
        if (xhtml && isSelfClosingTag(cleanedHtml, lt + 1 + rawName.length, gt)) {
          out += cleanedHtml.slice(lt, gt + 1);
          at = gt + 1;
        } else {
          const closing = findClosingTagEnd(lower, rawName, gt + 1);
          if (closing) {
            out += cleanedHtml.slice(lt, gt + 1) + cleanedHtml.slice(closing.closeStart, closing.closeEnd);
            at = closing.closeEnd;
          } else {
            out += cleanedHtml.slice(lt, gt + 1);
            at = cleanedHtml.length;
          }
        }
        handled = true;
        break;
      }
    }
    if (!handled) {
      out += cleanedHtml.slice(lt, gt + 1);
      at = gt + 1;
    }
  }
  return out;
}

function extractBaseHref(cleanedHtml: string, xhtml: boolean): string | undefined {
  const lower = toAsciiLower(cleanedHtml);
  let at = 0;
  while (at < cleanedHtml.length) {
    const lt = cleanedHtml.indexOf('<', at);
    if (lt < 0) break;
    const gt = findTagEnd(cleanedHtml, lt);
    if (gt < 0) break;

    if (lower.startsWith('<base', lt) && isTagNameBoundary(cleanedHtml[lt + 5])) {
      const attrs = extractTagAttributes(cleanedHtml.slice(lt + 5, gt));
      if ('href' in attrs) {
        return decodeAttrEntities(attrs.href.trim());
      }
    }

    let skippedRaw = false;
    for (const rawName of RAWTEXT_ELEMENTS) {
      if (lower.startsWith(`<${rawName}`, lt) && isTagNameBoundary(cleanedHtml[lt + 1 + rawName.length])) {
        if (xhtml && isSelfClosingTag(cleanedHtml, lt + 1 + rawName.length, gt)) {
          at = gt + 1;
        } else {
          const closing = findClosingTagEnd(lower, rawName, gt + 1);
          at = closing ? closing.closeEnd : cleanedHtml.length;
        }
        skippedRaw = true;
        break;
      }
    }
    if (!skippedRaw) at = gt + 1;
  }
  return undefined;
}

function extractXhtmlStyleText(raw: string): string {
  let out = '';
  let at = 0;
  while (at < raw.length) {
    const cdataStart = raw.indexOf('<![CDATA[', at);
    const commentStart = raw.indexOf('<!--', at);
    let next = -1;
    let kind: 'cdata' | 'comment' | undefined;
    if (cdataStart >= 0 && (commentStart < 0 || cdataStart < commentStart)) {
      next = cdataStart;
      kind = 'cdata';
    } else if (commentStart >= 0) {
      next = commentStart;
      kind = 'comment';
    }
    if (next < 0) {
      out += decodeAttrEntities(raw.slice(at));
      break;
    }
    if (next > at) {
      out += decodeAttrEntities(raw.slice(at, next));
    }
    if (kind === 'cdata') {
      const end = raw.indexOf(']]>', next + 9);
      if (end < 0) {
        out += raw.slice(next + 9);
        break;
      }
      out += raw.slice(next + 9, end);
      at = end + 3;
    } else {
      const end = raw.indexOf('-->', next + 4);
      if (end < 0) break;
      at = end + 3;
    }
  }
  return out;
}

export function stripAuthorCss(html: string, options: { isXhtml?: boolean } = {}): string {
  const lowerHtml = toAsciiLower(html);
  const xhtml = options.isXhtml ?? looksLikeXhtml(html);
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
      if (xhtml && isSelfClosingTag(html, lt + 6, gt)) {
        at = gt + 1;
        continue;
      }
      const closing = findClosingTagEnd(lowerHtml, 'style', gt + 1, xhtml);
      if (closing) {
        at = closing.closeEnd;
        continue;
      }
      if (isSelfClosingTag(html, lt + 6, gt)) {
        at = gt + 1;
        continue;
      }
      break;
    }

    if (lowerHtml.startsWith('<link', lt) && isTagNameBoundary(html[lt + 5])) {
      const attrs = extractTagAttributes(html.slice(lt + 5, gt));
      const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
      if (relTokens.includes('stylesheet')) {
        at = gt + 1;
        continue;
      }
    }

    if (!xhtml && lowerHtml.startsWith('<plaintext', lt) && isTagNameBoundary(html[lt + 10])) {
      out += removeStyleAttributesFromTag(html.slice(lt, gt + 1)) + html.slice(gt + 1);
      break;
    }

    let rawEnd: number | undefined;
    for (const rawName of NON_STYLE_RAWTEXT_ELEMENTS) {
      if (lowerHtml.startsWith(`<${rawName}`, lt) && isTagNameBoundary(html[lt + 1 + rawName.length])) {
        if (xhtml && isSelfClosingTag(html, lt + 1 + rawName.length, gt)) {
          rawEnd = gt + 1;
        } else {
          const closing = findClosingTagEnd(lowerHtml, rawName, gt + 1);
          rawEnd = closing ? closing.closeEnd : html.length;
        }
        break;
      }
    }
    if (rawEnd !== undefined) {
      out += removeStyleAttributesFromTag(html.slice(lt, gt + 1)) + html.slice(gt + 1, rawEnd);
      at = rawEnd;
      continue;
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
  stylesheetTextCache?: Map<string, string | null>,
  fileExistsCache?: Map<string, boolean>,
): {
  resources: Resource[];
  stylesheetContents: string[];
  unsupportedStylesheetEncoding: boolean;
  hasServerGeneratedResource: boolean;
} {
  const wptRootAbs = resolve(wptRoot);
  const relPosix = relPath.replace(/\\/g, '/').replace(/^\/+/, '');
  const xhtml = /\.(?:xht|xhtml)$/i.test(relPosix) || looksLikeXhtml(html);
  const docUrl = new URL(relPosix, `${ORIGIN}/`);
  const cleanedHtml = stripHtmlComments(html, { isXhtml: xhtml });
  const baseHref = extractBaseHref(cleanedHtml, xhtml);
  let docBaseUrl = docUrl;
  if (baseHref !== undefined && baseHref.length > 0) {
    try {
      docBaseUrl = new URL(baseHref, docUrl);
    } catch {
      docBaseUrl = docUrl;
    }
  }

  const byKey = new Map<string, Resource>();
  const stylesheetContents: string[] = [];
  const visitedSheets = new Set<string>();
  let unsupportedStylesheetEncoding = false;
  let hasServerGeneratedResource = false;

  const addResource = (kind: Resource['kind'], baseUrl: URL, rawRef: string): Resource | undefined => {
    const resolved = resolveLocalFile(wptRootAbs, baseUrl, rawRef, fileExistsCache);
    if (!resolved) return undefined;
    if (resolved.serverGenerated) {
      hasServerGeneratedResource = true;
      return undefined;
    }
    if (kind !== 'stylesheet' && hasUnsupportedResourceHeaders(`${resolved.path}.headers`, fileExistsCache)) {
      unsupportedStylesheetEncoding = true;
    }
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
      cssText = readUtf8Stylesheet(sheetAbsPath);
      stylesheetTextCache?.set(sheetAbsPath, cssText);
    }
    if (cssText === null) {
      unsupportedStylesheetEncoding = true;
      return;
    }
    stylesheetContents.push(cssText);

    const sheetBaseUrl = new URL(sheetRelUrl, ORIGIN);
    for (const ref of extractCssReferences(cssText)) {
      const added = addResource(ref.kind, sheetBaseUrl, ref.ref);
      if (added && ref.kind === 'stylesheet' && added.url) {
        scanStylesheet(added.path, added.url, depth + 1);
      }
    }
  };

  const xmlSheetRe = /<\?xml-stylesheet\b([^?]*)\?>/gi;
  let xmlMatch: RegExpExecArray | null;
  while ((xmlMatch = xmlSheetRe.exec(cleanedHtml)) !== null) {
    const attrs = extractTagAttributes(xmlMatch[1]);
    if (attrs.charset && attrs.charset.trim() && !isUtf8Label(attrs.charset)) {
      unsupportedStylesheetEncoding = true;
    }
    if (attrs.href) {
      const added = addResource('stylesheet', docUrl, decodeAttrEntities(attrs.href));
      if (added?.url) scanStylesheet(added.path, added.url, 1);
    }
  }

  forEachStartTag(
    cleanedHtml,
    (tagName, attrText) => {
      if (tagName === 'link') {
        const attrs = extractTagAttributes(attrText);
        const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
        if (relTokens.includes('stylesheet') && attrs.href) {
          if (attrs.charset && attrs.charset.trim() && !isUtf8Label(attrs.charset)) {
            unsupportedStylesheetEncoding = true;
          }
          const added = addResource('stylesheet', docBaseUrl, decodeAttrEntities(attrs.href));
          if (added?.url) scanStylesheet(added.path, added.url, 1);
        }
      } else if (tagName === 'img') {
        const attrs = extractTagAttributes(attrText);
        if (attrs.src) addResource('image', docBaseUrl, decodeAttrEntities(attrs.src));
        if (attrs.srcset) {
          for (const candidate of extractSrcsetUrls(decodeAttrEntities(attrs.srcset))) {
            addResource('image', docBaseUrl, candidate);
          }
        }
      } else if (tagName === 'source') {
        const attrs = extractTagAttributes(attrText);
        if (attrs.srcset) {
          for (const candidate of extractSrcsetUrls(decodeAttrEntities(attrs.srcset))) {
            addResource('image', docBaseUrl, candidate);
          }
        }
      } else if (tagName === 'input') {
        const attrs = extractTagAttributes(attrText);
        if ((attrs.type ?? '').trim().toLowerCase() === 'image' && attrs.src) {
          addResource('image', docBaseUrl, decodeAttrEntities(attrs.src));
        }
      } else if (tagName === 'image' || tagName === 'feimage' || tagName === 'use') {
        const attrs = extractTagAttributes(attrText);
        for (const ref of [attrs.href, attrs['xlink:href']]) {
          if (ref) addResource('asset', docBaseUrl, decodeAttrEntities(ref));
        }
      } else if (tagName === 'body' || tagName === 'table' || tagName === 'td' || tagName === 'th' || tagName === 'tr') {
        const attrs = extractTagAttributes(attrText);
        if (attrs.background) {
          addResource('asset', docBaseUrl, decodeAttrEntities(attrs.background));
        }
      }

      if (/\bstyle\s*=/i.test(attrText)) {
        const attrs = extractTagAttributes(attrText);
        if (attrs.style) {
          for (const ref of extractCssReferences(decodeAttrEntities(attrs.style))) {
            const added = addResource(ref.kind, docBaseUrl, ref.ref);
            if (added && ref.kind === 'stylesheet' && added.url) {
              scanStylesheet(added.path, added.url, 1);
            }
          }
        }
      }
    },
    { isXhtml: xhtml, skipRawTextBodies: true },
  );

  const scanHtml = stripNonStyleRawTextBodies(cleanedHtml, xhtml);
  const lowerCleaned = toAsciiLower(scanHtml);
  let styleAt = 0;
  while (styleAt < scanHtml.length) {
    const lt = lowerCleaned.indexOf('<style', styleAt);
    if (lt < 0) break;
    if (!isTagNameBoundary(scanHtml[lt + 6])) {
      styleAt = lt + 6;
      continue;
    }
    const gt = findTagEnd(scanHtml, lt);
    if (gt < 0) break;
    if (xhtml && isSelfClosingTag(scanHtml, lt + 6, gt)) {
      styleAt = gt + 1;
      continue;
    }
    const closing = findClosingTagEnd(lowerCleaned, 'style', gt + 1, xhtml);
    if (!closing) {
      if (isSelfClosingTag(scanHtml, lt + 6, gt)) {
        styleAt = gt + 1;
        continue;
      }
      break;
    }
    const rawCssBlock = scanHtml.slice(gt + 1, closing.closeStart);
    const cssBlock = xhtml ? extractXhtmlStyleText(rawCssBlock) : rawCssBlock;
    for (const ref of extractCssReferences(cssBlock)) {
      const added = addResource(ref.kind, docBaseUrl, ref.ref);
      if (added && ref.kind === 'stylesheet' && added.url) {
        scanStylesheet(added.path, added.url, 1);
      }
    }
    styleAt = closing.closeEnd;
  }

  const resources = [...byKey.values()].sort((a, b) => {
    if (a.kind !== b.kind) return a.kind < b.kind ? -1 : 1;
    if (a.name !== b.name) return a.name < b.name ? -1 : 1;
    const ua = a.url ?? '';
    const ub = b.url ?? '';
    if (ua !== ub) return ua < ub ? -1 : 1;
    return a.path < b.path ? -1 : a.path > b.path ? 1 : 0;
  });

  return { resources, stylesheetContents, unsupportedStylesheetEncoding, hasServerGeneratedResource };
}
