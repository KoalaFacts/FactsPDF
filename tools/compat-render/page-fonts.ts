// The fonts of the test environment for Chrome on Windows and macOS, where no Fontconfig supplies them.
// Every document gets the families and their aliases as @font-face rules. Chrome resolves the generic
// families to installed fonts only, so install-fonts.ts puts the same files on the machine, and a
// comparison fails when a printed page holds any other font.
import { readFileSync } from 'node:fs';
import type { Environment, Family } from './environment.ts';

export const FONT_PATH = '/__fonts/';

export interface FontRule {
  family: string;
  css: string;
}

export interface PageFonts {
  rules: readonly FontRule[];
  /** The PostScript names of the supplied fonts. */
  names: ReadonlySet<string>;
  /** The font file served at each URL path. */
  files: ReadonlyMap<string, string>;
  /** The Page.setFontFamilies parameter of the DevTools protocol. */
  families: Record<string, string>;
}

export function pageFonts(env: Environment, origin: string): PageFonts {
  const files = new Map<string, string>();
  const paths = new Map<string, string>();
  const rules: FontRule[] = [];
  const add = (name: string, file: string, weight: number, style: string, stretch: string): void => {
    let path = paths.get(file);
    if (path === undefined) {
      path = `${FONT_PATH}${paths.size}.ttf`;
      paths.set(file, path);
      files.set(path, file);
    }
    rules.push({
      family: name,
      css: `@font-face{font-family:${JSON.stringify(name)};src:url(${origin}${path});font-weight:${weight};font-style:${style};font-stretch:${stretch}}`,
    });
  };
  const addFamily = (name: string, family: Family): void => {
    add(name, family.regular, 400, 'normal', 'normal');
    add(name, family.bold, 700, 'normal', 'normal');
    add(name, family.italic, 400, 'italic', 'normal');
    add(name, family.boldItalic, 700, 'italic', 'normal');
    for (const face of family.extraFaces ?? []) {
      if (!/Condensed/.test(face)) throw new Error(`Extra face without known descriptors: ${face}`);
      add(name, face, /Bold/.test(face) ? 700 : 400, /Oblique|Italic/.test(face) ? 'italic' : 'normal', 'semi-condensed');
    }
  };
  const byName = new Map(env.families.map((family) => [family.name, family]));
  for (const family of env.families) addFamily(family.name, family);
  for (const [alias, target] of Object.entries(env.aliases)) addFamily(alias, byName.get(target)!);
  return {
    rules,
    names: new Set([...files.values()].map(postScriptName)),
    files,
    families: {
      standard: env.defaultFamily,
      serif: env.generics.serif ?? env.defaultFamily,
      sansSerif: env.generics['sans-serif'] ?? env.defaultFamily,
      fixed: env.generics.monospace ?? env.defaultFamily,
      cursive: env.generics.cursive ?? env.defaultFamily,
      fantasy: env.generics.fantasy ?? env.defaultFamily,
      math: env.generics.math ?? env.defaultFamily,
    },
  };
}

/** The PostScript name (name ID 6) of a plain TrueType or OpenType file. */
export function postScriptName(file: string): string {
  const data = readFileSync(file);
  if (data.readUInt32BE(0) !== 0x00010000 && data.toString('latin1', 0, 4) !== 'OTTO') {
    throw new Error(`Cannot read the font name of ${file}: not a plain TrueType or OpenType file.`);
  }
  for (let table = 12; table < 12 + data.readUInt16BE(4) * 16; table += 16) {
    if (data.toString('latin1', table, table + 4) !== 'name') continue;
    const names = data.readUInt32BE(table + 8);
    const strings = names + data.readUInt16BE(names + 4);
    for (let record = names + 6; record < names + 6 + data.readUInt16BE(names + 2) * 12; record += 12) {
      if (data.readUInt16BE(record + 6) !== 6) continue;
      const at = strings + data.readUInt16BE(record + 10);
      // PostScript names are ASCII, so dropping the zero bytes decodes UTF-16 and Mac Roman alike.
      return data.toString('latin1', at, at + data.readUInt16BE(record + 8)).replaceAll('\0', '');
    }
  }
  throw new Error(`No PostScript name in ${file}.`);
}

/** The PostScript names of the fonts a PDF printed by Chrome embeds. */
export function embeddedFonts(pdf: Buffer): string[] {
  const names = [...pdf.toString('latin1').matchAll(/\/FontName\s*\/(?:[A-Z]{6}\+)?([^\s/<>[\]()]+)/g)].map((match) => match[1]);
  return [...new Set(names)].sort();
}
