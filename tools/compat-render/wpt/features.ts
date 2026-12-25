import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);

interface WebrefCssData {
  properties?: { name: string }[];
  atrules?: { name: string }[];
  functions?: { name: string }[];
  selectors?: { name: string }[];
}

interface KnownSpecNames {
  propertiesDesc: string[];
  atRulesDesc: string[];
  functionsDesc: string[];
  selectorByBareName: Map<string, string>;
  htmlAttributesDesc: string[];
}

let cachedNames: KnownSpecNames | undefined;

function getKnownSpecNames(): KnownSpecNames {
  if (cachedNames) return cachedNames;
  const css = require('@webref/css/css.json') as WebrefCssData;
  const { htmlElementAttributes } = require('html-element-attributes') as {
    htmlElementAttributes: Record<string, string[]>;
  };
  const props = new Set<string>();
  for (const p of css.properties ?? []) {
    props.add(p.name.toLowerCase());
  }
  const atRules = new Set<string>(['page', 'font-face', 'keyframes', 'media', 'supports', 'import', 'layer', 'property']);
  for (const a of css.atrules ?? []) {
    atRules.add(a.name.replace(/^@/, '').toLowerCase());
  }
  const funcs = new Set<string>();
  for (const f of css.functions ?? []) {
    const clean = f.name.replace(/\(\)$/, '').toLowerCase();
    if (/^[a-z0-9-]+$/.test(clean)) funcs.add(clean);
  }
  const selectorByBareName = new Map<string, string>();
  for (const s of css.selectors ?? []) {
    const canonical = s.name.toLowerCase();
    const bare = canonical.replace(/^:+/, '').replace(/\(\)$/, '');
    if (!bare) continue;
    const prev = selectorByBareName.get(bare);
    if (!prev || (!prev.startsWith('::') && canonical.startsWith('::'))) {
      selectorByBareName.set(bare, canonical);
    }
  }
  const htmlAttrs = new Set<string>();
  for (const list of Object.values(htmlElementAttributes)) {
    for (const attr of list) {
      htmlAttrs.add(attr.toLowerCase());
    }
  }
  const byLengthDesc = (a: string, b: string): number => b.length - a.length || (a < b ? -1 : a > b ? 1 : 0);
  cachedNames = {
    propertiesDesc: [...props].sort(byLengthDesc),
    atRulesDesc: [...atRules].sort(byLengthDesc),
    functionsDesc: [...funcs].sort(byLengthDesc),
    selectorByBareName,
    htmlAttributesDesc: [...htmlAttrs].sort(byLengthDesc),
  };
  return cachedNames;
}

const KNOWN_FUNCTION_PREFIXES = ['transform-', 'filter-', 'color-', 'image-', 'shape-', 'gradient-', 'math-'] as const;

export const NON_STYLE_RAWTEXT_ELEMENTS = ['textarea', 'title', 'script', 'xmp', 'noembed', 'noframes', 'iframe'] as const;
export const RAWTEXT_ELEMENTS = ['style', ...NON_STYLE_RAWTEXT_ELEMENTS] as const;
const RAWTEXT_SET = new Set<string>(RAWTEXT_ELEMENTS);

export function toAsciiLower(value: string): string {
  return value.replace(/[A-Z]/g, (ch) => String.fromCharCode(ch.charCodeAt(0) + 32));
}

export function isTagNameBoundary(ch: string | undefined): boolean {
  return ch === undefined || ch === '>' || ch === '/' || /\s/.test(ch);
}

