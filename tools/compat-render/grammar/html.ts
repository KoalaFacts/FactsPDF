import { createRequire } from 'node:module';
import { hash } from '../store.ts';
import { SAMPLE_IMAGE_RESOURCE } from './contexts.ts';
import { hashResourceList, type GeneratedCase } from './css-cases.ts';

const require = createRequire(import.meta.url);
const elemAll = require('@webref/elements') as {
  listAll(): Promise<{ html?: { elements: { name: string; href: string }[] } }>;
};
const attrMod = require('html-element-attributes') as {
  htmlElementAttributes: Record<string, string[]>;
};

const VOID_ELEMENTS = new Set([
  'area',
  'base',
  'br',
  'col',
  'embed',
  'hr',
  'img',
  'input',
  'link',
  'meta',
  'source',
  'track',
  'wbr',
]);

const HARNESS_WRAPPER_ELEMENTS = new Set(['html', 'head', 'body']);

function renderElementMarkup(tag: string): { html: string; control: string; usesImage: boolean } {
  const build = (name: string, useSampleImg: boolean): string => {
    const inner = VOID_ELEMENTS.has(tag)
      ? name === 'img' && useSampleImg
        ? `<${name} src="sample.png" alt="sample">`
        : name === 'input'
          ? `<${name} type="text" value="abc">`
          : name === 'hr'
            ? `<${name}>`
            : `<${name}>`
      : name === 'progress'
        ? `<${name} value="0.6">Sample ${tag}</${name}>`
        : `<${name}>Sample ${tag}</${name}>`;

    switch (tag) {
      case 'title':
        return `${inner}<p>Title container</p>`;
      case 'caption':
      case 'colgroup':
        return `<table>${inner}<tr><td>Cell</td></tr></table>`;
      case 'col':
        return `<table><colgroup>${inner}</colgroup><tr><td>Cell</td></tr></table>`;
      case 'thead':
      case 'tbody':
      case 'tfoot':
        return `<table><${name}><tr><td>Cell</td></tr></${name}></table>`;
      case 'tr':
        return `<table><${name}><td>Cell</td></${name}></table>`;
      case 'td':
      case 'th':
        return `<table><tr>${inner}</tr></table>`;
      case 'li':
        return `<ul>${inner}</ul>`;
      case 'dt':
      case 'dd':
        return `<dl>${inner}</dl>`;
      case 'summary':
        return `<details>${inner}<p>Body</p></details>`;
      case 'option':
      case 'optgroup':
        return `<select><${name}>Opt</${name}></select>`;
      case 'figcaption':
        return `<figure>${inner}</figure>`;
      case 'area':
        return `<map name="m">${inner}</map><p>After area</p>`;
      case 'param':
      case 'source':
      case 'track':
        return `<p>Lead</p>${inner}<p>Tail</p>`;
      default:
        return `<p>Before</p>${inner}<p>After</p>`;
    }
  };

  return {
    html: build(tag, tag === 'img'),
    control: build('x-unknown', false),
    usesImage: tag === 'img',
  };
}

function attributeValueFor(tag: string, attr: string): string {
  switch (attr) {
    case 'dir':
      return 'dir="rtl"';
    case 'lang':
      return 'lang="tr"';
    case 'hidden':
      return 'hidden';
    case 'disabled':
      return 'disabled';
    case 'readonly':
      return 'readonly';
    case 'checked':
      return 'checked';
    case 'open':
      return 'open';
    case 'reversed':
      return 'reversed';
    case 'multiple':
      return 'multiple';
    case 'selected':
      return 'selected';
    case 'colspan':
      return 'colspan="2"';
    case 'rowspan':
      return 'rowspan="2"';
    case 'start':
      return 'start="5"';
    case 'value':
      return tag === 'li' ? 'value="7"' : 'value="sample"';
    case 'style':
      return 'style="color:#b02040;background:#dde8f8"';
    case 'title':
      return 'title="compat-title"';
    case 'alt':
      return 'alt="compat-alt"';
    case 'href':
      return 'href="https://example.invalid"';
    case 'src':
      return tag === 'img' ? 'src="sample.png"' : 'src="compat.bin"';
    case 'width':
      return 'width="96"';
    case 'height':
      return 'height="48"';
    case 'type':
      return tag === 'input' ? 'type="checkbox"' : 'type="a"';
    case 'placeholder':
      return 'placeholder="hint"';
    case 'rows':
      return 'rows="3"';
    case 'cols':
      return 'cols="18"';
    case 'size':
      return 'size="8"';
    case 'min':
      return 'min="0"';
    case 'max':
      return 'max="100"';
    case 'align':
      return 'align="right"';
    case 'bgcolor':
      return 'bgcolor="#dde8f8"';
    case 'border':
      return 'border="2"';
    case 'cellpadding':
      return 'cellpadding="8"';
    case 'cellspacing':
      return 'cellspacing="6"';
    case 'valign':
      return 'valign="bottom"';
    default:
      return `${attr}="compat"`;
  }
}

