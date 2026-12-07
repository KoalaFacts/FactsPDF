import { resolve } from 'node:path';
import type { Resource } from '../host.ts';
import type { ExpandedProperty } from './expand.ts';

export type ContextId =
  | 'block'
  | 'inline'
  | 'pseudo'
  | 'positioned'
  | 'flex-container'
  | 'flex-item'
  | 'grid-container'
  | 'grid-item'
  | 'table'
  | 'table-cell'
  | 'list-item'
  | 'multicol'
  | 'replaced'
  | 'page'
  | 'inherited'
  | 'overridden'
  | 'page-break';

export const CONTEXT_ORDER: readonly ContextId[] = [
  'block',
  'inline',
  'pseudo',
  'positioned',
  'flex-container',
  'flex-item',
  'grid-container',
  'grid-item',
  'table',
  'table-cell',
  'list-item',
  'multicol',
  'replaced',
  'page',
  'inherited',
  'overridden',
  'page-break',
];

export const STRUCTURAL_CONTEXTS: readonly ContextId[] = [
  'inherited',
  'overridden',
  'table-cell',
  'list-item',
  'flex-item',
  'grid-item',
  'page-break',
];

export const SAMPLE_PNG_PATH = resolve(import.meta.dirname, 'assets/sample.png');
export const SAMPLE_IMAGE_RESOURCE: Resource = {
  kind: 'image',
  name: 'sample.png',
  path: SAMPLE_PNG_PATH,
};

export interface SelectedContexts {
  home: ContextId;
  others: ContextId[];
}

const OPPOSITE_VALUE_OVERRIDES: Record<string, string> = {
  // Initial keywords that do nothing unless contrasted against a non-initial baseline.
  none: 'block',
  visible: 'hidden',
  static: 'relative',
  normal: 'bold',
  ltr: 'rtl',
  'horizontal-tb': 'vertical-rl',
  nowrap: 'wrap',
  row: 'column',
  stretch: 'flex-start',
  'content-box': 'border-box',
  'border-box': 'padding-box',
  separate: 'collapse',
  show: 'hide',
  auto: '10px',
  baseline: 'center',
  clip: 'ellipsis',
  solid: 'dashed',
  medium: 'thick',
  '0': '12px',
  '0px': '12px',
  '1': '0.5',
  '100%': '50%',
  currentcolor: '#2060c0',
  transparent: '#d0e0f0',
};

const PROPERTY_OPPOSITE_OVERRIDES: Record<string, Record<string, string>> = {
  float: { none: 'left' },
  clear: { none: 'both' },
  display: { block: 'inline-block', inline: 'block', none: 'block' },
  visibility: { visible: 'hidden' },
  overflow: { visible: 'hidden' },
  'overflow-x': { visible: 'hidden' },
  'overflow-y': { visible: 'hidden' },
  'font-weight': { normal: '700', '400': '700' },
  'font-style': { normal: 'italic' },
  'text-decoration-line': { none: 'underline' },
  'text-transform': { none: 'uppercase' },
  'white-space': { normal: 'pre' },
  direction: { ltr: 'rtl' },
  'list-style-type': { none: 'square', disc: 'square' },
  opacity: { '1': '0.35' },
  color: { currentcolor: '#c02040' },
  'background-color': { transparent: '#d8e8ff' },
  'border-style': { none: 'solid' },
  'border-top-style': { none: 'solid' },
  'border-right-style': { none: 'solid' },
  'border-bottom-style': { none: 'solid' },
  'border-left-style': { none: 'solid' },
  position: { static: 'relative' },
  'box-sizing': { 'content-box': 'border-box' },
  'border-collapse': { separate: 'collapse' },
  'empty-cells': { show: 'hide' },
  'table-layout': { auto: 'fixed' },
  'flex-direction': { row: 'column' },
  'flex-wrap': { nowrap: 'wrap' },
  'justify-content': { normal: 'center', 'flex-start': 'center' },
  'align-items': { normal: 'center', stretch: 'center' },
  content: { normal: '"compat"', none: '"compat"' },
  'font-family': { serif: 'sans-serif' },
  'outline-color': { currentcolor: '#c02040', auto: '#c02040' },
  'overflow-wrap': { normal: 'break-word' },
  'word-break': { normal: 'break-all' },
  'text-wrap': { wrap: 'nowrap' },
  'transform-origin': { center: 'left top', '50% 50%': 'left top', 'center center': 'left top' },
  'vertical-align': { baseline: 'top' },
  quotes: { auto: 'none', none: '"[" "]"' },
  'counter-reset': { none: 'compat-ident 0' },
  'counter-increment': { none: 'compat-ident 1' },
  'counter-set': { none: 'compat-ident 0' },
  'grid-column': { auto: '-1' },
  'grid-row': { auto: '-1' },
  'grid-template-areas': { none: '"compat"' },
};

