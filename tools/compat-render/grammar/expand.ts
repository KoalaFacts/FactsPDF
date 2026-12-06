import { createRequire } from 'node:module';

const require = createRequire(import.meta.url);
const cssAll = require('@webref/css') as {
  listAll(): Promise<CssSpecData>;
};
const { definitionSyntax } = require('css-tree') as {
  definitionSyntax: {
    parse(syntax: string): SyntaxNode;
    generate(node: SyntaxNode): string;
  };
};

export interface CssSpecProperty {
  name: string;
  href?: string;
  legacyAliasOf?: string;
  syntax?: string;
  initial?: string;
  inherited?: string;
  appliesTo?: string;
}

export interface CssSpecNamedSyntax {
  name: string;
  href?: string;
  syntax?: string;
}

export interface CssSpecAtRule {
  name: string;
  href?: string;
  value?: string;
  descriptors?: { name: string; syntax?: string; value?: string; initial?: string }[];
}

export interface CssSpecData {
  properties: CssSpecProperty[];
  types: CssSpecNamedSyntax[];
  functions: CssSpecNamedSyntax[];
  selectors: CssSpecNamedSyntax[];
  atrules: CssSpecAtRule[];
}

export interface SyntaxOpts {
  type: 'Range';
  min: number | null;
  max: number | null;
}

export type SyntaxNode =
  | { type: 'Group'; combinator: ' ' | '|' | '||' | '&&'; terms: SyntaxNode[]; disallowEmpty?: boolean; explicit?: boolean }
  | { type: 'Keyword'; name: string }
  | { type: 'Type'; name: string; opts?: SyntaxOpts | null }
  | { type: 'Property'; name: string }
  | { type: 'Function'; name: string }
  | { type: 'Multiplier'; term: SyntaxNode; min: number; max: number; comma?: boolean }
  | { type: 'Token'; value: string }
  | { type: 'Comma' }
  | { type: 'String'; value: string }
  | { type: 'Boolean' }
  | { type: 'AtKeyword'; name: string };

export interface Alternative {
  id: string;
  label: string;
  values: string[];
  representative: string;
  generic?: true;
}

export interface NotGeneratedItem {
  kind: 'property' | 'atrule' | 'selector' | 'function' | 'element' | 'script';
  name: string;
  reason: string;
}

export interface ExpandedProperty {
  name: string;
  syntax: string;
  initial?: string;
  inherited?: string;
  appliesTo?: string;
  legacyAliasOf?: string;
  sampleValue: string;
  alternatives: Alternative[];
  supportsMath: boolean;
}

export const MAX_VALUES_PER_ALTERNATIVE = 24;
export const MAX_COMBINATIONS_PER_PROPERTY = 4;
const MAX_EXPANSION_DEPTH = 8;
const COLOR_HEX_RE = /^#[0-9a-fA-F]{3,8}$/;

interface TypeValues {
  values: string[];
  supportsMath?: boolean;
}

const LENGTH_UNITS = ['px', 'pt', 'pc', 'in', 'cm', 'mm', 'q', 'em', 'rem', 'ch', 'ex', 'lh', 'rlh', 'vw', 'vh', 'vmin', 'vmax'] as const;
const ANGLE_UNITS = ['deg', 'rad', 'grad', 'turn'] as const;
const TIME_UNITS = ['ms', 's'] as const;
const RESOLUTION_UNITS = ['dpi', 'dpcm', 'dppx', 'x'] as const;
const FREQUENCY_UNITS = ['hz', 'khz'] as const;

function clampRange(min: number | null, max: number | null): { low: number; high: number; allowNegative: boolean; allowZero: boolean } {
  const allowNegative = min === null || min < 0;
  const allowZero = (min === null || min <= 0) && (max === null || max >= 0);
  const low = min !== null ? min : -4;
  const high = max !== null ? max : 100;
  return { low, high, allowNegative, allowZero };
}

