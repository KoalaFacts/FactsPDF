import { execFileSync } from 'node:child_process';
import { existsSync, mkdirSync, rmSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { parseArgs } from 'node:util';
import { WPT_AHEM_RELPATH, WPT_COMMIT, WPT_REPO, WPT_SPARSE_PATHS } from './pin.ts';

function runGit(cwd: string, args: readonly string[]): string {
  return execFileSync('git', ['-C', cwd, ...args], {
    encoding: 'utf8',
    stdio: ['ignore', 'pipe', 'pipe'],
  }).trim();
}

function tryRevParseHead(dir: string): string | undefined {
  if (!existsSync(join(dir, '.git'))) return undefined;
  try {
    return runGit(dir, ['rev-parse', 'HEAD']);
  } catch {
    return undefined;
  }
}

export function fetchWpt(
  targetDir: string,
  options: { commit?: string; repo?: string; sparsePaths?: readonly string[] } = {},
): void {
  const dir = resolve(targetDir);
  const commit = options.commit ?? WPT_COMMIT;
  const repo = options.repo ?? WPT_REPO;
  const sparsePaths = options.sparsePaths ?? WPT_SPARSE_PATHS;

  const currentHead = tryRevParseHead(dir);
  if (currentHead === commit && existsSync(join(dir, WPT_AHEM_RELPATH))) {
    return;
  }

  if (existsSync(dir) && !existsSync(join(dir, '.git'))) {
    rmSync(dir, { recursive: true, force: true });
  }
  mkdirSync(dir, { recursive: true });

  if (!existsSync(join(dir, '.git'))) {
    runGit(dir, ['init']);
  }

  try {
    runGit(dir, ['remote', 'get-url', 'origin']);
    runGit(dir, ['remote', 'set-url', 'origin', repo]);
  } catch {
    runGit(dir, ['remote', 'add', 'origin', repo]);
  }

  runGit(dir, ['sparse-checkout', 'set', '--cone', ...sparsePaths]);
  runGit(dir, ['fetch', '--depth', '1', 'origin', commit]);
  runGit(dir, ['checkout', '--force', 'FETCH_HEAD']);

  const verifiedHead = runGit(dir, ['rev-parse', 'HEAD']);
  if (verifiedHead !== commit) {
    throw new Error(`Expected WPT HEAD ${commit}, got ${verifiedHead}`);
  }
  if (!existsSync(join(dir, WPT_AHEM_RELPATH))) {
    throw new Error(`Pinned Ahem font missing after checkout at ${join(dir, WPT_AHEM_RELPATH)}`);
  }
}

if (import.meta.main) {
  const { values, positionals } = parseArgs({
    allowPositionals: true,
    options: {
      out: { type: 'string' },
    },
  });
  const target = values.out ?? positionals[0] ?? '.wpt-checkout';
  fetchWpt(target);
  console.log(`Checked out pinned WPT ${WPT_COMMIT.slice(0, 8)} to ${resolve(target)}`);
}
