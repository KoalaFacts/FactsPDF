import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { pathToFileURL } from 'node:url';
import { Worker } from 'node:worker_threads';
import { hash, Store } from './store.ts';

function withStore(run: (store: Store, dir: string) => Promise<void> | void): Promise<void> | void {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-store-test-'));
  const store = new Store(dir);
  const cleanup = () => rmSync(dir, { recursive: true, force: true });
  try {
    const result = run(store, dir);
    if (result && typeof (result as Promise<void>).then === 'function') {
      return (result as Promise<void>).finally(cleanup);
    }
    cleanup();
  } catch (error) {
    cleanup();
    throw error;
  }
}

test('round trip stores and retrieves exact bytes', () =>
  withStore((store) => {
    const key = hash('round-trip');
    const payload = Buffer.from('hello pdf bytes\0\xff', 'latin1');
    store.put(key, payload);
    assert.deepEqual(store.get(key), payload);
  }));

test('unknown key returns undefined', () =>
  withStore((store) => {
    assert.equal(store.get(hash('missing')), undefined);
  }));

test('truncated file returns undefined', () =>
  withStore((store, dir) => {
    const key = hash('truncated');
    const payload = Buffer.from('0123456789abcdef0123456789abcdef');
    store.put(key, payload);
    const entryPath = join(dir, key.slice(0, 2), key);
    const existing = readFileSync(entryPath);

    writeFileSync(entryPath, existing.subarray(0, 10));
    assert.equal(store.get(key), undefined);

    writeFileSync(entryPath, existing.subarray(0, existing.length - 1));
    assert.equal(store.get(key), undefined);
  }));

test('corrupted content digest returns undefined', () =>
  withStore((store, dir) => {
    const key = hash('corrupt');
    store.put(key, Buffer.from('valid payload'));
    const entryPath = join(dir, key.slice(0, 2), key);
    const bytes = readFileSync(entryPath);
    bytes[bytes.length - 1] ^= 0xff;
    writeFileSync(entryPath, bytes);
    assert.equal(store.get(key), undefined);
  }));

test('two concurrent writers of one key leave one valid entry', () =>
  withStore(async (store, dir) => {
    const key = hash('concurrent');
    const first = Buffer.from('writer-one-payload-0001');
    const second = Buffer.from('writer-two-payload-0002');
    const storeUrl = pathToFileURL(join(import.meta.dirname, 'store.ts')).href;
    const spawnWriter = (payloadText: string) =>
      new Promise<void>((resolve, reject) => {
        const worker = new Worker(
          `import { workerData } from 'node:worker_threads';
           import { Store } from ${JSON.stringify(storeUrl)};
           const store = new Store(workerData.dir);
           const payload = Buffer.from(workerData.payloadText);
           for (let i = 0; i < 40; i++) store.put(workerData.key, payload);`,
          { eval: true, workerData: { dir, key, payloadText } },
        );
        worker.on('error', reject);
        worker.on('exit', (code) => (code === 0 ? resolve() : reject(new Error(`worker exited ${code}`))));
      });

    await Promise.all([spawnWriter('writer-one-payload-0001'), spawnWriter('writer-two-payload-0002')]);
    const got = store.get(key);
    assert.ok(got !== undefined);
    assert.ok(got.equals(first) || got.equals(second));
  }));

test('empty payloads round-trip and corrupted entries can be repaired by put', () =>
  withStore((store, dir) => {
    const key = hash('empty');
    store.put(key, Buffer.alloc(0));
    assert.deepEqual(store.get(key), Buffer.alloc(0));

    writeFileSync(join(dir, key.slice(0, 2), key), Buffer.from('corrupt'));
    assert.equal(store.get(key), undefined);

    const replacement = Buffer.from('repaired');
    store.put(key, replacement);
    assert.deepEqual(store.get(key), replacement);
  }));

test('length-prefixed hashing prevents concatenation ambiguity', () => {
  assert.notEqual(hash('ab', 'c'), hash('a', 'bc'));
  assert.notEqual(hash('', 'a'), hash('a'));
  assert.notEqual(hash(''), hash());
  assert.equal(hash('ab', 'c'), hash('ab', 'c'));
  assert.notEqual(hash(new Uint8Array([1, 2]), new Uint8Array([3])), hash(new Uint8Array([1]), new Uint8Array([2, 3])));
  assert.equal(hash(new Uint8Array([9, 1, 2, 9]).subarray(1, 3)), hash(new Uint8Array([1, 2])));
});