const HOME_CONTEXT_OVERRIDES: Partial<Record<string, ContextId>> = {
  'align-items': 'flex-container',
  'place-content': 'flex-container',
  'grid-column': 'grid-item',
  'grid-row': 'grid-item',
  'vertical-align': 'inline',
  'overflow-wrap': 'block',
  'word-break': 'block',
  'white-space': 'block',
  'white-space-collapse': 'block',
  'tab-size': 'block',
  hyphens: 'block',
  'text-justify': 'block',
};

export function oppositeBaselineFor(prop: ExpandedProperty, testedValue: string): string | undefined {
  const lower = testedValue.trim().toLowerCase();
  const byProp = PROPERTY_OPPOSITE_OVERRIDES[prop.name]?.[lower];
  if (byProp) return byProp;

  if (lower === 'initial' || lower === 'unset' || lower === 'revert' || lower === 'revert-layer' || lower === 'inherit') {
    return prop.sampleValue;
  }

  if (prop.initial && lower === prop.initial.trim().toLowerCase()) {
    return prop.sampleValue !== testedValue ? prop.sampleValue : undefined;
  }

  const genericOpp = OPPOSITE_VALUE_OVERRIDES[lower];
  if (genericOpp && genericOpp.toLowerCase() !== lower) {
    // Only pick generic opposite if the property syntax could plausibly use something other than numeric '12px' for non-length props.
    if (prop.supportsMath || !/\dpx$/.test(genericOpp)) {
      return genericOpp;
    }
  }
  return undefined;
}

function addIfMissing(list: ContextId[], id: ContextId): void {
  if (!list.includes(id)) list.push(id);
}

export function selectContexts(prop: ExpandedProperty): SelectedContexts {
  const applies = (prop.appliesTo ?? '').toLowerCase();
  const name = prop.name.toLowerCase();

  const applicable: ContextId[] = [];
  const nonApplicable: ContextId[] = [];

  if (name === 'page' || applies.includes('page context') || applies.includes('@page')) {
    addIfMissing(applicable, 'page');
  }
  if (name === 'content') {
    addIfMissing(applicable, 'pseudo');
  }
  if (
    applies.includes('positioned') ||
    name === 'top' ||
    name === 'right' ||
    name === 'bottom' ||
    name === 'left' ||
    name === 'z-index' ||
    name.startsWith('inset')
  ) {
    addIfMissing(applicable, 'positioned');
  }
  if (applies.includes('all elements')) {
    addIfMissing(applicable, 'block');
    addIfMissing(applicable, 'inline');
  }
  if (applies.includes('flex container')) addIfMissing(applicable, 'flex-container');
  if (applies.includes('flex item')) addIfMissing(applicable, 'flex-item');
  if (applies.includes('grid container')) addIfMissing(applicable, 'grid-container');
  if (applies.includes('grid item')) addIfMissing(applicable, 'grid-item');
  if (
    applies.includes('table cell') ||
    applies.includes('table') ||
    applies.includes('border-collapse') ||
    applies.includes('table-layout') ||
    name.includes('table') ||
    name === 'border-spacing' ||
    name === 'caption-side' ||
    name === 'empty-cells'
  ) {
    addIfMissing(applicable, applies.includes('table cell') ? 'table-cell' : 'table');
  }
  if (applies.includes('list item') || name.startsWith('list-style') || name.startsWith('counter-')) {
    addIfMissing(applicable, 'list-item');
  }
  if (applies.includes('multicol') || applies.includes('multi-column') || name.startsWith('column-') || name === 'columns') {
    addIfMissing(applicable, 'multicol');
  }
  if (applies.includes('replaced') || name.startsWith('object-') || name === 'image-rendering') {
    addIfMissing(applicable, 'replaced');
  }
  if (applies === 'text' || applies.includes('inline')) {
    addIfMissing(applicable, 'inline');
  }
  if (applies.includes('block') || applies.includes('scroll')) {
    addIfMissing(applicable, 'block');
  }

  const overrideHome = HOME_CONTEXT_OVERRIDES[name];
  if (overrideHome) {
    const idx = applicable.indexOf(overrideHome);
    if (idx > 0) applicable.splice(idx, 1);
    if (idx !== 0) applicable.unshift(overrideHome);
  } else if (applicable.length === 0) {
    applicable.push('block');
  }
  const home = applicable[0];

  // Always pick up to 2 distinct non-applicable contexts from the fixed list
  for (const candidate of ['page', 'replaced', 'inline', 'table', 'block'] as const) {
    if (nonApplicable.length >= 2) break;
    if (!applicable.includes(candidate) && !nonApplicable.includes(candidate)) {
      nonApplicable.push(candidate);
    }
  }

  const others: ContextId[] = [];
  for (const ctx of [...applicable, ...nonApplicable.slice(0, 2), ...STRUCTURAL_CONTEXTS]) {
    if (ctx !== home) addIfMissing(others, ctx);
  }
  return { home, others };
}

