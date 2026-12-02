import { hash } from '../store.ts';
import type { GeneratedCase } from './css-cases.ts';
import type { CssSpecData, NotGeneratedItem } from './expand.ts';

const SELECTOR_SCAFFOLD = `<div id="compat-id" class="box alpha" lang="en" dir="ltr" data-compat="one two" title="sample-title">
  <p class="lead">First <span class="inner">word</span></p>
  <p class="second">Second line text</p>
  <p class="empty"></p>
  <input type="text" value="abc">
  <input type="text" placeholder="hint">
  <input type="checkbox" checked>
  <input type="text" disabled value="off">
  <input type="text" readonly value="ro">
  <ul><li>One</li><li>Two</li><li>Three</li></ul>
  <div class="sole"><a href="https://example.invalid">Link</a></div>
</div>`;

const SPECIFIC_SELECTORS: Record<string, string> = {
  ':first-child': '.box > :first-child',
  ':last-child': '.box > :last-child',
  ':only-child': 'a:only-child',
  ':first-of-type': '.box > p:first-of-type',
  ':last-of-type': '.box > p:last-of-type',
  ':only-of-type': 'ul:only-of-type',
  ':empty': '.empty:empty',
  ':nth-child()': 'li:nth-child(2)',
  ':nth-last-child()': 'li:nth-last-child(2)',
  ':nth-of-type()': 'p:nth-of-type(2)',
  ':nth-last-of-type()': 'p:nth-last-of-type(2)',
  ':not()': 'p:not(.empty)',
  ':is()': ':is(.lead, .second)',
  ':where()': ':where(.lead, .second)',
  ':has()': '.box:has(.inner)',
  ':lang()': 'div:lang(en)',
  ':dir()': 'div:dir(ltr)',
  ':any-link': 'a:any-link',
  ':link': 'a:link',
  ':visited': 'a:visited',
  ':checked': 'input:checked',
  ':disabled': 'input:disabled',
  ':enabled': 'input:enabled',
  ':read-only': 'input:read-only',
  ':read-write': 'input:read-write',
  ':placeholder-shown': 'input:placeholder-shown',
  ':default': 'input:default',
  ':root': ':root .lead',
  '::before': '.lead::before',
  '::after': '.lead::after',
  '::first-line': '.second::first-line',
  '::first-letter': '.lead::first-letter',
  '::marker': 'li::marker',
  '::placeholder': 'input::placeholder',
  '::selection': '.lead::selection',
  ':first': '@page :first',
  ':left': '@page :left',
  ':right': '@page :right',
  ':blank': '@page :blank',
  '&': '.box { & .lead',
};

function sanitize(name: string): string {
  return name.replace(/[^a-zA-Z0-9_-]+/g, '-').replace(/^-+|-+$/g, '').toLowerCase() || 'sel';
}

function buildConcreteSelector(name: string): string | undefined {
  const mapped = SPECIFIC_SELECTORS[name];
  if (mapped) return mapped;

  if (name.startsWith('::') || name.startsWith(':')) {
    if (name.endsWith('()')) {
      const inner = name.slice(0, -2);
      if (inner.includes('nth')) return `li${inner}(1)`;
      return `.box${inner}(.lead)`;
    }
    if (name.startsWith('::')) return `.lead${name}`;
    return `div${name}`;
  }
  return undefined;
}

export function generateSelectorCases(spec: CssSpecData): {
  cases: GeneratedCase[];
  notGenerated: NotGeneratedItem[];
} {
  const cases: GeneratedCase[] = [];
  const notGenerated: NotGeneratedItem[] = [];
  const seen = new Set<string>();

  for (const sel of [...spec.selectors].sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0))) {
    const concrete = buildConcreteSelector(sel.name);
    if (!concrete) {
      notGenerated.push({ kind: 'selector', name: sel.name, reason: 'selector syntax requires context not representable as a bare rule' });
      continue;
    }

    const key = sanitize(sel.name);
    let caseName = `selector.${key}/match`;
    let n = 2;
    while (seen.has(caseName)) caseName = `selector.${key}/match-${n++}`;
    seen.add(caseName);

    const isPage = concrete.startsWith('@page ');
    const isNested = concrete.includes('{');
    const decl =
      sel.name === '::before' || sel.name === '::after'
        ? 'content:"*";color:#b02040;background:#dde8f8;'
        : 'color:#b02040;background:#dde8f8;';
    const css = isPage
      ? `${concrete} { margin: 56pt; }`
      : isNested
        ? `${concrete} { ${decl} } }`
        : `${concrete} { ${decl} }`;
    const controlCss = isPage ? `@page __compat-no-match__ { margin: 56pt; }` : `.__compat-no-match__ { ${decl} }`;

    cases.push({
      name: caseName,
      feature: `selector.${sel.name}`,
      area: 'selector',
      kind: 'selector',
      alternative: 'basic',
      context: 'scaffold',
      cssSupportsTest: isPage || isNested ? undefined : `selector(${concrete})`,
      html: `<style>${css}</style>${SELECTOR_SCAFFOLD}`,
      control: `<style>${controlCss}</style>${SELECTOR_SCAFFOLD}`,
      resources: [],
      hash: hash('grammar-sel-v1', caseName, css, controlCss, SELECTOR_SCAFFOLD),
    });
  }

  return { cases, notGenerated };
}
