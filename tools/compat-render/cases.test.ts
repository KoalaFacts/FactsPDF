import assert from 'node:assert/strict';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { documentOf, inShard, PAGE_STYLE, readCases } from './cases.ts';

function withFolder(run: (folder: string) => void): void {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-cases-test-'));
  try {
    run(dir);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

test('names are sorted and unique across files', () =>
  withFolder((dir) => {
    writeFileSync(join(dir, 'z.json'), JSON.stringify({ 'z.row': { b: '<p>2</p>', a: '<p>1</p>' } }));
    writeFileSync(join(dir, 'a.json'), JSON.stringify({ 'a.row': { c: '<p>3</p>' } }));
    writeFileSync(join(dir, 'known-gaps.json'), JSON.stringify({ 'z.row/a': { outcome: 'differs', reason: 'ignored' } }));
    const cases = readCases(dir);
    assert.deepEqual(
      cases.map((c) => c.name),
      ['a.row/c', 'z.row/a', 'z.row/b'],
    );
  }));

test('a duplicate case name throws', () =>
  withFolder((dir) => {
    writeFileSync(join(dir, 'a.json'), JSON.stringify({ 'css.x': { one: '<p>1</p>' } }));
    writeFileSync(join(dir, 'b.json'), JSON.stringify({ 'css.x': { one: '<p>2</p>' } }));
    assert.throws(() => readCases(dir), /Duplicate case css\.x\/one/);
  }));

test('inShard covers every case once across shards and stays stable when cases are added', () => {
  const names = Array.from({ length: 40 }, (_, i) => `css.prop/case-${i}`);
  const baseline = new Map<string, number>();
  for (const name of names) {
    const matched = [1, 2, 3].filter((shard) => inShard(name, shard, 3));
    assert.equal(matched.length, 1);
    baseline.set(name, matched[0]);
  }
  const extended = [...names, 'css.added/new-case'];
  for (const name of names) {
    const shard = [1, 2, 3].find((s) => inShard(name, s, 3));
    assert.equal(shard, baseline.get(name));
  }
  assert.equal([1, 2, 3].filter((s) => inShard(extended[extended.length - 1], s, 3)).length, 1);
});

test('case hash changes with html, control, and each resource byte', () =>
  withFolder((dir) => {
    const imgPath = join(dir, 'box.png');
    writeFileSync(imgPath, Buffer.from([1, 2, 3, 4]));
    const write = (entry: unknown) => {
      writeFileSync(join(dir, 'css.json'), JSON.stringify({ 'css.r': { c: entry } }));
      return readCases(dir)[0].hash;
    };

    const h1 = write({ html: '<p>a</p>', control: '<p>ctrl</p>', resources: [{ kind: 'image', name: 'box.png', path: imgPath }] });
    const h2 = write({ html: '<p>b</p>', control: '<p>ctrl</p>', resources: [{ kind: 'image', name: 'box.png', path: imgPath }] });
    const h3 = write({ html: '<p>a</p>', control: '<p>ctrl2</p>', resources: [{ kind: 'image', name: 'box.png', path: imgPath }] });
    const h4 = write({ html: '<p>a</p>', control: '<p>ctrl</p>', resources: [{ kind: 'image', name: 'alt.png', path: imgPath }] });
    assert.notEqual(h1, h2);
    assert.notEqual(h1, h3);
    assert.notEqual(h1, h4);

    writeFileSync(imgPath, Buffer.from([1, 2, 3, 5]));
    const h5 = write({ html: '<p>a</p>', control: '<p>ctrl</p>', resources: [{ kind: 'image', name: 'box.png', path: imgPath }] });
    assert.notEqual(h1, h5);
  }));

test('string and object cases parse into Case records', () =>
  withFolder((dir) => {
    writeFileSync(
      join(dir, 'css.json'),
      JSON.stringify({
        'css.gap': {
          plain: '<div>1</div>',
          controlled: { html: '<div style="gap:4px">1</div>', control: '<div>1</div>' },
        },
      }),
    );
    const cases = readCases(dir);
    assert.equal(cases.length, 2);
    assert.equal(cases[0].name, 'css.gap/controlled');
    assert.equal(cases[0].control, '<div>1</div>');
    assert.deepEqual(cases[0].resources, []);
    assert.equal(cases[1].name, 'css.gap/plain');
    assert.equal(cases[1].control, undefined);
  }));

test('documentOf wraps body with page style and injects no font rules', () => {
  const doc = documentOf('<p>hi</p>');
  assert.ok(doc.includes(PAGE_STYLE));
  assert.doesNotMatch(doc, /font-family|@font-face/);
});

test('inShard rejects invalid shard parameters and resource kind affects hash', () =>
  withFolder((dir) => {
    assert.throws(() => inShard('a/b', 0, 2), RangeError);
    assert.throws(() => inShard('a/b', 3, 2), RangeError);
    assert.throws(() => inShard('a/b', 1, 0), RangeError);

    writeFileSync(join(dir, 'asset.dat'), 'same-bytes');
    writeFileSync(
      join(dir, 'a.json'),
      JSON.stringify({
        'css.r': {
          img: { html: '<p>x</p>', resources: [{ kind: 'image', name: 'asset.dat', path: 'asset.dat' }] },
          sheet: { html: '<p>x</p>', resources: [{ kind: 'stylesheet', name: 'asset.dat', path: 'asset.dat' }] },
        },
      }),
    );
    const cases = readCases(dir);
    assert.equal(cases[0].resources[0].path, join(dir, 'asset.dat'));
    assert.notEqual(cases[0].hash, cases[1].hash);
  }));
