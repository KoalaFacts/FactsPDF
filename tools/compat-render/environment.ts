import { copyFileSync, existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { basename, dirname, join, resolve } from 'node:path';
import { hash } from './store.ts';

export type Platform = 'linux' | 'windows' | 'macos';

/** The platform whose Chrome this machine runs, which the engine is asked to match. */
export function hostPlatform(platform: NodeJS.Platform = process.platform): Platform {
  if (platform === 'win32') return 'windows';
  return platform === 'darwin' ? 'macos' : 'linux';
}

export interface Family {
  name: string;
  regular: string;
  bold: string;
  italic: string;
  boldItalic: string;
  extraFaces?: string[];
}

export interface Environment {
  families: Family[];
  generics: Record<string, string>;
  defaultFamily: string;
  aliases: Record<string, string>;
  fontsHash: string;
}

interface FontManifest {
  families: Family[];
  generics: Record<string, string>;
  defaultFamily: string;
  aliases: Record<string, string>;
}

const DEFAULT_MANIFEST = join(import.meta.dirname, 'fonts.json');
const DEFAULT_FONTS_DIR = join(import.meta.dirname, 'node_modules/dejavu-fonts-ttf/ttf');

export function loadEnvironment(
  options: { fontsDir?: string; manifestPath?: string; extraFamilies?: readonly Family[] } = {},
): Environment {
  const manifestPath = resolve(options.manifestPath ?? DEFAULT_MANIFEST);
  const fontsDir = resolve(options.fontsDir ?? DEFAULT_FONTS_DIR);
  const manifest = JSON.parse(readFileSync(manifestPath, 'utf8')) as FontManifest;

  const baseFamilies: Family[] = manifest.families.map((entry) => ({
    name: entry.name,
    regular: resolveFace(fontsDir, entry.regular),
    bold: resolveFace(fontsDir, entry.bold),
    italic: resolveFace(fontsDir, entry.italic),
    boldItalic: resolveFace(fontsDir, entry.boldItalic),
    ...(entry.extraFaces?.length
      ? { extraFaces: entry.extraFaces.map((face) => resolveFace(fontsDir, face)) }
      : {}),
  }));
  const extraFamilies: Family[] = (options.extraFamilies ?? []).map((entry) => ({
    name: entry.name,
    regular: resolve(entry.regular),
    bold: resolve(entry.bold),
    italic: resolve(entry.italic),
    boldItalic: resolve(entry.boldItalic),
    ...(entry.extraFaces?.length
      ? { extraFaces: entry.extraFaces.map((face) => resolve(face)) }
      : {}),
  }));
  const families: Family[] = [...baseFamilies, ...extraFamilies];

  const declared = new Set(families.map((f) => f.name));
  if (!declared.has(manifest.defaultFamily)) {
    throw new Error(`Default family '${manifest.defaultFamily}' is not declared in fonts.json.`);
  }
  for (const [generic, target] of Object.entries(manifest.generics)) {
    if (!declared.has(target)) {
      throw new Error(`Generic '${generic}' maps to undeclared family '${target}'.`);
    }
  }
  for (const [alias, target] of Object.entries(manifest.aliases)) {
    if (!declared.has(target)) {
      throw new Error(`Alias '${alias}' maps to undeclared family '${target}'.`);
    }
  }

  const hashParts: (string | Uint8Array)[] = ['env-v1', manifest.defaultFamily];
  for (const [generic, target] of Object.entries(manifest.generics).sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))) {
    hashParts.push('generic', generic, target);
  }
  for (const [alias, target] of Object.entries(manifest.aliases).sort(([a], [b]) => (a < b ? -1 : a > b ? 1 : 0))) {
    hashParts.push('alias', alias, target);
  }
  for (const family of [...families].sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0))) {
    hashParts.push('family', family.name);
    for (const facePath of [family.regular, family.bold, family.italic, family.boldItalic, ...(family.extraFaces ?? [])]) {
      if (!existsSync(facePath)) throw new Error(`Missing font face: ${facePath}`);
      hashParts.push(readFileSync(facePath));
    }
  }

  return {
    families,
    generics: { ...manifest.generics },
    defaultFamily: manifest.defaultFamily,
    aliases: { ...manifest.aliases },
    fontsHash: hash(...hashParts),
  };
}

