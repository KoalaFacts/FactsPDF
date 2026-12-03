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

export function stripHtmlComments(html: string): string {
  let out = '';
  let at = 0;
  while (at < html.length) {
    const start = html.indexOf('<!--', at);
    if (start < 0) {
      out += html.slice(at);
      break;
    }
    out += html.slice(at, start);
    const end = html.indexOf('-->', start + 4);
    if (end < 0) break;
    at = end + 3;
  }
  return out;
}

export function extractTagAttributes(attrText: string): Record<string, string> {
  const attrs: Record<string, string> = {};
  const attrRe = /([a-zA-Z_:][a-zA-Z0-9_.:-]*)(?:\s*=\s*(?:"([^"]*)"|'([^']*)'|([^\s"'=<>`]+)))?/g;
  let match: RegExpExecArray | null;
  while ((match = attrRe.exec(attrText)) !== null) {
    const key = match[1].toLowerCase();
    const val = match[2] ?? match[3] ?? match[4] ?? '';
    attrs[key] = val;
  }
  return attrs;
}

export function extractHelpLinks(html: string): string[] {
  const cleaned = stripHtmlComments(html);
  const hrefs: string[] = [];
  const linkRe = /<link\b([^<>]*?)>/gi;
  let match: RegExpExecArray | null;
  while ((match = linkRe.exec(cleaned)) !== null) {
    const attrs = extractTagAttributes(match[1]);
    const relTokens = (attrs.rel ?? '').toLowerCase().split(/\s+/).filter(Boolean);
    if (relTokens.includes('help') && attrs.href && attrs.href.trim().length > 0) {
      hrefs.push(attrs.href.trim());
    }
  }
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