export function looksLikeXhtml(html: string): boolean {
  return /^\s*<\?xml\b/i.test(html) || /xmlns\s*=\s*["']http:\/\/www\.w3\.org\/1999\/xhtml["']/i.test(html);
}

/**
 * The HTML reading of an XHTML test, for an engine that parses HTML only. Chromium gets the file as XML,
 * where a CDATA section in a style or script element is plain character data; an HTML parser keeps the
 * markers as text, and in CSS the `[` then swallows every rule up to the closing `]`. Only the markers
 * inside those two elements are removed; nothing else in the document changes.
 */
export function xhtmlAsHtml(html: string): string {
  return html.replace(/(<(style|script)\b[^>]*>)([\s\S]*?)(<\/\2\s*>)/gi, (_all, open: string, _name: string, body: string, close: string) =>
    open + body.replaceAll('<![CDATA[', '').replaceAll(']]>', '') + close,
  );
}

export function isSelfClosingTag(html: string, attrStart: number, gt: number): boolean {
  if (gt <= attrStart || html[gt - 1] !== '/') return false;
  if (gt - 1 === attrStart) return true;
  const prev = html[gt - 2];
  return prev === '"' || prev === "'" || prev === '/' || /\s/.test(prev);
}

export function findTagEnd(html: string, start: number): number {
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

export function findClosingTagEnd(
  lowerHtml: string,
  tagName: string,
  from: number,
  isXhtml = false,
): { closeStart: number; closeEnd: number } | undefined {
  const needle = `</${tagName}`;
  let at = from;
  while (at < lowerHtml.length) {
    const idx = lowerHtml.indexOf(needle, at);
    if (idx < 0) return undefined;
    if (isXhtml) {
      const cdata = lowerHtml.indexOf('<![cdata[', at);
      if (cdata >= 0 && cdata < idx) {
        const cdataEnd = lowerHtml.indexOf(']]>', cdata + 9);
        if (cdataEnd < 0) return undefined;
        at = cdataEnd + 3;
        continue;
      }
    }
    const boundaryAt = idx + needle.length;
    if (isTagNameBoundary(lowerHtml[boundaryAt])) {
      const closeGt = lowerHtml.indexOf('>', boundaryAt);
      if (closeGt < 0) return undefined;
      return { closeStart: idx, closeEnd: closeGt + 1 };
    }
    at = boundaryAt;
  }
  return undefined;
}

function skipCommentEnd(html: string, lt: number): number {
  if (html.startsWith('<!-->', lt)) return lt + 5;
  if (html.startsWith('<!--->', lt)) return lt + 6;
  const end = html.indexOf('-->', lt + 4);
  return end < 0 ? html.length : end + 3;
}

export function stripHtmlComments(html: string, options: { isXhtml?: boolean } = {}): string {
  const lower = toAsciiLower(html);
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
      at = skipCommentEnd(html, lt);
      continue;
    }

    if (html.startsWith('<?', lt)) {
      const end = html.indexOf('?>', lt + 2);
      if (end < 0) break;
      out += html.slice(lt, end + 2);
      at = end + 2;
      continue;
    }

    const gt = findTagEnd(html, lt);
    if (gt < 0) {
      out += html.slice(lt);
      break;
    }

    out += html.slice(lt, gt + 1);
    if (!xhtml && lower.startsWith('<plaintext', lt) && isTagNameBoundary(html[lt + 10])) {
      out += html.slice(gt + 1);
      break;
    }

    let rawEnd: number | undefined;
    for (const rawName of RAWTEXT_ELEMENTS) {
      if (lower.startsWith(`<${rawName}`, lt) && isTagNameBoundary(html[lt + 1 + rawName.length])) {
        if (xhtml && isSelfClosingTag(html, lt + 1 + rawName.length, gt)) {
          rawEnd = gt + 1;
        } else {
          const closing = findClosingTagEnd(lower, rawName, gt + 1, xhtml);
          rawEnd = closing ? closing.closeEnd : html.length;
        }
        break;
      }
    }
    if (rawEnd !== undefined) {
      out += html.slice(gt + 1, rawEnd);
      at = rawEnd;
      continue;
    }

    at = gt + 1;
  }
  return out;
}

