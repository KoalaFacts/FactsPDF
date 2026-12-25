import assert from 'node:assert/strict';
import { basename } from 'node:path';
import { test } from 'node:test';
import { hostPlatform, loadEnvironment } from './environment.ts';
import { embeddedFonts, pageFonts, postScriptName } from './page-fonts.ts';

test('every family and alias gets its faces, and each file is served once', () => {
  const env = loadEnvironment();
  const fonts = pageFonts(env, 'http://host');
  const css = fonts.rules.map((rule) => rule.css).join('\n');
  const names = fonts.rules.map((rule) => rule.family);
  for (const name of [...env.families.map((family) => family.name), ...Object.keys(env.aliases)]) {
    assert.ok(names.filter((other) => other === name).length >= 4, name);
  }
  assert.equal(new Set(fonts.files.values()).size, fonts.files.size);
  for (const [, url] of css.matchAll(/url\(http:\/\/host([^)]+)\)/g)) assert.ok(fonts.files.has(url), url);
  const condensed = [...fonts.files].find(([, file]) => basename(file) === 'DejaVuSansCondensed-BoldOblique.ttf')!;
  assert.match(css, new RegExp(`${condensed[0]}\\);font-weight:700;font-style:italic;font-stretch:semi-condensed`));
  assert.equal(fonts.families.standard, env.defaultFamily);
  assert.equal(fonts.families.fixed, env.generics.monospace);
});

test('fonts are read from font files and from the PDFs that embed them', () => {
  const env = loadEnvironment();
  assert.equal(postScriptName(env.families[0].boldItalic), 'DejaVuSans-BoldOblique');
  assert.equal(postScriptName(import.meta.filename), undefined);
  assert.ok(pageFonts(env, '').names.has('DejaVuSerifCondensed'));
  const pdf = Buffer.from('/FontName /AAAAAA+ArialMT\n/FontName /DejaVuSerif/Flags 4 /FontName /BAAAAA+ArialMT', 'latin1');
  assert.deepEqual(embeddedFonts(pdf), ['ArialMT', 'DejaVuSerif']);
});

test('the engine matches the platform the browser runs on', () => {
  assert.deepEqual((['win32', 'darwin', 'linux'] as const).map(hostPlatform), ['windows', 'macos', 'linux']);
});
