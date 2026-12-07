import { hash } from '../store.ts';
import { SAMPLE_IMAGE_RESOURCE } from './contexts.ts';
import { hashResourceList, type GeneratedCase } from './css-cases.ts';
import type { CssSpecData, NotGeneratedItem } from './expand.ts';

interface FunctionSample {
  prop: string;
  value: string;
  base?: string;
  usesImage?: boolean;
}

const FUNCTION_SAMPLES: Record<string, FunctionSample> = {
  'abs()': { prop: 'width', value: 'abs(-80px)' },
  'acos()': { prop: 'transform', value: 'rotate(acos(0.5))' },
  'asin()': { prop: 'transform', value: 'rotate(asin(0.5))' },
  'atan()': { prop: 'transform', value: 'rotate(atan(1))' },
  'atan2()': { prop: 'transform', value: 'rotate(atan2(1, 1))' },
  'attr()': { prop: 'content', value: 'attr(data-compat)' },
  'blur()': { prop: 'filter', value: 'blur(2px)' },
  'brightness()': { prop: 'filter', value: 'brightness(1.5)' },
  'calc()': { prop: 'width', value: 'calc(60pt + 40pt)' },
  'calc-size()': { prop: 'width', value: 'calc-size(auto, size + 20px)' },
  'circle()': { prop: 'clip-path', value: 'circle(40%)' },
  'clamp()': { prop: 'width', value: 'clamp(40pt, 80pt, 120pt)' },
  'color()': { prop: 'color', value: 'color(srgb 0.8 0.1 0.2)' },
  'color-mix()': { prop: 'color', value: 'color-mix(in srgb, #c02040 50%, #2040c0)' },
  'conic-gradient()': { prop: 'background-image', value: 'conic-gradient(#c02040, #2040c0)' },
  'contrast()': { prop: 'filter', value: 'contrast(1.5)' },
  'cos()': { prop: 'opacity', value: 'cos(60deg)' },
  'counter()': { prop: 'content', value: 'counter(item)' },
  'counters()': { prop: 'content', value: 'counters(item, ".")' },
  'device-cmyk()': { prop: 'color', value: 'device-cmyk(0 0.8 0.6 0.1)' },
  'drop-shadow()': { prop: 'filter', value: 'drop-shadow(2px 2px 0 #444)' },
  'ellipse()': { prop: 'clip-path', value: 'ellipse(40% 30%)' },
  'env()': { prop: 'width', value: 'env(safe-area-inset-top, 80pt)' },
  'exp()': { prop: 'opacity', value: 'exp(-1)' },
  'filter()': { prop: 'background-image', value: 'filter(url("sample.png"), blur(2px))', usesImage: true },
  'fit-content()': { prop: 'width', value: 'fit-content(100pt)' },
  'grayscale()': { prop: 'filter', value: 'grayscale(100%)' },
  'hsl()': { prop: 'color', value: 'hsl(210, 70%, 45%)' },
  'hsla()': { prop: 'color', value: 'hsla(210, 70%, 45%, 0.6)' },
  'hue-rotate()': { prop: 'filter', value: 'hue-rotate(90deg)' },
  'hwb()': { prop: 'color', value: 'hwb(210 10% 20%)' },
  'hypot()': { prop: 'width', value: 'hypot(30px, 40px)' },
  'image-set()': { prop: 'background-image', value: 'image-set(url("sample.png") 1x)', usesImage: true },
  '-webkit-image-set()': { prop: 'background-image', value: '-webkit-image-set(url("sample.png") 1x)', usesImage: true },
  'inset()': { prop: 'clip-path', value: 'inset(6pt)' },
  'invert()': { prop: 'filter', value: 'invert(100%)' },
  'lab()': { prop: 'color', value: 'lab(50% 30 -20)' },
  'lch()': { prop: 'color', value: 'lch(50% 40 210)' },
  'light-dark()': { prop: 'color', value: 'light-dark(#b02040, #e08090)' },
  'linear-gradient()': { prop: 'background-image', value: 'linear-gradient(#c02040, #2040c0)' },
  'log()': { prop: 'opacity', value: 'log(2)' },
  'matrix()': { prop: 'transform', value: 'matrix(1, 0, 0, 1, 12, 8)' },
  'matrix3d()': { prop: 'transform', value: 'matrix3d(1,0,0,0, 0,1,0,0, 0,0,1,0, 10,6,0,1)' },
  'max()': { prop: 'width', value: 'max(40pt, 90pt)' },
  'min()': { prop: 'width', value: 'min(90pt, 160pt)' },
  'minmax()': { prop: 'grid-template-columns', value: 'minmax(50pt, 100pt) 50pt' },
  'mod()': { prop: 'width', value: 'mod(130px, 80px)' },
  'oklab()': { prop: 'color', value: 'oklab(0.6 0.1 -0.1)' },
  'oklch()': { prop: 'color', value: 'oklch(0.6 0.15 210)' },
  'opacity()': { prop: 'filter', value: 'opacity(50%)' },
  'palette-mix()': { prop: 'font-palette', value: 'palette-mix(in lch, light, dark)' },
  'path()': { prop: 'clip-path', value: 'path("M 0 0 L 80 0 L 40 40 Z")' },
  'perspective()': { prop: 'transform', value: 'perspective(200pt) rotateY(20deg)' },
  'polygon()': { prop: 'clip-path', value: 'polygon(0 0, 100% 0, 50% 100%)' },
  'pow()': { prop: 'opacity', value: 'pow(0.5, 2)' },
  'radial-gradient()': { prop: 'background-image', value: 'radial-gradient(#c02040, #2040c0)' },
  'rem()': { prop: 'width', value: 'rem(130px, 80px)' },
  'repeat()': { prop: 'grid-template-columns', value: 'repeat(2, 50pt)' },
  'repeating-conic-gradient()': { prop: 'background-image', value: 'repeating-conic-gradient(#c02040 0 15deg, #2040c0 15deg 30deg)' },
  'repeating-linear-gradient()': { prop: 'background-image', value: 'repeating-linear-gradient(#c02040 0 8pt, #2040c0 8pt 16pt)' },
  'repeating-radial-gradient()': { prop: 'background-image', value: 'repeating-radial-gradient(#c02040 0 8pt, #2040c0 8pt 16pt)' },
  'rgb()': { prop: 'color', value: 'rgb(192, 32, 64)' },
  'rgba()': { prop: 'color', value: 'rgba(192, 32, 64, 0.5)' },
  'rotate()': { prop: 'transform', value: 'rotate(15deg)' },
  'rotate3d()': { prop: 'transform', value: 'rotate3d(0, 0, 1, 15deg)' },
  'rotateX()': { prop: 'transform', value: 'rotateX(25deg)' },
  'rotateY()': { prop: 'transform', value: 'rotateY(25deg)' },
  'rotateZ()': { prop: 'transform', value: 'rotateZ(15deg)' },
  'round()': { prop: 'width', value: 'round(to-zero, 95px, 20px)' },
  'saturate()': { prop: 'filter', value: 'saturate(2)' },
  'scale()': { prop: 'transform', value: 'scale(1.2)' },
  'scale3d()': { prop: 'transform', value: 'scale3d(1.2, 0.8, 1)' },
  'scaleX()': { prop: 'transform', value: 'scaleX(1.2)' },
  'scaleY()': { prop: 'transform', value: 'scaleY(0.8)' },
  'scaleZ()': {
    prop: 'transform',
    value: 'perspective(160pt) scaleZ(2) translateZ(30px)',
    base: 'transform:perspective(160pt) translateZ(30px);',
  },
  'sepia()': { prop: 'filter', value: 'sepia(100%)' },
  'shape()': { prop: 'clip-path', value: 'shape(from 0px 0px, line to 80px 0px, line to 40px 40px, close)' },
  'sign()': { prop: 'opacity', value: 'sign(0)' },
  'sin()': { prop: 'opacity', value: 'sin(45deg)' },
  'skew()': { prop: 'transform', value: 'skew(10deg, 5deg)' },
  'skewX()': { prop: 'transform', value: 'skewX(12deg)' },
  'skewY()': { prop: 'transform', value: 'skewY(12deg)' },
  'sqrt()': { prop: 'width', value: 'calc(sqrt(16) * 20px)' },
  'symbols()': { prop: 'list-style-type', value: 'symbols(cyclic "*")' },
  'tan()': { prop: 'opacity', value: 'tan(30deg)' },
  'translate()': { prop: 'transform', value: 'translate(16px, 8px)' },
  'translate3d()': { prop: 'transform', value: 'translate3d(16px, 8px, 0)' },
  'translateX()': { prop: 'transform', value: 'translateX(16px)' },
  'translateY()': { prop: 'transform', value: 'translateY(8px)' },
  'translateZ()': { prop: 'transform', value: 'perspective(160pt) translateZ(40px)' },
  'url()': { prop: 'background-image', value: 'url("sample.png")', usesImage: true },
  'var()': { prop: 'color', value: 'var(--compat-c)' },
  'xywh()': { prop: 'clip-path', value: 'xywh(6pt 6pt 80pt 30pt)' },
};