function expandNumeric(kind: 'number' | 'integer' | 'length' | 'percentage' | 'angle' | 'time' | 'resolution' | 'frequency' | 'flex', opts?: SyntaxOpts | null): TypeValues {
  const { low, high, allowNegative, allowZero } = clampRange(opts?.min ?? null, opts?.max ?? null);
  const pickPos = (preferred: number): number => {
    if (opts?.max !== null && opts?.max !== undefined && preferred > high) return high;
    if (opts?.min !== null && opts?.min !== undefined && preferred < low) return low;
    return preferred;
  };
  const values: string[] = [];

  switch (kind) {
    case 'integer': {
      if (allowZero) values.push('0');
      values.push(String(Math.ceil(pickPos(1))));
      values.push(String(Math.floor(pickPos(2))));
      if (opts?.max !== null && opts?.max !== undefined && high > 2) values.push(String(Math.floor(high)));
      if (allowNegative) values.push(String(Math.max(Math.ceil(low), -1)));
      break;
    }
    case 'number': {
      if (allowZero) values.push('0');
      values.push(String(pickPos(1)));
      values.push(String(pickPos(0.5)));
      if (opts?.max !== null && opts?.max !== undefined && high > 1) values.push(String(high));
      if (allowNegative) values.push(String(Math.max(low, -1)));
      break;
    }
    case 'percentage': {
      if (allowZero) values.push('0%');
      values.push(`${pickPos(50)}%`);
      if (!opts || (high >= 100 && low <= 100)) values.push('100%');
      if (allowNegative) values.push(`${Math.max(low, -10)}%`);
      break;
    }
    case 'length': {
      const n = pickPos(12);
      const unitN = pickPos(2);
      if (allowZero) values.push('0px');
      values.push(`${n}px`);
      if (allowNegative) values.push(`${Math.max(low, -4)}px`);
      for (const unit of LENGTH_UNITS) {
        if (unit === 'px') continue;
        values.push(`${unitN}${unit}`);
      }
      break;
    }
    case 'angle': {
      if (allowZero) values.push('0deg');
      values.push('45deg');
      if (allowNegative) values.push('-45deg');
      for (const unit of ANGLE_UNITS) values.push(`1${unit}`);
      break;
    }
    case 'time': {
      if (allowZero) values.push('0s');
      values.push('250ms', '1s');
      for (const unit of TIME_UNITS) values.push(`10${unit}`);
      if (allowNegative) values.push('-1s');
      break;
    }
    case 'resolution': {
      values.push('96dpi', '38dpcm', '2dppx', '2x');
      void RESOLUTION_UNITS;
      break;
    }
    case 'frequency': {
      values.push('440hz', '2khz');
      void FREQUENCY_UNITS;
      break;
    }
    case 'flex': {
      if (allowZero) values.push('0fr');
      values.push('1fr', '2.5fr');
      break;
    }
  }
  return { values: dedupe(values), supportsMath: true };
}