export function writeHostEnvironment(filePath: string, env: Environment = loadEnvironment()): void {
  const byName = new Map(env.families.map((family) => [family.name, family]));
  const aliasFamilies: Family[] = Object.entries(env.aliases).map(([alias, target]) => {
    const base = byName.get(target);
    if (!base) throw new Error(`Alias '${alias}' targets unknown family '${target}'.`);
    return {
      name: alias,
      regular: base.regular,
      bold: base.bold,
      italic: base.italic,
      boldItalic: base.boldItalic,
      ...(base.extraFaces?.length ? { extraFaces: base.extraFaces } : {}),
    };
  });

  const payload = {
    families: [...env.families, ...aliasFamilies],
    generics: env.generics,
    defaultFamily: env.defaultFamily,
    platform: hostPlatform(),
  };
  mkdirSync(dirname(resolve(filePath)), { recursive: true });
  writeFileSync(filePath, `${JSON.stringify(payload, null, 2)}\n`, 'utf8');
}

export function writeFontConfig(
  filePath: string,
  env: Environment = loadEnvironment(),
  cacheDir: string = join(dirname(resolve(filePath)), 'fc-cache'),
): void {
  if (env.families.length === 0) throw new Error('Environment must declare at least one font family.');
  const fontDir = dirname(env.families[0].regular);
  const extraFaces: string[] = [];
  for (const family of env.families) {
    for (const face of [family.regular, family.bold, family.italic, family.boldItalic, ...(family.extraFaces ?? [])]) {
      if (dirname(face) !== fontDir) {
        extraFaces.push(face);
      }
    }
  }

  const fontDirs = [fontDir];
  if (extraFaces.length > 0) {
    const extraDir = join(dirname(resolve(filePath)), 'extra-fonts');
    mkdirSync(extraDir, { recursive: true });
    const copiedBySource = new Map<string, string>();
    const usedNames = new Set<string>();
    for (const face of extraFaces) {
      if (copiedBySource.has(face)) continue;
      let fileName = basename(face);
      let idx = 1;
      while (usedNames.has(fileName.toLowerCase())) {
        fileName = `${idx++}-${basename(face)}`;
      }
      usedNames.add(fileName.toLowerCase());
      const dest = join(extraDir, fileName);
      copyFileSync(face, dest);
      copiedBySource.set(face, dest);
    }
    fontDirs.push(extraDir);
  }

  const lines: string[] = [
    '<?xml version="1.0"?>',
    '<!DOCTYPE fontconfig SYSTEM "urn:fontconfig:fonts.dtd">',
    '<fontconfig>',
    ...fontDirs.map((dir) => `  <dir>${escapeXml(dir)}</dir>`),
    `  <cachedir>${escapeXml(resolve(cacheDir))}</cachedir>`,
  ];

  const mappings: [string, string][] = [...Object.entries(env.generics), ...Object.entries(env.aliases)];
  for (const [pattern, target] of mappings) {
    lines.push(
      '  <match target="pattern">',
      `    <test qual="any" name="family" compare="eq"><string>${escapeXml(pattern)}</string></test>`,
      `    <edit name="family" mode="assign" binding="same"><string>${escapeXml(target)}</string></edit>`,
      '  </match>',
    );
  }

  lines.push('  <match target="pattern">');
  for (const family of env.families) {
    lines.push(
      `    <test qual="all" name="family" compare="not_eq"><string>${escapeXml(family.name)}</string></test>`,
    );
  }
  lines.push(
    `    <edit name="family" mode="assign" binding="same"><string>${escapeXml(env.defaultFamily)}</string></edit>`,
    '  </match>',
    '  <match target="font">',
    '    <edit name="hinting" mode="assign"><bool>false</bool></edit>',
    '    <edit name="autohint" mode="assign"><bool>false</bool></edit>',
    '    <edit name="hintstyle" mode="assign"><const>hintnone</const></edit>',
    '  </match>',
    '</fontconfig>',
    '',
  );

  mkdirSync(dirname(resolve(filePath)), { recursive: true });
  writeFileSync(filePath, lines.join('\n'), 'utf8');
}

function resolveFace(fontsDir: string, entry: string): string {
  return resolve(fontsDir, entry);
}

function escapeXml(value: string): string {
  return value
    .replaceAll('&', '&amp;')
    .replaceAll('<', '&lt;')
    .replaceAll('>', '&gt;')
    .replaceAll('"', '&quot;')
    .replaceAll("'", '&apos;');
}
