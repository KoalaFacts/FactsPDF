// The fonts of the test environment for Chrome on Windows and macOS. Fontconfig supplies them on
// Linux; elsewhere nothing outside the page can, short of installing fonts on the machine, so every
// printed page gets them as @font-face rules and the browser's generic families point at them.
import type { Environment, Family } from './environment.ts';

export const FONT_PATH = '/__fonts/';

export interface PageFonts {
  css: string;
  /** The font file served at each URL path. */
  files: ReadonlyMap<string, string>;
  /** The Page.setFontFamilies parameter of the DevTools protocol. */
  families: Record<string, string>;
}

export function pageFonts(env: Environment, origin: string): PageFonts {
  const files = new Map<string, string>();
  const paths = new Map<string, string>();
  const rules: string[] = [];
  const add = (name: string, file: string, weight: number, style: string, stretch: string): void => {
    let path = paths.get(file);
    if (path === undefined) {
      path = `${FONT_PATH}${paths.size}.ttf`;
      paths.set(file, path);
      files.set(path, file);
    }
    rules.push(
      `@font-face{font-family:${JSON.stringify(name)};src:url(${origin}${path});font-weight:${weight};font-style:${style};font-stretch:${stretch}}`,
    );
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
    css: rules.join('\n'),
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