function expandBuiltinType(name: string, opts?: SyntaxOpts | null): TypeValues | undefined {
  switch (name) {
    case 'length':
      return expandNumeric('length', opts);
    case 'percentage':
      return expandNumeric('percentage', opts);
    case 'length-percentage': {
      const len = expandNumeric('length', opts).values;
      const pct = expandNumeric('percentage', opts).values;
      return { values: dedupe([...len, ...pct]), supportsMath: true };
    }
    case 'number':
      return expandNumeric('number', opts);
    case 'integer':
      return expandNumeric('integer', opts);
    case 'number-percentage': {
      const num = expandNumeric('number', opts).values;
      const pct = expandNumeric('percentage', opts).values;
      return { values: dedupe([...num, ...pct]), supportsMath: true };
    }
    case 'angle':
      return expandNumeric('angle', opts);
    case 'angle-percentage': {
      const ang = expandNumeric('angle', opts).values;
      const pct = expandNumeric('percentage', opts).values;
      return { values: dedupe([...ang, ...pct]), supportsMath: true };
    }
    case 'time':
      return expandNumeric('time', opts);
    case 'time-percentage': {
      const time = expandNumeric('time', opts).values;
      const pct = expandNumeric('percentage', opts).values;
      return { values: dedupe([...time, ...pct]), supportsMath: true };
    }
    case 'resolution':
      return expandNumeric('resolution', opts);
    case 'frequency':
      return expandNumeric('frequency', opts);
    case 'frequency-percentage': {
      const freq = expandNumeric('frequency', opts).values;
      const pct = expandNumeric('percentage', opts).values;
      return { values: dedupe([...freq, ...pct]), supportsMath: true };
    }
    case 'flex':
      return expandNumeric('flex', opts);
    case 'zero':
      return { values: ['0'], supportsMath: false };
    case 'ratio':
      return { values: ['16 / 9', '1 / 1', '4 / 3'], supportsMath: false };
    case 'color':
      return { values: ['#c02040', '#11223344', 'rgb(30, 120, 210)', 'hsl(210, 70%, 45%)', 'currentcolor', 'transparent'] };
    case 'hex-color':
      return { values: ['#c02040', '#123'] };
    case 'alpha-value':
      return { values: ['0', '0.5', '1', '50%'], supportsMath: true };
    case 'hue':
      return { values: ['0', '180', '90deg', '0.5turn'], supportsMath: true };
    case 'string':
      return { values: ['"compat"', '"•"'] };
    case 'custom-ident':
      return { values: ['compat-ident'] };
    case 'dashed-ident':
      return { values: ['--compat-ident'] };
    case 'custom-property-name':
      return { values: ['--compat-prop'] };
    case 'ident':
    case 'extension-name':
      return { values: ['compat-name'] };
    case 'id':
      return { values: ['compat-id'] };
    case 'target-name':
      return { values: ['compat-target'] };
    case 'url':
      return { values: ['url("sample.png")'] };
    case 'image':
      return { values: ['url("sample.png")', 'linear-gradient(#c02040, #2040c0)'] };
    case 'position':
      return { values: ['center', 'left top', '20px 10px', '50% 25%'] };
    case 'dimension':
      return { values: ['12px', '1em'] };
    case 'decibel':
      return { values: ['6db'] };
    case 'semitones':
      return { values: ['2st'] };
    case 'family-name':
    case 'font-family-name':
      return { values: ['"DejaVu Sans"'] };
    case 'generic-family':
    case 'generic-font-family':
      return { values: ['sans-serif', 'monospace', 'serif'] };
    case 'line-width':
      return { values: ['thin', 'medium', 'thick', '2px', '1pt'], supportsMath: true };
    case 'line-style':
      return { values: ['none', 'solid', 'dashed', 'dotted', 'double', 'groove', 'ridge', 'inset', 'outset'] };
    case 'counter-style':
      return { values: ['decimal', 'disc', 'lower-alpha'] };
    case 'basic-shape':
      return { values: ['inset(4px)', 'circle(40%)'] };
    case 'easing-function':
      return { values: ['linear', 'ease', 'cubic-bezier(0.2, 0.4, 0.6, 0.8)'] };
    case 'color-interpolation-method':
      return { values: ['in srgb', 'in oklch'] };
    case 'marker-ref':
      return { values: ['url(#compat-marker)'] };
    case 'size-keyword':
      return { values: ['a4', 'letter'] };
    case 'anchor-size()':
      return { values: ['anchor-size(width)'] };
    case 'anchor()':
      return { values: ['anchor(top)'] };
    case 'attr()':
      return { values: ['attr(data-compat)'] };
    case 'counter()':
      return { values: ['counter(compat)'] };
    case 'counters()':
      return { values: ['counters(compat, ".")'] };
    case 'symbols()':
      return { values: ['symbols(cyclic "*")'] };
    case 'running()':
      return { values: ['running(compat-header)'] };
    case 'string()':
      return { values: ['string(compat-title)'] };
    case 'content()':
      return { values: ['content(text)'] };
    case 'leader()':
      return { values: ['leader(dotted)'] };
    case 'calc-size()':
      return { values: ['calc-size(auto, size)'] };
    case 'repeat()':
      return { values: ['repeat(2, 40px)'] };
    case 'cubic-bezier()':
      return { values: ['cubic-bezier(0.2, 0.4, 0.6, 0.8)'] };
    case 'inset()':
      return { values: ['inset(4px)'] };
    case 'circle()':
      return { values: ['circle(40%)'] };
    case 'ellipse()':
      return { values: ['ellipse(40% 30%)'] };
    case 'polygon()':
      return { values: ['polygon(0 0, 100% 0, 50% 100%)'] };
    case 'path()':
      return { values: ['path("M 0 0 L 20 0 L 10 20 Z")'] };
    case 'xywh()':
      return { values: ['xywh(4px 4px 20px 20px)'] };
    case 'color-mix()':
      return { values: ['color-mix(in srgb, #c02040 50%, #2040c0)'] };
    case 'light-dark()':
      return { values: ['light-dark(#111111, #eeeeee)'] };
    case 'device-cmyk()':
      return { values: ['device-cmyk(0 0.8 0.6 0.1)'] };
    case 'rgb()':
      return { values: ['rgb(30, 120, 210)'] };
    case 'rgba()':
      return { values: ['rgba(30, 120, 210, 0.5)'] };
    case 'hsl()':
      return { values: ['hsl(210, 70%, 45%)'] };
    case 'hsla()':
      return { values: ['hsla(210, 70%, 45%, 0.5)'] };
    case 'hwb()':
      return { values: ['hwb(210 10% 20%)'] };
    case 'lab()':
      return { values: ['lab(50% 20 -30)'] };
    case 'lch()':
      return { values: ['lch(50% 40 210)'] };
    case 'oklab()':
      return { values: ['oklab(0.6 0.1 -0.1)'] };
    case 'oklch()':
      return { values: ['oklch(0.6 0.15 210)'] };
    case 'color()':
      return { values: ['color(srgb 0.2 0.5 0.8)'] };
    case 'top':
    case 'right':
    case 'bottom':
    case 'left':
      return { values: ['4px'] };
    case 'generic()':
      return { values: ['generic(compat)'] };
    default:
      return undefined;
  }
}

