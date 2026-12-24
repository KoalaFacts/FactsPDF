import assert from 'node:assert/strict';
import { basename } from 'node:path';
import { test } from 'node:test';
import { hostPlatform, loadEnvironment } from './environment.ts';
import { pageFonts } from './page-fonts.ts';

test('every family and alias gets its faces, and each file is served once', () => {
  const env = loadEnvironment();
  const fonts = pageFonts(env, 'http://host');
  const names = [...fonts.css.matchAll(/font-family:"([^"]+)"/g)].map((match) => match[1]);
  for (const name of [...env.families.map((family) => family.name), ...Object.keys(env.aliases)]) {
    assert.ok(names.filter((other) => other === name).length >= 4, name);
  }
  assert.equal(new Set(fonts.files.values()).size, fonts.files.size);
  for (const [, url] of fonts.css.matchAll(/url\(http:\/\/host([^)]+)\)/g)) assert.ok(fonts.files.has(url), url);
  const condensed = [...fonts.files].find(([, file]) => basename(file) === 'DejaVuSansCondensed-BoldOblique.ttf')!;
  assert.match(fonts.css, new RegExp(`${condensed[0]}\\);font-weight:700;font-style:italic;font-stretch:semi-condensed`));
  assert.equal(fonts.families.standard, env.defaultFamily);
  assert.equal(fonts.families.fixed, env.generics.monospace);
});

test('the engine matches the platform the browser runs on', () => {
  assert.deepEqual((['win32', 'darwin', 'linux'] as const).map(hostPlatform), ['windows', 'macos', 'linux']);
});
