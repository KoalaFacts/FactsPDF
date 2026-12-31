import { execFileSync } from 'node:child_process';
import { cpSync, existsSync, mkdtempSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { type ApprovedRegression, checkRegressions, filterRegressionsForSuite, readRequiredShardedBaseline } from './baseline.ts';

// Copies the baselines the CI container produced for the checked-out commit into compat/baseline.
// They may only come from that container, so this never renders anything itself. It then lists the
// regressions against the baselines it replaced, which need a fix or an entry in compat/regressions.json.
//
//   node tools/compat-render/sync-baseline.ts [--sha <pushed commit>]

const root = resolve(import.meta.dirname, '../..');
const run = (command: string, ...args: string[]): string =>
  execFileSync(command, args, { cwd: root, encoding: 'utf8', maxBuffer: 1 << 28 });

const flag = process.argv.indexOf('--sha');
const sha = flag > 0 ? process.argv[flag + 1] : run('git', 'rev-parse', 'HEAD').trim();
const approvals = JSON.parse(readFileSync(join(root, 'compat/regressions.json'), 'utf8')) as Record<string, ApprovedRegression>;

const suites = [
  { suite: 'grammar', dir: 'compat/baseline' },
  { suite: 'wpt', dir: 'compat/baseline/wpt' },
] as const;

// Find both runs before changing a file, so a missing one leaves the baselines as they were.
const runs = suites.map(({ suite, dir }) => {
  const found = JSON.parse(
    run('gh', 'run', 'list', '--workflow', `compat-render-${suite}.yml`, '--commit', sha, '--limit', '1', '--json', 'databaseId,status'),
  ) as { databaseId: number; status: string }[];
  if (found.length === 0) throw new Error(`No ${suite} baseline run for ${sha}. Push it to a pull request first.`);
  if (found[0].status !== 'completed') throw new Error(`The ${suite} baseline run for ${sha} is still ${found[0].status}.`);
  return { suite, dir: join(root, dir), id: String(found[0].databaseId) };
});

const temp = mkdtempSync(join(tmpdir(), 'factspdf-baseline-sync-'));
try {
  for (const { suite, id } of runs) {
    run('gh', 'run', 'download', id, '--name', `compat-${suite}-baseline`, '--dir', join(temp, suite));
    readRequiredShardedBaseline(join(temp, suite), `Run ${id}'s ${suite} baseline`);
  }
  for (const { suite, dir } of runs) {
    const before = existsSync(dir) ? readRequiredShardedBaseline(dir).outcomes : new Map();
    const from = join(temp, suite);
    for (const file of readdirSync(dir)) if (file.endsWith('.json')) rmSync(join(dir, file));
    for (const file of readdirSync(from)) if (file.endsWith('.json')) cpSync(join(from, file), join(dir, file));
    const after = readRequiredShardedBaseline(dir).outcomes;
    const problems = checkRegressions(after, before, filterRegressionsForSuite(approvals, suite)).filter((p) => !p.includes(': unused '));
    console.log(`${suite}: ${after.size} cases synced, ${problems.length} regression(s) to fix or approve.`);
    for (const problem of problems) console.log(`  ${problem}`);
  }
} finally {
  rmSync(temp, { recursive: true, force: true });
}