function dedupe(values: readonly string[]): string[] {
  const seen = new Set<string>();
  const out: string[] = [];
  for (const value of values) {
    const trimmed = value.trim();
    if (!trimmed || seen.has(trimmed)) continue;
    seen.add(trimmed);
    out.push(trimmed);
  }
  return out;
}

function capValues(values: readonly string[], limit = MAX_VALUES_PER_ALTERNATIVE): string[] {
  const unique = dedupe(values);
  if (unique.length <= limit) return unique;
  return unique.slice(0, limit);
}

function isSimpleLiteral(node: SyntaxNode): boolean {
  return node.type === 'Keyword' || node.type === 'Token' || node.type === 'Comma' || node.type === 'String' || node.type === 'AtKeyword';
}

function nodeLabel(node: SyntaxNode): string {
  switch (node.type) {
    case 'Keyword':
      return node.name;
    case 'Type':
      return `<${node.name}>`;
    case 'Property':
      return `<'${node.name}'>`;
    case 'Function':
      return `${node.name}()`;
    case 'Multiplier':
      return nodeLabel(node.term);
    case 'Token':
      return node.value;
    case 'Comma':
      return ',';
    case 'String':
      return `"${node.value}"`;
    default:
      return definitionSyntax.generate(node);
  }
}

class GrammarContext {
  readonly properties = new Map<string, CssSpecProperty>();
  readonly types = new Map<string, CssSpecNamedSyntax>();
  readonly functions = new Map<string, CssSpecNamedSyntax>();

  constructor(spec: CssSpecData) {
    for (const p of spec.properties) this.properties.set(p.name, p);
    for (const t of spec.types) this.types.set(t.name, t);
    for (const f of spec.functions) this.functions.set(f.name, f);
  }

