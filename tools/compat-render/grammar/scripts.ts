import type { Resource } from '../host.ts';
import { hash } from '../store.ts';
import { hashResourceList, type GeneratedCase } from './css-cases.ts';
import type { NotGeneratedItem } from './expand.ts';
import { loadPinnedScriptFonts } from './fonts.ts';

// Living Unicode scripts (ISO 15924 / Unicode Scripts table).
// Scripts with a pinned Noto font package produce rendered cases; remaining scripts are reported cleanly in notGenerated.
export const UNICODE_SCRIPTS: readonly string[] = [
  'adlam',
  'arabic',
  'armenian',
  'balinese',
  'batak',
  'bengali',
  'bopomofo',
  'buginese',
  'canadian_aboriginal',
  'chakma',
  'cham',
  'cherokee',
  'cyrillic',
  'deseret',
  'devanagari',
  'ethiopic',
  'georgian',
  'glagolitic',
  'greek',
  'gujarati',
  'gurmukhi',
  'han',
  'hangul',
  'hanifi_rohingya',
  'hebrew',
  'hiragana',
  'javanese',
  'kannada',
  'katakana',
  'kayah_li',
  'khmer',
  'lao',
  'latin',
  'lepcha',
  'limbu',
  'lisu',
  'malayalam',
  'mandaic',
  'meetei_mayek',
  'mongolian',
  'myanmar',
  'new_tai_lue',
  'nko',
  'ol_chiki',
  'oriya',
  'osage',
  'osmanya',
  'pahawh_hmong',
  'phags_pa',
  'rejang',
  'runic',
  'samaritan',
  'saurashtra',
  'shavian',
  'sinhala',
  'sundanese',
  'syloti_nagri',
  'syriac',
  'tagalog',
  'tai_le',
  'tai_tham',
  'tai_viet',
  'tamil',
  'telugu',
  'thaana',
  'thai',
  'tibetan',
  'tifinagh',
  'vai',
  'yi',
];

export function generateScriptCases(): {
  cases: GeneratedCase[];
  notGenerated: NotGeneratedItem[];
} {
  const pinnedByScript = new Map(loadPinnedScriptFonts().map((font) => [font.script, font]));
  const cases: GeneratedCase[] = [];
  const notGenerated: NotGeneratedItem[] = [];

  for (const script of [...UNICODE_SCRIPTS].sort()) {
    const pinned = pinnedByScript.get(script);
    if (!pinned) {
      notGenerated.push({
        kind: 'script',
        name: script,
        reason: 'no pinned Noto font package configured',
      });
      continue;
    }

    const fontName = 'script.woff2';
    const caseName = `script.${script}/sample`;
    const dirRule = pinned.rtl ? 'direction:rtl;' : '';
    const css = `@font-face{font-family:CompatScript;font-weight:${pinned.fontWeight};src:url("${fontName}");}p.target{font-family:CompatScript,serif;font-weight:${pinned.fontWeight};font-size:16pt;${dirRule}}`;
    const html = `<style>${css}</style><p class="target">${pinned.sampleText}</p>`;
    const control = `<style>${css}</style><p class="target"></p>`;
    const resources: Resource[] = [{ kind: 'font', name: fontName, path: pinned.fontPath }];

    cases.push({
      name: caseName,
      feature: `script.${script}`,
      area: 'script',
      kind: 'script',
      alternative: 'basic',
      context: 'writing-system',
      html,
      control,
      resources,
      hash: hash('grammar-script-v1', caseName, html, control, hashResourceList(resources)),
    });
  }

  return { cases, notGenerated };
}
