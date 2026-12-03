import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { test } from 'node:test';
import { fetchWpt } from './fetch.ts';

function git(cwd: string, args: readonly string[]): string {
  return execFileSync('git', ['-C', cwd, ...args], {
    encoding: 'utf8',
    stdio: ['ignore', 'pipe', 'pipe'],
  }).trim();
}

test('fetchWpt rejects non-empty unrelated directories, files, and unrelated git repos without modifying them', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-fetch-guard-'));
  try {
    const nonEmpty = join(root, 'non-empty');
    mkdirSync(nonEmpty, { recursive: true });
    writeFileSync(join(nonEmpty, 'keep.txt'), 'important', 'utf8');
    assert.throws(() => fetchWpt(nonEmpty, { repo: join(root, 'missing-repo'), commit: '0'.repeat(40) }), /non-empty directory/);
    assert.equal(readFileSync(join(nonEmpty, 'keep.txt'), 'utf8'), 'important');

    const regularFile = join(root, 'regular-file');
    writeFileSync(regularFile, 'file-content', 'utf8');
    assert.throws(() => fetchWpt(regularFile, { repo: join(root, 'missing-repo'), commit: '0'.repeat(40) }), /non-directory/);
    assert.equal(readFileSync(regularFile, 'utf8'), 'file-content');

    const otherRepo = join(root, 'other-repo');
    mkdirSync(otherRepo, { recursive: true });
    git(otherRepo, ['init']);
    git(otherRepo, ['remote', 'add', 'origin', 'https://example.com/unrelated.git']);
    writeFileSync(join(otherRepo, 'work.txt'), 'keep-me', 'utf8');
    git(otherRepo, ['add', 'work.txt']);
    git(otherRepo, ['-c', 'user.name=test', '-c', 'user.email=test@example.com', 'commit', '-m', 'init']);
    const headBefore = git(otherRepo, ['rev-parse', 'HEAD']);

    assert.throws(() => fetchWpt(otherRepo, { repo: 'https://example.com/wpt.git', commit: '0'.repeat(40) }), /unrelated git repository/);
    assert.equal(git(otherRepo, ['rev-parse', 'HEAD']), headBefore);
    assert.equal(readFileSync(join(otherRepo, 'work.txt'), 'utf8'), 'keep-me');
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});

test('fetchWpt checks out pinned commit into empty or managed directory and skips repeat checkout', () => {
  const root = mkdtempSync(join(tmpdir(), 'factspdf-wpt-fetch-ok-'));
  try {
    const upstream = join(root, 'upstream');
    mkdirSync(join(upstream, 'fonts'), { recursive: true });
    mkdirSync(join(upstream, 'css'), { recursive: true });
    mkdirSync(join(upstream, 'ignored'), { recursive: true });
    writeFileSync(join(upstream, 'fonts/Ahem.ttf'), 'ahem-bytes', 'utf8');
    writeFileSync(join(upstream, 'css/a.html'), '<p>hi</p>', 'utf8');
    writeFileSync(join(upstream, 'ignored/skip.txt'), 'skip', 'utf8');
    git(upstream, ['init']);
    git(upstream, ['add', '.']);
    git(upstream, ['-c', 'user.name=test', '-c', 'user.email=test@example.com', 'commit', '-m', 'fixture']);
    const commit = git(upstream, ['rev-parse', 'HEAD']);

    const destEmpty = join(root, 'dest-empty');
    mkdirSync(destEmpty, { recursive: true });
    fetchWpt(destEmpty, { repo: upstream, commit, sparsePaths: ['fonts', 'css'] });

    assert.equal(git(destEmpty, ['rev-parse', 'HEAD']), commit);
    assert.equal(git(destEmpty, ['config', '--get', 'factspdf.wpt-managed']), 'true');
    assert.equal(existsSync(join(destEmpty, 'fonts/Ahem.ttf')), true);
    assert.equal(existsSync(join(destEmpty, 'css/a.html')), true);
    assert.equal(existsSync(join(destEmpty, 'ignored/skip.txt')), false);

    // Repeat call returns early even if upstream is unavailable.
    rmSync(upstream, { recursive: true, force: true });
    fetchWpt(destEmpty, { repo: upstream, commit, sparsePaths: ['fonts', 'css'] });
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
});