  private expandFunctionCall(funcName: string, stack: Set<string>, depth: number, unresolved: string[]): ExpansionOutcome {
    const withParens = funcName.endsWith('()') ? funcName : `${funcName}()`;
    const builtin = expandBuiltinType(withParens);
    if (builtin) return { kind: 'ok', values: builtin.values, supportsMath: Boolean(builtin.supportsMath) };

    const specFunc = this.functions.get(withParens);
    if (specFunc?.syntax && depth < MAX_EXPANSION_DEPTH) {
      const key = `fn:${withParens}`;
      if (!stack.has(key)) {
        stack.add(key);
        const inner = this.expandNode(definitionSyntax.parse(specFunc.syntax), stack, depth + 1, unresolved);
        stack.delete(key);
        if (inner.kind === 'ok' && inner.values.length > 0) {
          const base = withParens.slice(0, -2);
          return {
            kind: 'ok',
            values: capValues(inner.values.slice(0, 4).map((arg) => `${base}(${arg})`), 4),
            supportsMath: inner.supportsMath,
          };
        }
      }
    }
    return { kind: 'unresolved', symbol: withParens };
  }

  expandNode(node: SyntaxNode, stack: Set<string>, depth = 0, unresolved: string[] = []): ExpansionOutcome {
    if (depth > MAX_EXPANSION_DEPTH) {
      return { kind: 'unresolved', symbol: `depth:${nodeLabel(node)}` };
    }

    switch (node.type) {
      case 'Keyword':
        return { kind: 'ok', values: [node.name], supportsMath: false };
      case 'Token':
        return { kind: 'ok', values: [node.value], supportsMath: false };
      case 'Comma':
        return { kind: 'ok', values: [','], supportsMath: false };
      case 'String':
        return { kind: 'ok', values: [node.value], supportsMath: false };
      case 'AtKeyword':
        return { kind: 'ok', values: [`@${node.name}`], supportsMath: false };
      case 'Boolean':
        return { kind: 'unresolved', symbol: 'boolean' };

      case 'Function':
        return this.expandFunctionCall(node.name, stack, depth, unresolved);

      case 'Type': {
        if (node.name.endsWith('()')) {
          return this.expandFunctionCall(node.name, stack, depth, unresolved);
        }
        const builtin = expandBuiltinType(node.name, node.opts);
        if (builtin) {
          return { kind: 'ok', values: builtin.values, supportsMath: Boolean(builtin.supportsMath) };
        }
        const specType = this.types.get(node.name);
        if (!specType?.syntax) {
          return { kind: 'unresolved', symbol: `<${node.name}>` };
        }
        const key = `type:${node.name}`;
        if (stack.has(key)) {
          return { kind: 'unresolved', symbol: `cycle:<${node.name}>` };
        }
        stack.add(key);
        const parsed = definitionSyntax.parse(specType.syntax);
        const inner = this.expandNode(parsed, stack, depth + 1, unresolved);
        stack.delete(key);
        return inner;
      }

      case 'Property': {
        const ref = this.properties.get(node.name);
        if (!ref?.syntax) return { kind: 'unresolved', symbol: `<'${node.name}'>` };
        const key = `prop:${node.name}`;
        if (stack.has(key)) return { kind: 'unresolved', symbol: `cycle:<'${node.name}'>` };
        stack.add(key);
        const parsed = definitionSyntax.parse(ref.syntax);
        const inner = this.expandNode(parsed, stack, depth + 1, unresolved);
        stack.delete(key);
        return inner;
      }

      case 'Multiplier': {
        const inner = this.expandNode(node.term, stack, depth, unresolved);
        if (inner.kind !== 'ok') return inner;
        if (node.min >= 2) {
          const sample = inner.values[0];
          const sep = node.comma ? ', ' : ' ';
          const repeated = Array.from({ length: Math.min(node.min, 3) }, () => sample).join(sep);
          return {
            kind: 'ok',
            values: capValues([repeated, ...inner.values.slice(1).map((v) => Array.from({ length: Math.min(node.min, 3) }, () => v).join(sep))]),
            supportsMath: inner.supportsMath,
          };
        }
        // min === 0 or 1: keep own values, and if repeatable add one double/triple form
        if (node.max === 0 || node.max > 1) {
          const sample = inner.values[0];
          const sep = node.comma ? ', ' : ' ';
          const extra = [`${sample}${sep}${sample}`];
          return { kind: 'ok', values: capValues([...inner.values, ...extra]), supportsMath: inner.supportsMath };
        }
        return inner;
      }

      case 'Group': {
        if (node.combinator === '|') {
          const allValues: string[] = [];
          let supportsMath = false;
          let lastUnresolved: string | undefined;
          for (const term of node.terms) {
            const sub = this.expandNode(term, stack, depth + (term.type === 'Group' ? 1 : 0), unresolved);
            if (sub.kind === 'ok') {
              allValues.push(...sub.values);
              if (sub.supportsMath) supportsMath = true;
            } else {
              lastUnresolved ??= sub.symbol;
              unresolved.push(sub.symbol);
            }
          }
          if (allValues.length === 0) {
            return { kind: 'unresolved', symbol: lastUnresolved ?? 'empty-group' };
          }
          return { kind: 'ok', values: capValues(allValues), supportsMath };
        }

        if (node.combinator === '||') {
          // Retain own values from every option round-robin up to cap, alongside bounded pairwise combinations.
          const termResults: string[][] = [];
          let supportsMath = false;
          let firstUnresolved: string | undefined;
          for (const term of node.terms) {
            const sub = this.expandNode(term, stack, depth + 1, unresolved);
            if (sub.kind === 'ok' && sub.values.length > 0) {
              termResults.push(sub.values);
              if (sub.supportsMath) supportsMath = true;
            } else if (sub.kind !== 'ok') {
              firstUnresolved ??= sub.symbol;
              unresolved.push(sub.symbol);
            }
          }
          if (termResults.length === 0) {
            return { kind: 'unresolved', symbol: firstUnresolved ?? 'empty-any-order' };
          }
          const combined: string[] = [];
          const maxOwn = Math.max(...termResults.map((list) => list.length));
          for (let idx = 0; idx < maxOwn && combined.length < MAX_VALUES_PER_ALTERNATIVE; idx++) {
            for (const list of termResults) {
              if (idx < list.length) combined.push(list[idx]);
            }
          }
          const pairs = buildPairs(termResults, MAX_COMBINATIONS_PER_PROPERTY);
          const reserved = combined.slice(0, Math.max(1, MAX_VALUES_PER_ALTERNATIVE - pairs.length));
          return { kind: 'ok', values: capValues([...reserved, ...pairs]), supportsMath };
        }

        // ' ' (juxtaposition) or '&&' (all required in any order)
        interface Slot {
          required: boolean;
          values: string[];
        }
        const slots: Slot[] = [];
        let supportsMath = false;

        for (const term of node.terms) {
          const isOptional = term.type === 'Multiplier' && term.min === 0;
          if (isSimpleLiteral(term)) {
            const sub = this.expandNode(term, stack, depth, unresolved);
            if (sub.kind !== 'ok') return sub;
            slots.push({ required: true, values: sub.values });
            continue;
          }
          const sub = this.expandNode(term, stack, depth + 1, unresolved);
          if (sub.kind !== 'ok' || sub.values.length === 0) {
            if (isOptional) {
              if (sub.kind === 'unresolved') unresolved.push(sub.symbol);
              continue;
            }
            return sub.kind === 'ok' ? { kind: 'unresolved', symbol: nodeLabel(term) } : sub;
          }
          if (sub.supportsMath) supportsMath = true;
          slots.push({ required: !isOptional, values: sub.values });
        }

        const requiredIndices = slots.map((s, idx) => (s.required ? idx : -1)).filter((idx) => idx >= 0);
        if (requiredIndices.length === 0) {
          const firstOpt = slots.find((s) => s.values.length > 0);
          if (!firstOpt) return { kind: 'unresolved', symbol: 'empty-juxtaposition' };
          return { kind: 'ok', values: capValues(firstOpt.values), supportsMath };
        }

        const base = requiredIndices.map((idx) => slots[idx].values[0]).join(' ');
        const variants = [base];
        // Vary the first multi-value required slot in place, then enable each optional slot at its original grammar position.
        for (const varyIdx of requiredIndices) {
          if (slots[varyIdx].values.length > 1) {
            for (const alt of slots[varyIdx].values.slice(1, 4)) {
              variants.push(requiredIndices.map((idx) => (idx === varyIdx ? alt : slots[idx].values[0])).join(' '));
            }
            break;
          }
        }
        let addedOpt = 0;
        for (let optIdx = 0; optIdx < slots.length && addedOpt < MAX_COMBINATIONS_PER_PROPERTY; optIdx++) {
          if (slots[optIdx].required) continue;
          const seq: string[] = [];
          for (let j = 0; j < slots.length; j++) {
            if (slots[j].required || j === optIdx) seq.push(slots[j].values[0]);
          }
          variants.push(seq.join(' '));
          addedOpt++;
        }
        return { kind: 'ok', values: capValues(variants), supportsMath };
      }
    }
  }
}

