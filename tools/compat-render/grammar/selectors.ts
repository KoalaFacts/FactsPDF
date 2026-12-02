import { hash } from '../store.ts';
import type { GeneratedCase } from './css-cases.ts';
import type { CssSpecData, NotGeneratedItem } from './expand.ts';

const SELECTOR_SCAFFOLD = `<div id="compat-id" class="box alpha" lang="en" dir="ltr" data-compat="one two" title="sample-title">
  <h2>Heading</h2>
  <p class="lead">First <span class="inner">word</span></p>
  <p class="second">Second line text</p>
  <p class="empty"></p>
  <input type="text" value="abc">
  <input type="text" placeholder="hint">
  <input type="email" value="not-an-email">
  <input type="checkbox" checked>
  <input type="text" readonly value="ro">
  <details open><summary>Sum</summary><p>Open body</p></details>
  <ul><li>One</li><li>Two</li><li>Three</li></ul>
  <div class="sole"><a href="https://example.invalid">Link</a></div>
</div>`;

const PER_SELECTOR_SCAFFOLD: Record<string, string> = {
  ':disabled': '<input type="text" disabled value="off">',
  ':required': '<input type="text" required value="req">',
  ':in-range': '<input type="number" min="1" max="10" value="5">',
  ':out-of-range': '<input type="number" min="1" max="10" value="20">',
  '::file-selector-button': '<input type="file">',
};

const PAGE_SCAFFOLD = `<p>Page 1</p><div style="break-before:right">Page 3</div>`;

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
  ':checked': 'input:checked',
  ':disabled': 'input:disabled',
  ':enabled': 'input:enabled',
  ':read-only': 'input:read-only',
  ':read-write': 'input:read-write',
  ':placeholder-shown': 'input:placeholder-shown',
  ':default': 'input:default',
  ':optional': 'input:optional',
  ':required': 'input:required',
  ':valid': 'input:valid',
  ':invalid': 'input:invalid',
  ':in-range': 'input:in-range',
  ':out-of-range': 'input:out-of-range',
  ':open': 'details:open',
  ':heading': 'h2:heading',
  ':root': ':root .lead',
  ':scope': ':scope .lead',
  ':defined': 'p:defined',
  ':before': '.lead:before',
  ':after': '.lead:after',
  '::before': '.lead::before',
  '::after': '.lead::after',
  ':first-line': '.second:first-line',
  '::first-line': '.second::first-line',
  ':first-letter': '.lead:first-letter',
  '::first-letter': '.lead::first-letter',
  '::marker': 'li::marker',
  '::placeholder': 'input::placeholder',
  '::-webkit-input-placeholder': 'input::-webkit-input-placeholder',
  '::file-selector-button': 'input::file-selector-button',
  '::details-content': 'details::details-content',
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
  return SPECIFIC_SELECTORS[name];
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
      notGenerated.push({
        kind: 'selector',
        name: sel.name,
        reason: 'requires interactive, selection, media, or unmapped host state not exercisable in static print',
      });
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
      sel.name === '::before' || sel.name === '::after' || sel.name === ':before' || sel.name === ':after'
        ? 'content:"*";color:#b02040;'
        : 'color:#b02040;background:#dde8f8;';
    const css = isPage
      ? `${concrete} { margin: 56pt; }`
      : isNested
        ? `${concrete} { ${decl} } }`
        : `${concrete} { ${decl} }`;
    const controlCss = isPage ? '' : `.__compat-no-match__ { ${decl} }`;
    const scaffold = isPage ? PAGE_SCAFFOLD : (PER_SELECTOR_SCAFFOLD[sel.name] ?? SELECTOR_SCAFFOLD);

    cases.push({
      name: caseName,
      feature: `selector.${sel.name}`,
      area: 'selector',
      kind: 'selector',
      alternative: 'basic',
      context: 'scaffold',
      cssSupportsTest: isPage || isNested ? undefined : `selector(${concrete})`,
      html: `<style>${css}</style>${scaffold}`,
      control: `<style>${controlCss}</style>${scaffold}`,
      resources: [],
      hash: hash('grammar-sel-v1', caseName, css, controlCss, scaffold),
    });
  }

  return { cases, notGenerated };
}