function renderAttributeMarkup(hostTag: string, attr: string): { html: string; control: string; usesImage: boolean } {
  const attrDecl = attributeValueFor(hostTag, attr);
  const tag = hostTag === '*' ? 'div' : hostTag;
  const usesImage = tag === 'img' || (attr === 'src' && tag === 'img');

  const wrap = (withAttr: boolean): string => {
    const attrPart = withAttr ? ` ${attrDecl}` : '';
    const baseImg = tag === 'img' && attr !== 'src' ? ' src="sample.png" alt="img"' : '';
    if (tag === 'td' || tag === 'th') {
      return `<table><tr><${tag}${attrPart}>Cell 1</${tag}><td>Cell 2</td></tr><tr><td>Row 2</td><td>End</td></tr></table>`;
    }
    if (tag === 'tr') return `<table><${tag}${attrPart}><td>A</td><td>B</td></${tag}></table>`;
    if (tag === 'thead' || tag === 'tbody' || tag === 'tfoot') {
      return `<table><${tag}${attrPart}><tr><td>A</td><td>B</td></tr></${tag}></table>`;
    }
    if (tag === 'col') return `<table><colgroup><${tag}${attrPart}><col></colgroup><tr><td>A</td><td>B</td></tr></table>`;
    if (tag === 'colgroup') return `<table><${tag}${attrPart}><col><col></${tag}><tr><td>A</td><td>B</td></tr></table>`;
    if (tag === 'table') return `<${tag}${attrPart}><tr><td>A</td><td>B</td></tr></table>`;
    if (tag === 'li') return `<ol><${tag}${attrPart}>Item 1</${tag}><li>Item 2</li></ol>`;
    if (tag === 'ol' || tag === 'ul') return `<${tag}${attrPart}><li>One</li><li>Two</li></${tag}>`;
    if (tag === 'option') {
      return `<select><option value="first">First</option><option value="second"${attrPart}>Second</option></select>`;
    }
    if (tag === 'optgroup') return `<select><${tag}${attrPart}><option>First</option></${tag}></select>`;
    if (tag === 'select') return `<${tag}${attrPart}><option>First</option><option>Second</option></${tag}>`;
    if (tag === 'details') return `<${tag}${attrPart}><summary>Summary</summary><p>Details body</p></${tag}>`;
    if (tag === 'summary') return `<details open><${tag}${attrPart}>Summary</${tag}><p>Details body</p></details>`;
    if (tag === 'legend') return `<fieldset><${tag}${attrPart}>Legend</${tag}><p>Body</p></fieldset>`;
    if (VOID_ELEMENTS.has(tag)) {
      if (tag === 'input' && attr !== 'type') {
        const inputType = attr === 'checked' ? 'checkbox' : 'text';
        return `<${tag} type="${inputType}"${attrPart}>`;
      }
      return `<${tag}${baseImg}${attrPart}>`;
    }
    if (attr === 'lang') {
      return `<${tag} style="text-transform:uppercase"${attrPart}>istanbul</${tag}>`;
    }
    return `<${tag}${attrPart}>Attribute sample text</${tag}>`;
  };

  return {
    html: wrap(true),
    control: wrap(false),
    usesImage,
  };
}

export async function generateHtmlAndAttributeCases(): Promise<{
  elementCases: GeneratedCase[];
  attributeCases: GeneratedCase[];
  notGenerated: { kind: 'element'; name: string; reason: string }[];
  elementCount: number;
  attributeCount: number;
}> {
  const elemData = await elemAll.listAll();
  const elements = [...(elemData.html?.elements ?? [])].sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));

  const elementCases: GeneratedCase[] = [];
  const notGenerated: { kind: 'element'; name: string; reason: string }[] = [];
  const seenElem = new Set<string>();
  for (const el of elements) {
    if (HARNESS_WRAPPER_ELEMENTS.has(el.name)) {
      notGenerated.push({
        kind: 'element',
        name: el.name,
        reason: 'document structure element provided by harness wrapper',
      });
      continue;
    }
    let caseName = `html.${el.name}/basic`;
    if (seenElem.has(caseName)) continue;
    seenElem.add(caseName);

    const rendered = renderElementMarkup(el.name);
    const resources = rendered.usesImage ? [SAMPLE_IMAGE_RESOURCE] : [];
    elementCases.push({
      name: caseName,
      feature: `html.${el.name}`,
      area: 'html',
      kind: 'element',
      alternative: 'basic',
      context: 'document',
      html: rendered.html,
      control: rendered.control,
      resources,
      hash: hash('grammar-html-v1', caseName, rendered.html, rendered.control, hashResourceList(resources)),
    });
  }

  // Test every unique attribute from html-element-attributes:
  // global attributes (`*`) tested once on `div`; each element-specific attribute tested once on its first declared host element.
  const map = attrMod.htmlElementAttributes;
  const hostByAttr = new Map<string, string>();
  for (const attr of [...(map['*'] ?? [])].sort()) {
    hostByAttr.set(attr, '*');
  }
  for (const tag of Object.keys(map).sort()) {
    if (tag === '*') continue;
    for (const attr of [...map[tag]].sort()) {
      if (!hostByAttr.has(attr)) hostByAttr.set(attr, tag);
    }
  }

  const attributeCases: GeneratedCase[] = [];
  for (const [attr, hostTag] of [...hostByAttr.entries()].sort((a, b) => (a[0] < b[0] ? -1 : a[0] > b[0] ? 1 : 0))) {
    const caseName = `attr.${attr}/${hostTag === '*' ? 'global' : hostTag}`;
    const rendered = renderAttributeMarkup(hostTag, attr);
    const resources = rendered.usesImage ? [SAMPLE_IMAGE_RESOURCE] : [];
    attributeCases.push({
      name: caseName,
      feature: `attr.${attr}`,
      area: 'attr',
      kind: 'attribute',
      alternative: 'basic',
      context: hostTag === '*' ? 'global' : hostTag,
      html: rendered.html,
      control: rendered.control,
      resources,
      hash: hash('grammar-attr-v1', caseName, rendered.html, rendered.control, hashResourceList(resources)),
    });
  }

  return {
    elementCases,
    attributeCases,
    notGenerated,
    elementCount: elements.length,
    attributeCount: attributeCases.length,
  };
}