export function forEachStartTag(
  html: string,
  visitor: (tagName: string, attrText: string, lt: number, gt: number) => void,
  options: { isXhtml?: boolean; skipRawTextBodies?: boolean } = {},
): void {
  const lower = toAsciiLower(html);
  const xhtml = options.isXhtml ?? looksLikeXhtml(html);
  const skipRaw = options.skipRawTextBodies ?? true;
  let at = 0;

  while (at < html.length) {
    const lt = html.indexOf('<', at);
    if (lt < 0) break;

    if (html.startsWith('<!--', lt)) {
      at = skipCommentEnd(html, lt);
      continue;
    }
    if (html.startsWith('<?', lt)) {
      const end = html.indexOf('?>', lt + 2);
      if (end < 0) break;
      at = end + 2;
      continue;
    }
    const first = html[lt + 1];
    if (first === '!' || first === '/') {
      const gt = findTagEnd(html, lt);
      if (gt < 0) break;
      at = gt + 1;
      continue;
    }
    if (!first || !((first >= 'a' && first <= 'z') || (first >= 'A' && first <= 'Z'))) {
      at = lt + 1;
      continue;
    }

    let nameEnd = lt + 2;
    while (nameEnd < html.length) {
      const c = html[nameEnd];
      if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c === '-' || c === ':') {
        nameEnd++;
      } else {
        break;
      }
    }
    if (!isTagNameBoundary(html[nameEnd])) {
      at = lt + 1;
      continue;
    }

    const gt = findTagEnd(html, lt);
    if (gt < 0) break;

    const tagName = lower.slice(lt + 1, nameEnd);
    visitor(tagName, html.slice(nameEnd, gt), lt, gt);

    if (skipRaw) {
      if (!xhtml && tagName === 'plaintext') break;
      if (RAWTEXT_SET.has(tagName) && !(xhtml && isSelfClosingTag(html, nameEnd, gt))) {
        const closing = findClosingTagEnd(lower, tagName, gt + 1, xhtml);
        at = closing ? closing.closeEnd : html.length;
        continue;
      }
    }

    at = gt + 1;
  }
}

