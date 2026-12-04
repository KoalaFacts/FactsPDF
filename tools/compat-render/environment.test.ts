import assert from 'node:assert/strict';
import { copyFileSync, cpSync, existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { test } from 'node:test';
import { loadEnvironment, writeFontConfig, writeHostEnvironment } from './environment.ts';

test('every declared font face file exists on disk', () => {
  const env = loadEnvironment();
  assert.ok(env.families.length >= 3);
  for (const family of env.families) {
    for (const face of [family.regular, family.bold, family.italic, family.boldItalic, ...(family.extraFaces ?? [])]) {
      assert.ok(existsSync(face), `missing font face: ${face}`);
    }
  }
});

test('fontconfig names only the pinned folder and no system folder', () => {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-env-fc-'));
  try {
    const env = loadEnvironment();
    const fcPath = join(dir, 'fonts.conf');
    const cacheDir = join(dir, 'fc-cache');
    writeFontConfig(fcPath, env, cacheDir);
    const xml = readFileSync(fcPath, 'utf8');

    const pinnedDir = resolve(dirname(env.families[0].regular));
    const dirMatches = [...xml.matchAll(/<dir>([^<]+)<\/dir>/g)].map((m) => resolve(m[1]));
    assert.deepEqual(dirMatches, [pinnedDir]);
    assert.doesNotMatch(xml, /<include\b/);
    assert.doesNotMatch(xml, /\/usr\/share\/fonts|\/etc\/fonts|\/Library\/Fonts|Windows[\\/]+Fonts/i);
    assert.ok(xml.includes(`<cachedir>${resolve(cacheDir)}</cachedir>`));
    for (const alias of Object.keys(env.aliases)) assert.ok(xml.includes(alias));
    for (const generic of Object.keys(env.generics)) assert.ok(xml.includes(generic));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('every alias and generic names a declared family and host environment fits face budget', () => {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-env-host-'));
  try {
    const env = loadEnvironment();
    const declared = new Set(env.families.map((f) => f.name));
    assert.ok(declared.has(env.defaultFamily));
    for (const [alias, target] of Object.entries(env.aliases)) {
      assert.ok(declared.has(target), `alias ${alias} targets undeclared family ${target}`);
    }
    for (const [generic, target] of Object.entries(env.generics)) {
      assert.ok(declared.has(target), `generic ${generic} targets undeclared family ${target}`);
    }

    const hostEnvPath = join(dir, 'host-env.json');
    writeHostEnvironment(hostEnvPath, env);
    const hostEnv = JSON.parse(readFileSync(hostEnvPath, 'utf8')) as {
      families: { name: string; extraFaces?: string[] }[];
      generics: Record<string, string>;
      defaultFamily: string;
    };
    const totalFaces = hostEnv.families.reduce((sum, f) => sum + 4 + (f.extraFaces?.length ?? 0), 0);
    assert.ok(totalFaces <= 64, `host faces (${totalFaces}) must not exceed MaxFontFaces (64)`);
    assert.equal(hostEnv.defaultFamily, env.defaultFamily);

    const byHostName = new Map(hostEnv.families.map((f) => [f.name, f]));
    assert.deepEqual(byHostName.get('Times New Roman')?.extraFaces, byHostName.get('DejaVu Serif')?.extraFaces);
    assert.deepEqual(byHostName.get('Arial')?.extraFaces, byHostName.get('DejaVu Sans')?.extraFaces);
    assert.deepEqual(byHostName.get('Helvetica')?.extraFaces, byHostName.get('DejaVu Sans')?.extraFaces);

    const ahemHostEnvPath = join(dir, 'ahem-host-env.json');
    const ahemEnv = loadEnvironment({
      extraFamilies: [
        {
          name: 'Ahem',
          regular: env.families[0].regular,
          bold: env.families[0].regular,
          italic: env.families[0].regular,
          boldItalic: env.families[0].regular,
        },
      ],
    });
    writeHostEnvironment(ahemHostEnvPath, ahemEnv);
    const ahemHost = JSON.parse(readFileSync(ahemHostEnvPath, 'utf8')) as {
      families: { name: string; extraFaces?: string[] }[];
    };
    const ahemTotal = ahemHost.families.reduce((sum, f) => sum + 4 + (f.extraFaces?.length ?? 0), 0);
    assert.ok(ahemTotal <= 64, `WPT host faces (${ahemTotal}) must not exceed MaxFontFaces (64)`);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('fontsHash changes when any face byte changes', () => {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-env-hash-'));
  try {
    const baseEnv = loadEnvironment();
    const fontsCopy = join(dir, 'ttf');
    cpSync(dirname(baseEnv.families[0].regular), fontsCopy, { recursive: true });

    const copiedEnv = loadEnvironment({ fontsDir: fontsCopy });
    assert.equal(copiedEnv.fontsHash, baseEnv.fontsHash);

    const sampleFace = copiedEnv.families[0].regular;
    const bytes = readFileSync(sampleFace);
    bytes[bytes.length - 1] ^= 0xff;
    writeFileSync(sampleFace, bytes);

    const mutatedEnv = loadEnvironment({ fontsDir: fontsCopy });
    assert.notEqual(mutatedEnv.fontsHash, copiedEnv.fontsHash);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('extraFamilies changes fontsHash and isolates declared faces from sibling fonts', () => {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-env-extra-'));
  try {
    const baseEnv = loadEnvironment();
    const extraSourceDir = join(dir, 'wpt-fonts');
    mkdirSync(extraSourceDir, { recursive: true });
    const ahemCopy = join(extraSourceDir, 'Ahem.ttf');
    const unrelatedSibling = join(extraSourceDir, 'Unrelated.ttf');
    copyFileSync(baseEnv.families[0].regular, ahemCopy);
    copyFileSync(baseEnv.families[0].bold, unrelatedSibling);

    const extraEnv = loadEnvironment({
      extraFamilies: [
        {
          name: 'Ahem',
          regular: ahemCopy,
          bold: ahemCopy,
          italic: ahemCopy,
          boldItalic: ahemCopy,
        },
      ],
    });
    assert.notEqual(extraEnv.fontsHash, baseEnv.fontsHash);
    assert.equal(extraEnv.families.length, baseEnv.families.length + 1);

    const fcPath = join(dir, 'fc', 'fonts.conf');
    writeFontConfig(fcPath, extraEnv, join(dir, 'fc', 'fc-cache'));
    const xml = readFileSync(fcPath, 'utf8');
    const dirMatches = [...xml.matchAll(/<dir>([^<]+)<\/dir>/g)].map((m) => resolve(m[1]));

    assert.equal(dirMatches.length, 2);
    assert.equal(dirMatches[0], resolve(dirname(baseEnv.families[0].regular)));
    assert.equal(dirMatches[1], resolve(join(dirname(fcPath), 'extra-fonts')));
    assert.ok(!dirMatches.includes(resolve(extraSourceDir)));
    assert.ok(existsSync(join(dirMatches[1], 'Ahem.ttf')));
    assert.ok(!existsSync(join(dirMatches[1], 'Unrelated.ttf')));
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});