type ExpansionOutcome =
  | { kind: 'ok'; values: string[]; supportsMath: boolean }
  | { kind: 'unresolved'; symbol: string };

function buildPairs(termLists: readonly string[][], cap: number): string[] {
  const pairs: string[] = [];
  for (let i = 0; i < termLists.length && pairs.length < cap; i++) {
    for (let j = i + 1; j < termLists.length && pairs.length < cap; j++) {
      pairs.push(`${termLists[i][0]} ${termLists[j][0]}`);
    }
  }
  return pairs;
}

function makeAltId(raw: string, used: Set<string>): string {
  const cleaned = raw
    .replace(/^<'?([^'>]+)'?>$/, '$1')
    .replace(/[^a-zA-Z0-9_-]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .toLowerCase() || 'alt';
  let id = cleaned;
  let suffix = 2;
  while (used.has(id)) {
    id = `${cleaned}-${suffix++}`;
  }
  used.add(id);
  return id;
}

function mathExprsForUnit(unit: string, unitFraction = false): [string, string, string, string] {
  if (unit === '%') {
    return ['calc(20% + 10%)', 'min(30%, 50%)', 'max(10%, 25%)', 'clamp(10%, 25%, 60%)'];
  }
  if (/^(?:deg|rad|grad|turn)$/i.test(unit)) {
    return ['calc(30deg + 15deg)', 'min(45deg, 90deg)', 'max(15deg, 30deg)', 'clamp(15deg, 30deg, 60deg)'];
  }
  if (/^(?:s|ms)$/i.test(unit)) {
    return [`calc(1${unit} + 2${unit})`, `min(1${unit}, 2${unit})`, `max(1${unit}, 2${unit})`, `clamp(1${unit}, 2${unit}, 3${unit})`];
  }
  if (unit === '') {
    if (unitFraction) {
      return ['calc(0.2 + 0.3)', 'min(0.4, 0.8)', 'max(0.2, 0.5)', 'clamp(0.2, 0.5, 0.8)'];
    }
    return ['calc(1 + 2)', 'min(3, 5)', 'max(2, 3)', 'clamp(2, 3, 4)'];
  }
  return [`calc(8${unit} + 4${unit})`, `min(12${unit}, 24${unit})`, `max(8${unit}, 16${unit})`, `clamp(4${unit}, 12${unit}, 24${unit})`];
}

