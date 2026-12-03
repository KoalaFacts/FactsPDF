import assert from 'node:assert/strict';
import { mkdtempSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { HostPool, selectHostResources } from './host.ts';

const fakeHost = join(import.meta.dirname, 'testing/fake-host.ts');

function newPool(options: { size?: number; timeoutMs?: number; pidFile?: string } = {}): HostPool {
  const command = ['node', fakeHost, ...(options.pidFile ? [options.pidFile] : [])];
  return new HostPool({
    command,
    size: options.size ?? 1,
    timeoutMs: options.timeoutMs ?? 15_000,
  });
}

function isAlive(pid: number): boolean {
  try {
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
}

test('a case that kills its host is a crash and later cases still run', async () => {
  const pool = newPool({ size: 1 });
  try {
    const results = await Promise.all(
      ['pdf', 'die', 'pdf'].map((html, i) => pool.render({ id: `${i}`, html, resources: [] })),
    );
    assert.deepEqual(
      results.map((r) => r.kind),
      ['pdf', 'crash', 'pdf'],
    );
  } finally {
    await pool.close();
  }
});

test('a case that hangs is a timeout and later cases still run', async () => {
  const pool = newPool({ size: 1, timeoutMs: 6_000 });
  try {
    const results = await Promise.all(
      ['hang', 'pdf'].map((html, i) => pool.render({ id: `${i}`, html, resources: [] })),
    );
    assert.deepEqual(
      results.map((r) => r.kind),
      ['timeout', 'pdf'],
    );
  } finally {
    await pool.close();
  }
});

test("a line that is not an answer makes the case a crash, never another case's page", async () => {
  const pool = newPool({ size: 1 });
  try {
    const first = await pool.render({ id: 'a', html: 'noise', resources: [] });
    assert.equal(first.kind, 'crash');
    const second = await pool.render({ id: 'b', html: 'pdf', resources: [] });
    assert.equal(second.kind, 'pdf');
  } finally {
    await pool.close();
  }
});

test('a refusal carries its code', async () => {
  const pool = newPool({ size: 1 });
  try {
    const result = await pool.render({ id: 'r1', html: 'refuse', resources: [] });
    assert.deepEqual(result, { kind: 'refused', code: 'FPDF1202', message: 'unsupported' });
  } finally {
    await pool.close();
  }
});

test('close ends every process', async () => {
  const dir = mkdtempSync(join(tmpdir(), 'factspdf-host-test-'));
  const pidFile = join(dir, 'pids.txt');
  const pool = newPool({ size: 2, pidFile });
  try {
    const results = await Promise.all([
      pool.render({ id: '1', html: 'pdf', resources: [] }),
      pool.render({ id: '2', html: 'pdf', resources: [] }),
    ]);
    assert.deepEqual(
      results.map((r) => r.kind),
      ['pdf', 'pdf'],
    );
    await pool.close();
    const pids = readFileSync(pidFile, 'utf8')
      .trim()
      .split(/\r?\n/)
      .filter(Boolean)
      .map(Number);
    assert.equal(pids.length, 2);
    for (const pid of pids) assert.equal(isAlive(pid), false);
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
});

test('partial trailing stdout retires the worker without blaming the next case', async () => {
  const pool = newPool({ size: 1 });
  try {
    const first = await pool.render({ id: 't1', html: 'trailing', resources: [] });
    assert.equal(first.kind, 'pdf');
    const second = await pool.render({ id: 't2', html: 'pdf', resources: [] });
    assert.equal(second.kind, 'pdf');
  } finally {
    await pool.close();
  }
});

test('delayed partial stdout while idle retires the worker before the next case', async () => {
  const pool = newPool({ size: 1 });
  try {
    const first = await pool.render({ id: 'd1', html: 'delayed-trailing', resources: [] });
    assert.equal(first.kind, 'pdf');
    await new Promise((resolve) => setTimeout(resolve, 150));
    const second = await pool.render({ id: 'd2', html: 'pdf', resources: [] });
    assert.equal(second.kind, 'pdf');
  } finally {
    await pool.close();
  }
});

test('wrong response id is a crash and recovers for later cases', async () => {
  const pool = newPool({ size: 1 });
  try {
    const first = await pool.render({ id: 'w1', html: 'wrong-id', resources: [] });
    assert.equal(first.kind, 'crash');
    const second = await pool.render({ id: 'w2', html: 'pdf', resources: [] });
    assert.equal(second.kind, 'pdf');
  } finally {
    await pool.close();
  }
});

test('multi-chunk stdout answers assemble cleanly and serialization errors do not poison workers', async () => {
  const pool = newPool({ size: 1 });
  try {
    const chunked = await pool.render({ id: 'c1', html: 'chunked', resources: [] });
    assert.equal(chunked.kind, 'pdf');
    assert.equal(chunked.pdf.toString('utf8'), 'c1'.repeat(4096));

    const circular: { self?: unknown } = {};
    circular.self = circular;
    await assert.rejects(() => pool.render({ id: 'bad', html: circular as unknown as string, resources: [] }));

    const next = await pool.render({ id: 'ok', html: 'pdf', resources: [] });
    assert.equal(next.kind, 'pdf');
  } finally {
    await pool.close();
  }
});

test('a pool of size 2 finishes healthy work concurrently while another worker hangs', async () => {
  const pool = newPool({ size: 2, timeoutMs: 6_000 });
  try {
    const [hung, fast] = await Promise.all([
      pool.render({ id: 'h', html: 'hang', resources: [] }),
      pool.render({ id: 'f', html: 'pdf', resources: [] }),
    ]);
    assert.equal(hung.kind, 'timeout');
    assert.equal(fast.kind, 'pdf');
  } finally {
    await pool.close();
  }
});

test('selectHostResources omits colliding names across distinct files while keeping unique bindings and deduplicating', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-select-res-'));
  try {
    const a1 = join(root, 'a1.css');
    const a2 = join(root, 'a2.css');
    const b = join(root, 'b.css');
    const img = join(root, 'a.css');
    const asset = join(root, 'bg.png');

    const selected = selectHostResources([
      { kind: 'asset', name: 'bg.png', path: asset, url: '/css/test/bg.png' },
      { kind: 'stylesheet', name: 'a.css', path: a1, url: '/css/test/a.css' },
      { kind: 'stylesheet', name: 'a.css', path: a2, url: '/css/test/support/a.css' },
      { kind: 'stylesheet', name: 'support/b.css', path: b, url: '/css/test/support/b.css' },
      { kind: 'stylesheet', name: 'support/b.css', path: b, url: '/css/test/support/b.css' },
      { kind: 'image', name: 'a.css', path: img, url: '/css/test/img/a.css' },
    ]);

    assert.deepEqual(selected, [
      { kind: 'stylesheet', name: 'support/b.css', path: b },
      { kind: 'image', name: 'a.css', path: img },
    ]);
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});