function renderScaffoldCss(context: ContextId, sampleVar: string, extraRule: string, targetDecl: string): string {
  const vars = `:root{--compat-v:${sampleVar};}`;
  const common = `${vars}body{margin:0;font-size:12pt;line-height:1.4;color:#222}`;
  switch (context) {
    case 'block':
      return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:160pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Target text<br>Second line</div><div class="after">After</div></div>`;
    case 'inline':
      return `<style>${common}.wrap{width:220pt;background:#f4f4f6;padding:4pt}.target{border:1pt solid #444;background:#e8eef8;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}</style><p class="wrap">Lead <span class="target">Target inline text</span> tail.</p>`;
    case 'pseudo':
      return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6;counter-reset:item 1}.target{display:block;width:160pt;padding:4pt;border:1pt solid #444;background:#e8eef8;quotes:"[" "]"}${extraRule ? `.target::before{color:#b02040;${extraRule}}` : ''}${targetDecl ? `.target::before{color:#b02040;${targetDecl}}` : ''}</style><div class="wrap"><div class="target" data-compat="Data">Body text</div></div>`;
    case 'positioned':
      return `<style>${common}.wrap{position:relative;width:220pt;height:90pt;background:#f4f4f6;padding:4pt}.target{position:relative;display:block;width:120pt;height:36pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Positioned target</div><div class="after">After</div></div>`;
    case 'flex-container':
      return `<style>${common}.target{display:flex;width:210pt;min-height:60pt;padding:4pt;border:1pt solid #444;background:#f4f4f6;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}.item{width:48pt;height:24pt;background:#78a0d8;border:1pt solid #235;color:#fff}</style><div class="target"><div class="item">A</div><div class="item">B</div><div class="item">C</div></div>`;
    case 'flex-item':
      return `<style>${common}.flex{display:flex;width:210pt;min-height:60pt;background:#f4f4f6;gap:6pt;align-items:flex-start}.target{width:60pt;background:#78a0d8;border:1pt solid #235;color:#fff;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}.sib{width:50pt;height:24pt;background:#ccc}</style><div class="flex"><div class="target">Item text</div><div class="sib">Sib</div></div>`;
    case 'grid-container':
      return `<style>${common}.target{display:grid;grid-template-columns:60pt 60pt;width:200pt;min-height:60pt;padding:4pt;border:1pt solid #444;background:#f4f4f6;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}.item{height:24pt;background:#78a0d8;border:1pt solid #235;color:#fff}</style><div class="target"><div class="item">1</div><div class="item">2</div><div class="item">3</div><div class="item">4</div></div>`;
    case 'grid-item':
      return `<style>${common}.grid{display:grid;grid-template-columns:80pt 80pt;gap:6pt;width:200pt;background:#f4f4f6}.target{background:#78a0d8;border:1pt solid #235;color:#fff;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}.sib{height:24pt;background:#ccc}</style><div class="grid"><div class="target">Cell 1</div><div class="sib">Cell 2</div></div>`;
    case 'table':
      return `<style>${common}.target{width:200pt;border:1pt solid #444;background:#f4f4f6;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}td,th{border:1pt solid #777;padding:4pt;width:60pt;height:20pt}</style><table class="target"><caption>Cap</caption><tr><th>H1</th><th>H2</th></tr><tr><td>A</td><td></td></tr></table>`;
    case 'table-cell':
      return `<style>${common}table{width:200pt;border:1pt solid #444}.target{border:1pt solid #777;padding:4pt;background:#e8eef8;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}td.sib{border:1pt solid #777;width:60pt}</style><table><tr><td class="target">Cell text</td><td class="sib">Sib</td></tr></table>`;
    case 'list-item':
      return `<style>${common}ul{padding-left:20pt;margin:0}.target{background:#e8eef8;border:1pt solid #444;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}</style><ul><li class="target">First item</li><li>Second item</li></ul>`;
    case 'multicol':
      return `<style>${common}.target{column-count:2;width:220pt;padding:4pt;border:1pt solid #444;background:#f4f4f6;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}p{margin:0 0 4pt 0}</style><div class="target"><p>One two three four</p><p>Five six seven eight</p></div>`;
    case 'replaced':
      return `<style>${common}.target{width:64pt;height:48pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}</style><img class="target" src="sample.png" alt="sample">`;
    case 'page':
      return `<style>${common}${extraRule ? `@page{${extraRule}}` : ''}${targetDecl ? `@page{${targetDecl}}` : ''}p{margin:0}</style><p>Page box text</p>`;
    case 'inherited':
      return `<style>${common}.parent{padding:4pt;border:1pt solid #444;background:#f4f4f6;${extraRule}${targetDecl ? `${targetDecl}` : ''}}.target{padding:4pt;background:#e8eef8}</style><div class="parent"><div class="target">Inherited child text</div></div>`;
    case 'overridden': {
      const parentRule = `${sampleVar}`;
      void parentRule;
      return `<style>${common}.parent{padding:4pt;border:1pt solid #444;background:#f4f4f6;${extraRule}}.target{padding:4pt;background:#e8eef8}${targetDecl ? `.target{${targetDecl}}` : ''}</style><div class="parent"><div class="target">Overridden child text</div></div>`;
    }
    case 'page-break':
      return `<style>${common}.spacer{height:310pt;background:#f4f4f6}.target{width:180pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${targetDecl ? `.target{${targetDecl}}` : ''}</style><div class="spacer">Spacer</div><div class="target"><p>Line 1 before break</p><p>Line 2 after break</p><p>Line 3 tail</p></div>`;
  }
}

function renderPropertyHomeScaffold(
  propName: string,
  context: ContextId,
  sampleVar: string,
  extraRule: string,
  targetDecl: string,
): string | undefined {
  const normalizedVar = propName === 'outline-color' && sampleVar === 'auto' ? '#c02040' : sampleVar;
  const vars = `:root{--compat-v:${normalizedVar};}`;
  const common = `${vars}body{margin:0;font-size:12pt;line-height:1.4;color:#222}`;
  const declSuffix = targetDecl ? `.target{${targetDecl}}` : '';

  if (context === 'block') {
    switch (propName) {
      case 'outline-width':
        return `<style>${common}.wrap{width:220pt;padding:16pt;background:#f4f4f6}.target{display:block;width:160pt;padding:4pt;border:1pt solid #444;background:#e8eef8;outline-style:solid;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Target text<br>Second line</div><div class="after">After</div></div>`;
      case 'outline-color':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:160pt;padding:4pt;border:1pt solid #444;background:#e8eef8;outline-style:solid;outline-width:4pt;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Target text<br>Second line</div><div class="after">After</div></div>`;
      case 'transform-origin':
        return `<style>${common}.wrap{width:220pt;padding:48pt;background:#f4f4f6}.target{display:block;width:120pt;padding:4pt;border:1pt solid #444;background:#e8eef8;transform:rotate(15deg);${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Target text<br>Second line</div><div class="after">After</div></div>`;
      case 'overflow-wrap':
      case 'word-break':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:60pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Alpha Supercalifragilisticexpialidocious Omega</div><div class="after">After</div></div>`;
      case 'white-space':
      case 'white-space-collapse':
      case 'text-wrap':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:72pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Alpha   Beta\nGamma Delta Epsilon Zeta</div><div class="after">After</div></div>`;
      case 'tab-size':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:160pt;padding:4pt;border:1pt solid #444;background:#e8eef8;white-space:pre;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">A\tB\tC</div><div class="after">After</div></div>`;
      case 'counter-reset':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6;counter-reset:compat-ident 5}.target{display:block;width:160pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${declSuffix}.target::before{content:counter(compat-ident) " ";color:#b02040}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Target text</div><div class="after">After</div></div>`;
      case 'counter-increment':
      case 'counter-set':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6;counter-reset:compat-ident 2}.target{display:block;width:160pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${declSuffix}.target::before{content:counter(compat-ident) " ";color:#b02040}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Target text</div><div class="after">After</div></div>`;
      case 'quotes':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:160pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target"><q>Quoted</q> text</div><div class="after">After</div></div>`;
      case 'text-underline-position':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:160pt;padding:4pt;border:1pt solid #444;background:#e8eef8;text-decoration:underline;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Target gypq text<br>Second line</div><div class="after">After</div></div>`;
      case 'text-justify':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:120pt;padding:4pt;border:1pt solid #444;background:#e8eef8;text-align:justify;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">Alpha beta gamma delta epsilon zeta eta theta iota kappa</div><div class="after">After</div></div>`;
      case 'hyphens':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:64pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap" lang="en"><div class="target">Internationalization demonstration</div><div class="after">After</div></div>`;
      case 'text-wrap-style':
        return `<style>${common}.wrap{width:220pt;padding:6pt;background:#f4f4f6}.target{display:block;width:110pt;padding:4pt;border:1pt solid #444;background:#e8eef8;${extraRule}}${declSuffix}.after{height:10pt;background:#ddd}</style><div class="wrap"><div class="target">The quick brown fox jumps over the lazy dog today</div><div class="after">After</div></div>`;
    }
  } else if (context === 'inline' && propName === 'vertical-align') {
    return `<style>${common}.wrap{width:220pt;background:#f4f4f6;padding:4pt}.target{border:1pt solid #444;background:#e8eef8;${extraRule}}${declSuffix}</style><p class="wrap"><span style="font-size:24pt">Tall</span> <span class="target">Target inline text</span> tail.</p>`;
  } else if (context === 'table' && propName === 'table-layout') {
    return `<style>${common}.target{width:200pt;border:1pt solid #444;background:#f4f4f6;${extraRule}}${declSuffix}td,th{border:1pt solid #777;padding:4pt}th:first-child{width:40pt}</style><table class="target"><caption>Cap</caption><tr><th>H1</th><th>H2</th></tr><tr><td>Superlongunbreakableword</td><td>B</td></tr></table>`;
  } else if (context === 'grid-item' && propName === 'grid-row') {
    return `<style>${common}.grid{display:grid;grid-template-columns:80pt 80pt;grid-template-rows:24pt 24pt;gap:6pt;width:200pt;background:#f4f4f6}.target{background:#78a0d8;border:1pt solid #235;color:#fff;${extraRule}}${declSuffix}.sib{height:24pt;background:#ccc}</style><div class="grid"><div class="target">Cell 1</div><div class="sib">Cell 2</div></div>`;
  } else if (context === 'grid-container' && propName === 'grid-template-areas') {
    return `<style>${common}.target{display:grid;grid-template-columns:60pt 60pt;width:200pt;min-height:60pt;padding:4pt;border:1pt solid #444;background:#f4f4f6;${extraRule}}${declSuffix}.item{height:24pt;background:#78a0d8;border:1pt solid #235;color:#fff}.item:last-child{grid-area:compat}</style><div class="target"><div class="item">1</div><div class="item">2</div><div class="item">3</div><div class="item">4</div></div>`;
  }
  return undefined;
}

export function buildPropertyDocument(
  prop: ExpandedProperty,
  context: ContextId,
  value: string,
  withDeclaration: boolean,
  isHome = false,
): { html: string; usesImage: boolean } {
  const decl = withDeclaration ? `${prop.name}:${value};` : '';
  let baseRule = '';
  if (context === 'inherited' || context === 'overridden') {
    const parentVal = context === 'overridden' ? prop.sampleValue : oppositeBaselineFor(prop, value);
    baseRule = context === 'overridden' ? `${prop.name}:${parentVal};` : parentVal ? `${prop.name}:${parentVal};` : '';
  } else {
    const opposite = oppositeBaselineFor(prop, value);
    if (opposite) baseRule = `${prop.name}:${opposite};`;
  }

  const html =
    (isHome ? renderPropertyHomeScaffold(prop.name, context, prop.sampleValue, baseRule, decl) : undefined) ??
    renderScaffoldCss(context, prop.sampleValue, baseRule, decl);
  const usesImage = context === 'replaced' || value.includes('sample.png') || prop.sampleValue.includes('sample.png');
  return { html, usesImage };
}
