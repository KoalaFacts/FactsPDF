import { resolve } from 'node:path';
import type { Resource } from '../host.ts';
import { hash } from '../store.ts';
import { hashResourceList, type GeneratedCase } from './css-cases.ts';
import type { CssSpecData, NotGeneratedItem } from './expand.ts';

const COMPAT_SHEET_PATH = resolve(import.meta.dirname, 'assets/compat-sheet.css');
const COMPAT_SHEET_RESOURCE: Resource = {
  kind: 'stylesheet',
  name: 'compat-sheet.css',
  path: COMPAT_SHEET_PATH,
};

function sanitize(value: string): string {
  return value.replace(/[^a-zA-Z0-9._-]+/g, '-').replace(/^-+|-+$/g, '').toLowerCase() || 'rule';
}

interface AtRuleSpec {
  css: string;
  body: string;
  controlCss?: string;
  resources?: Resource[];
}

const MARGIN_BOX_RULES = new Set([
  '@top-left-corner',
  '@top-left',
  '@top-center',
  '@top-right',
  '@top-right-corner',
  '@bottom-left-corner',
  '@bottom-left',
  '@bottom-center',
  '@bottom-right',
  '@bottom-right-corner',
  '@left-top',
  '@left-middle',
  '@left-bottom',
  '@right-top',
  '@right-middle',
  '@right-bottom',
]);

function atRuleTemplate(name: string): AtRuleSpec | { reason: string } {
  if (MARGIN_BOX_RULES.has(name)) {
    return {
      css: `@page { size: 300pt 400pt; margin: 40pt; ${name} { content: "H"; color: #b02040; } }`,
      body: `<p class="target">Body line</p>`,
      controlCss: `@page { size: 300pt 400pt; margin: 40pt; }`,
    };
  }

  switch (name) {
    case '@page':
      return {
        css: `@page { margin: 60pt; }`,
        body: `<div style="background:#dde8f8;padding:6pt">Page area box</div>`,
      };
    case '@media':
      return {
        css: `@media all { .target { color: #b02040; background: #dde8f8; } }`,
        body: `<p class="target">Media rule text</p>`,
      };
    case '@supports':
      return {
        css: `@supports (display: block) { .target { color: #b02040; background: #dde8f8; } }`,
        body: `<p class="target">Supports rule text</p>`,
      };
    case '@import':
      return {
        css: `@import "compat-sheet.css";`,
        body: `<p class="target">Imported style text</p>`,
        resources: [COMPAT_SHEET_RESOURCE],
      };
    case '@layer':
      return {
        css: `@layer base { .target { color: #b02040; background: #dde8f8; } }`,
        body: `<p class="target">Layer text</p>`,
      };
    case '@container':
      return {
        css: `.wrap { container-type: inline-size; width: 200pt; } @container (min-width: 100pt) { .target { color: #b02040; background: #dde8f8; } }`,
        body: `<div class="wrap"><p class="target">Container text</p></div>`,
        controlCss: `.wrap { container-type: inline-size; width: 200pt; }`,
      };
    case '@scope':
      return {
        css: `@scope (.wrap) { .target { color: #b02040; background: #dde8f8; } }`,
        body: `<div class="wrap"><p class="target">Scoped text</p></div>`,
      };
    case '@namespace':
      return {
        css: `@namespace xhtml "http://www.w3.org/1999/xhtml"; xhtml|p.target { color: #b02040; background: #dde8f8; }`,
        body: `<p class="target">Namespace text</p>`,
        controlCss: ``,
      };
    case '@font-face':
      return {
        css: `@font-face { font-family: "LocalMissing"; src: local("DejaVu Sans"); } .target { font-family: "LocalMissing", serif; color: #b02040; }`,
        body: `<p class="target">Font face rule</p>`,
        controlCss: `.target { color: #b02040; }`,
      };
    case '@counter-style':
      return {
        css: `@counter-style star-list { system: cyclic; symbols: "*"; suffix: " "; } ul.target { list-style: star-list; }`,
        body: `<ul class="target"><li>One</li><li>Two</li></ul>`,
      };
    case '@keyframes':
    case '@-webkit-keyframes':
      return {
        css: `${name} slide-in { from { opacity: 0.25; } to { opacity: 1; } } .target { animation: slide-in 1s linear; background: #b02040; color: #fff; }`,
        body: `<div class="target">Animated box</div>`,
        controlCss: `.target { background: #b02040; color: #fff; }`,
      };
    case '@property':
      return {
        css: `@property --compat-color { syntax: "<color>"; inherits: false; initial-value: #b02040; } .target { color: var(--compat-color); }`,
        body: `<p class="target">Custom property</p>`,
        controlCss: ``,
      };
    case '@charset':
      return {
        css: `@charset "utf-8"; .target { color: #b02040; }`,
        body: `<p class="target">Charset rule</p>`,
        controlCss: `.target { color: #b02040; }`,
      };
    case '@starting-style':
      return {
        css: `.target { color: #b02040; } @starting-style { .target { opacity: 0.3; } }`,
        body: `<p class="target">Starting style</p>`,
        controlCss: `.target { color: #b02040; }`,
      };
    default:
      return {
        css: `${name} compat-name { } .target { color: #b02040; }`,
        body: `<p class="target">At-rule ${name}</p>`,
        controlCss: `.target { color: #b02040; }`,
      };
  }
}

export function generateAtRuleCases(spec: CssSpecData): {
  cases: GeneratedCase[];
  notGenerated: NotGeneratedItem[];
} {
  const cases: GeneratedCase[] = [];
  const notGenerated: NotGeneratedItem[] = [];
  const seen = new Set<string>();

  for (const rule of [...spec.atrules].sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0))) {
    const tpl = atRuleTemplate(rule.name);
    if ('reason' in tpl) {
      notGenerated.push({ kind: 'atrule', name: rule.name, reason: tpl.reason });
      continue;
    }

    const bare = sanitize(rule.name.replace(/^@/, ''));
    let caseName = `atrule.${bare}/basic`;
    let n = 2;
    while (seen.has(caseName)) {
      caseName = `atrule.${bare}/basic-${n++}`;
    }
    seen.add(caseName);

    const resources = tpl.resources ?? [];
    const html = `<style>${tpl.css}</style>${tpl.body}`;
    const control = `${tpl.controlCss ? `<style>${tpl.controlCss}</style>` : ''}${tpl.body}`;
    cases.push({
      name: caseName,
      feature: `atrule.${rule.name}`,
      area: 'atrule',
      kind: 'atrule',
      alternative: 'basic',
      context: 'block',
      html,
      control,
      resources,
      hash: hash('grammar-atrule-v1', caseName, html, control, hashResourceList(resources)),
    });
  }

  return { cases, notGenerated };
}