const NOT_GENERATED_REASONS: Record<string, string> = {
  'cubic-bezier()': 'requires active CSS transition over time (not exercisable in static print)',
  'steps()': 'requires active CSS transition over time (not exercisable in static print)',
};

function sanitize(name: string): string {
  return name.replace(/[^a-zA-Z0-9_-]+/g, '-').replace(/^-+|-+$/g, '').toLowerCase() || 'fn';
}

export function generateFunctionCases(spec: CssSpecData): {
  cases: GeneratedCase[];
  notGenerated: NotGeneratedItem[];
} {
  const cases: GeneratedCase[] = [];
  const notGenerated: NotGeneratedItem[] = [];
  const seen = new Set<string>();

  for (const fn of [...spec.functions].sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0))) {
    const sample = FUNCTION_SAMPLES[fn.name];
    if (!sample) {
      notGenerated.push({
        kind: 'function',
        name: fn.name,
        reason: NOT_GENERATED_REASONS[fn.name] ?? 'no mapped CSS host declaration for function',
      });
      continue;
    }

    const key = sanitize(fn.name);
    let caseName = `function.${key}/basic`;
    let n = 2;
    while (seen.has(caseName)) caseName = `function.${key}/basic-${n++}`;
    seen.add(caseName);

    const isPseudoContent = sample.prop === 'content';
    const isGrid = sample.prop === 'grid-template-columns';
    const isList = sample.prop === 'list-style-type';
    const isTransform = sample.prop === 'transform';
    const extraBase = sample.base ? sample.base : '';
    const baseStyle = isGrid
      ? `display:grid;width:160pt;border:1pt solid #444;${extraBase}`
      : isTransform
        ? `width:120pt;height:48pt;padding:6pt;margin:48pt;border:1pt solid #444;background:#e8eef8;counter-reset:item 1;${extraBase}`
        : `width:120pt;height:48pt;padding:6pt;border:1pt solid #444;background:#e8eef8;counter-reset:item 1;${extraBase}`;
    const rule = isPseudoContent
      ? `.target::before{${sample.prop}:${sample.value};color:#b02040}`
      : `.target{${sample.prop}:${sample.value}}`;
    const body = isList
      ? '<ul class="target"><li>One</li><li>Two</li></ul>'
      : isGrid
        ? '<div class="target"><div>A</div><div>B</div></div>'
        : '<div class="target" data-compat="Data text">Function sample</div>';
    const resources = sample.usesImage ? [SAMPLE_IMAGE_RESOURCE] : [];

    const html = `<style>:root{--compat-c:#b02040}.target{${baseStyle}}${rule}</style>${body}`;
    const control = `<style>:root{--compat-c:#b02040}.target{${baseStyle}}</style>${body}`;

    cases.push({
      name: caseName,
      feature: `function.${fn.name}`,
      area: 'function',
      kind: 'function',
      alternative: 'basic',
      context: 'block',
      cssSupportsTest: `${sample.prop}: ${sample.value}`,
      html,
      control,
      resources,
      hash: hash('grammar-fn-v1', caseName, html, control, hashResourceList(resources)),
    });
  }

  return { cases, notGenerated };
}
