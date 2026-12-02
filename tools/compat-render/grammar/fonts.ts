import { existsSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';

export interface PinnedScriptFont {
  script: string;
  packageName: string;
  packageVersion: string;
  fontFile: string;
  fontPath: string;
  sampleText: string;
  fontWeight: string;
  rtl?: boolean;
}

const NODE_MODULES = resolve(import.meta.dirname, '..', 'node_modules');

function readPackageVersion(pkg: string): string {
  const pkgJsonPath = join(NODE_MODULES, ...pkg.split('/'), 'package.json');
  const data = JSON.parse(readFileSync(pkgJsonPath, 'utf8')) as { version: string };
  return data.version;
}

function parseUnicodeRanges(header: string): [number, number][] {
  const out: [number, number][] = [];
  for (const part of header.split(',')) {
    const clean = part.trim().replace(/^U\+/i, '');
    if (!clean) continue;
    if (clean.includes('-')) {
      const [a, b] = clean.split('-');
      out.push([Number.parseInt(a, 16), Number.parseInt(b, 16)]);
    } else if (clean.includes('?')) {
      const low = Number.parseInt(clean.replaceAll('?', '0'), 16);
      const high = Number.parseInt(clean.replaceAll('?', 'f'), 16);
      out.push([low, high]);
    } else {
      const cp = Number.parseInt(clean, 16);
      out.push([cp, cp]);
    }
  }
  return out;
}

export function findSubsetFileForText(packageName: string, cssFile: string, text: string): { fileName: string; fullPath: string } {
  const pkgRoot = join(NODE_MODULES, ...packageName.split('/'));
  const css = readFileSync(join(pkgRoot, cssFile), 'utf8');
  const codePoints = [...text].map((ch) => ch.codePointAt(0)!);
  for (const block of css.split('@font-face').slice(1)) {
    const fileMatch = block.match(/url\(\.\/files\/([^)]+\.woff2)\)/);
    const rangeMatch = block.match(/unicode-range:\s*([^;]+)/);
    if (!fileMatch || !rangeMatch) continue;
    const ranges = parseUnicodeRanges(rangeMatch[1]);
    if (codePoints.every((cp) => ranges.some(([lo, hi]) => cp >= lo && cp <= hi))) {
      const fullPath = join(pkgRoot, 'files', fileMatch[1]);
      return { fileName: fileMatch[1], fullPath };
    }
  }
  throw new Error(`No single @font-face subset in ${packageName}/${cssFile} covers "${text}".`);
}

function staticFont(script: string, packageName: string, relFile: string, sampleText: string, rtl = false): PinnedScriptFont {
  const fontPath = join(NODE_MODULES, ...packageName.split('/'), 'files', relFile);
  if (!existsSync(fontPath)) {
    throw new Error(`Missing pinned script font file: ${fontPath}`);
  }
  return {
    script,
    packageName,
    packageVersion: readPackageVersion(packageName),
    fontFile: relFile,
    fontPath,
    sampleText,
    fontWeight: '400',
    ...(rtl ? { rtl: true } : {}),
  };
}

function variableSubsetFont(script: string, packageName: string, sampleText: string): PinnedScriptFont {
  const { fileName, fullPath } = findSubsetFileForText(packageName, 'wght.css', sampleText);
  return {
    script,
    packageName,
    packageVersion: readPackageVersion(packageName),
    fontFile: fileName,
    fontPath: fullPath,
    sampleText,
    // Variable Noto CJK defaults to weight 100 in fvar; Chromium and FactsPDF only match without FPDF1502 when requested at 100.
    fontWeight: '100',
  };
}

let cachedScriptFonts: PinnedScriptFont[] | undefined;

export function loadPinnedScriptFonts(): PinnedScriptFont[] {
  if (cachedScriptFonts) return cachedScriptFonts;
  cachedScriptFonts = [
    staticFont('latin', '@fontsource/noto-sans', 'noto-sans-latin-ext-400-normal.woff2', 'Tiếng Việt Ångström'),
    staticFont('greek', '@fontsource/noto-sans', 'noto-sans-greek-400-normal.woff2', 'Ελληνικά Αθήνα'),
    staticFont('cyrillic', '@fontsource/noto-sans', 'noto-sans-cyrillic-400-normal.woff2', 'Кириллица Привет'),
    staticFont('armenian', '@fontsource/noto-sans-armenian', 'noto-sans-armenian-armenian-400-normal.woff2', 'Հայերեն Բարև'),
    staticFont('hebrew', '@fontsource/noto-sans-hebrew', 'noto-sans-hebrew-hebrew-400-normal.woff2', 'עברית שלום', true),
    staticFont('arabic', '@fontsource/noto-sans-arabic', 'noto-sans-arabic-arabic-400-normal.woff2', 'العربية مرحبا', true),
    staticFont('devanagari', '@fontsource/noto-sans-devanagari', 'noto-sans-devanagari-devanagari-400-normal.woff2', 'देवनागरी नमस्ते'),
    staticFont('bengali', '@fontsource/noto-sans-bengali', 'noto-sans-bengali-bengali-400-normal.woff2', 'বাংলা নমস্কার'),
    staticFont('tamil', '@fontsource/noto-sans-tamil', 'noto-sans-tamil-tamil-400-normal.woff2', 'தமிழ் வணக்கம்'),
    staticFont('thai', '@fontsource/noto-sans-thai', 'noto-sans-thai-thai-400-normal.woff2', 'ไทย สวัสดี'),
    staticFont('lao', '@fontsource/noto-sans-lao', 'noto-sans-lao-lao-400-normal.woff2', 'ລາວ ສະບາຍດີ'),
    staticFont('myanmar', '@fontsource/noto-sans-myanmar', 'noto-sans-myanmar-myanmar-400-normal.woff2', 'မြန်မာ မင်္ဂလာ'),
    staticFont('georgian', '@fontsource/noto-sans-georgian', 'noto-sans-georgian-georgian-400-normal.woff2', 'ქართული გამარჯობა'),
    staticFont('ethiopic', '@fontsource/noto-sans-ethiopic', 'noto-sans-ethiopic-ethiopic-400-normal.woff2', 'አማርኛ ሰላም'),
    staticFont('khmer', '@fontsource/noto-sans-khmer', 'noto-sans-khmer-khmer-400-normal.woff2', 'ខ្មែរ សួស្តី'),
    variableSubsetFont('han', '@fontsource-variable/noto-sans-sc', '文天地'),
    variableSubsetFont('hiragana', '@fontsource-variable/noto-sans-jp', 'あいう'),
    variableSubsetFont('katakana', '@fontsource-variable/noto-sans-jp', 'アイウ'),
    variableSubsetFont('hangul', '@fontsource-variable/noto-sans-kr', '나라마'),
  ];
  return cachedScriptFonts;
}