function buildGenericValues(alternatives: Alternative[], supportsMath: boolean, unitFraction: boolean): string[] {
  const wide = ['initial', 'inherit', 'unset', 'revert', 'revert-layer'];
  // Context templates bind `--compat-v` to the property's sample own value so `var(--compat-v)` exercises real substitution.
  const out = [...wide, 'var(--compat-v)'];
  if (supportsMath) {
    const candidates = dedupe(alternatives.flatMap((alt) => [alt.representative, ...alt.values]));
    const standaloneRe = /^[+-]?(?:\d+\.?\d*|\.\d+)([a-z%]*)$/i;
    const standalone = candidates.find((v) => !COLOR_HEX_RE.test(v.trim()) && standaloneRe.test(v.trim()));
    if (standalone) {
      const unit = standalone.trim().match(standaloneRe)?.[1] ?? '';
      out.push(...mathExprsForUnit(unit, unitFraction));
    } else {
      const embeddedRe = /(^|[\s(,])([+-]?(?:\d+\.?\d*|\.\d+)([a-z%]*))(?=$|[\s),/])/i;
      for (const candidate of candidates) {
        if (COLOR_HEX_RE.test(candidate.trim())) continue;
        const m = embeddedRe.exec(candidate);
        if (!m) continue;
        const prefixEnd = (m.index ?? 0) + m[1].length;
        const tokenEnd = prefixEnd + m[2].length;
        const unit = m[3] ?? '';
        for (const expr of mathExprsForUnit(unit, unitFraction)) {
          out.push(`${candidate.slice(0, prefixEnd)}${expr}${candidate.slice(tokenEnd)}`);
        }
        break;
      }
    }
  }
  return dedupe(out);
}