const ENTITY_MAP: Record<string, string> = {
  '&amp;': '&',
  '&lt;': '<',
  '&gt;': '>',
  '&quot;': '"',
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

function decodeNumericRef(cp: number): string {
  if (cp === 0 || cp > 0x10ffff || (cp >= 0xd800 && cp <= 0xdfff)) {
    return '\uFFFD';
  }
  return String.fromCodePoint(HTML_C1_MAP[cp] ?? cp);
}

export function decodeHtmlEntities(value: string): string {
  if (!value.includes('&')) return value;
  return value.replace(
    /&(?:(amp|lt|gt|quot|apos|tab|newline);|#(x[0-9a-fA-F]+|[0-9]+);?)/gi,
    (entity, named: string | undefined, num: string | undefined) => {
      if (named !== undefined) {
        if (named === 'Tab') return '\t';
        if (named === 'NewLine') return '\n';
        const key = `&${named.toLowerCase()};`;
        return key in ENTITY_MAP ? ENTITY_MAP[key] : entity;
      }
      if (num !== undefined) {
        const cp = num[0] === 'x' || num[0] === 'X' ? Number.parseInt(num.slice(1), 16) : Number.parseInt(num, 10);
        return decodeNumericRef(cp);
      }
      return entity;
    },
  );
}

export function extractTagAttributes(attrText: string): Record<string, string> {
  const attrs: Record<string, string> = Object.create(null);
  const attrRe = /([a-zA-Z_:][a-zA-Z0-9_.:-]*)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'=<>`]+)))?/g;
  let match: RegExpExecArray | null;
  while ((match = attrRe.exec(attrText)) !== null) {
    const key = match[1].toLowerCase();
    if (key in attrs) continue;
    const val = match[2] ?? match[3] ?? match[4] ?? '';
    attrs[key] = decodeHtmlEntities(val);
  }
  return attrs;
}

export function extractHelpLinks(html: string, options: { isXhtml?: boolean } = {}): string[] {
  const hrefs: string[] = [];
  forEachStartTag(
    html,
    (tagName, attrText) => {
      if (tagName !== 'link') return;
      const attrs = extractTagAttributes(attrText);
      const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
      if (relTokens.includes('help') && attrs.href && attrs.href.trim().length > 0) {
        hrefs.push(attrs.href.trim());
      }
    },
    { isXhtml: options.isXhtml, skipRawTextBodies: true },
  );
  return hrefs;
}

function matchLongestPrefix(value: string, candidatesDesc: readonly string[]): string | undefined {
  for (const candidate of candidatesDesc) {
    if (value === candidate || value.startsWith(`${candidate}-`)) {
      return candidate;
    }
  }
  return undefined;
}

export function featuresFromHelpLinks(urls: readonly string[]): string[] {
  const { propertiesDesc, atRulesDesc, functionsDesc, selectorByBareName, htmlAttributesDesc } = getKnownSpecNames();
  const out = new Set<string>();

  for (const rawUrl of urls) {
    const hashIdx = rawUrl.indexOf('#');
    if (hashIdx < 0) continue;
    let fragment = rawUrl.slice(hashIdx + 1).trim();
    try {
      fragment = decodeURIComponent(fragment);
    } catch {
      // Keep raw fragment when percent-encoding is malformed.
    }
    fragment = fragment.toLowerCase();
    if (!fragment) continue;

    if (fragment.startsWith('propdef-')) {
      const prop = fragment.slice('propdef-'.length).replace(/[^a-z0-9-]/g, '');
      if (prop) out.add(`css.${prop}`);
      continue;
    }

    if (fragment.startsWith('valdef-')) {
      const rest = fragment.slice('valdef-'.length);
      const prop = matchLongestPrefix(rest, propertiesDesc) ?? rest.match(/^([a-z0-9-]+?)-/)?.[1];
      if (prop && /^[a-z-][a-z0-9-]*$/.test(prop)) {
        out.add(`css.${prop}`);
      }
      continue;
    }

    if (fragment.startsWith('at-ruledef-')) {
      const atRule = fragment.slice('at-ruledef-'.length).replace(/^@+/, '').replace(/[^a-z0-9-]/g, '');
      if (atRule) out.add(`atrule.@${atRule}`);
      continue;
    }

    if (fragment.startsWith('descdef-')) {
      const rest = fragment.slice('descdef-'.length);
      const atRule = matchLongestPrefix(rest, atRulesDesc) ?? rest.match(/^([a-z0-9-]+?)-/)?.[1];
      if (atRule && /^[a-z0-9-]+$/.test(atRule)) {
        out.add(`atrule.@${atRule}`);
      }
      continue;
    }

    if (fragment.startsWith('funcdef-')) {
      const rest = fragment.slice('funcdef-'.length).replace(/\(\)$/, '');
      let fnName: string | undefined;
      for (const fn of functionsDesc) {
        if (rest === fn) {
          fnName = fn;
          break;
        }
      }
      if (!fnName) {
        let stripped = rest;
        for (const prefix of KNOWN_FUNCTION_PREFIXES) {
          if (stripped.startsWith(prefix)) {
            stripped = stripped.slice(prefix.length);
            break;
          }
        }
        if (/^[a-z0-9-]+$/.test(stripped)) fnName = stripped;
      }
      if (fnName) out.add(`function.${fnName}()`);
      continue;
    }

    if (fragment.startsWith('selectordef-')) {
      const rawSel = fragment.slice('selectordef-'.length).replace(/^:+/, '').replace(/\(\)$/, '');
      const clean = rawSel.replace(/[^a-z0-9-]/g, '');
      if (clean) {
        const canonical = selectorByBareName.get(clean) ?? `:${clean}`;
        out.add(`selector.${canonical}`);
      }
      continue;
    }

    const htmlElMatch = fragment.match(/^the-([a-z0-9-]+)-element$/);
    if (htmlElMatch) {
      out.add(`html.${htmlElMatch[1]}`);
      continue;
    }

    if (fragment.startsWith('attr-')) {
      const rest = fragment.slice('attr-'.length);
      let attr: string | undefined;
      for (const candidate of htmlAttributesDesc) {
        if (rest === candidate || rest.endsWith(`-${candidate}`)) {
          attr = candidate;
          break;
        }
      }
      if (!attr) {
        const lastDash = rest.lastIndexOf('-');
        attr = (lastDash >= 0 ? rest.slice(lastDash + 1) : rest).replace(/[^a-z0-9_-]/g, '');
      }
      if (attr) out.add(`attr.${attr}`);
    }
  }

  return [...out].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
}

export function specOfRelPath(relPath: string): string {
  const parts = relPath.replace(/\\/g, '/').split('/').filter(Boolean);
  if (parts.length >= 2) return `${parts[0]}/${parts[1]}`;
  return parts[0] ?? 'other';
}