export async function expandCssProperties(): Promise<{
  spec: CssSpecData;
  properties: ExpandedProperty[];
  notGenerated: NotGeneratedItem[];
}> {
  const spec = await cssAll.listAll();
  const ctx = new GrammarContext(spec);
  const properties: ExpandedProperty[] = [];
  const notGenerated: NotGeneratedItem[] = [];

  for (const prop of [...spec.properties].sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0))) {
    if (!prop.syntax) {
      notGenerated.push({ kind: 'property', name: prop.name, reason: 'no syntax in @webref/css' });
      continue;
    }

    const root = definitionSyntax.parse(prop.syntax);
    const branches = root.type === 'Group' && root.combinator === '|' ? root.terms : [root];

    const usedIds = new Set<string>();
    const alternatives: Alternative[] = [];
    const unresolved: string[] = [];
    let supportsMath = false;

    for (const branch of branches) {
      const outcome = ctx.expandNode(branch, new Set([`prop:${prop.name}`]), 0, unresolved);
      if (outcome.kind !== 'ok' || outcome.values.length === 0) {
        if (outcome.kind === 'unresolved') unresolved.push(outcome.symbol);
        continue;
      }
      if (outcome.supportsMath) supportsMath = true;
      const values = capValues(outcome.values);
      const label = nodeLabel(branch);
      alternatives.push({
        id: makeAltId(label, usedIds),
        label,
        values,
        representative: values[0],
      });
    }

    // For top-level || or multi-term grammar branches, record a bounded 'combinations' alternative
    if (root.type === 'Group' && root.combinator === '||' && alternatives.length === 1) {
      // Already includes pairs from || handling above; split out if needed is automatic via representatives
    } else if (root.type === 'Group' && (root.combinator === ' ' || root.combinator === '&&') && alternatives.length === 1) {
      const vals = alternatives[0].values;
      if (vals.length > MAX_COMBINATIONS_PER_PROPERTY + 1) {
        alternatives[0] = {
          ...alternatives[0],
          values: [vals[0], ...vals.slice(1, 1 + MAX_COMBINATIONS_PER_PROPERTY)],
        };
      }
    }

    if (alternatives.length === 0) {
      notGenerated.push({
        kind: 'property',
        name: prop.name,
        reason: unresolved.length > 0 ? `unresolved grammar symbols: ${dedupe(unresolved).join(', ')}` : 'expanded to zero values',
      });
      continue;
    }

    if (unresolved.length > 0) {
      notGenerated.push({
        kind: 'property',
        name: prop.name,
        reason: `partially expanded; unresolved grammar symbols: ${dedupe(unresolved).join(', ')}`,
      });
    }

    // Generic CSS-wide + var() + math values (never for '--*' custom properties)
    const sampleOwn = alternatives[0].representative;
    const unitFraction = prop.name.includes('opacity') || prop.syntax.includes('opacity') || /\[0,\s*1\]/.test(prop.syntax);
    if (prop.name !== '--*') {
      const genericValues = buildGenericValues(alternatives, supportsMath && prop.name !== 'all', unitFraction);
      usedIds.add('generic');
      alternatives.push({
        id: 'generic',
        label: 'generic values',
        values: genericValues,
        representative: 'inherit',
        generic: true,
      });
    }

    properties.push({
      name: prop.name,
      syntax: prop.syntax,
      initial: prop.initial,
      inherited: prop.inherited,
      appliesTo: prop.appliesTo,
      legacyAliasOf: prop.legacyAliasOf,
      sampleValue: sampleOwn,
      alternatives,
      supportsMath,
    });
  }

  return { spec, properties, notGenerated };
}
