import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { buildReportFromDisk, type Report } from '../../tools/compat-render/report.ts';

const DEFAULT_REPO_ROOT = resolve(fileURLToPath(new URL('../..', import.meta.url)));

/** Builds the measured compatibility report from repository baselines and optional differ images. */
export function buildRepoReport(options: { repoRoot?: string; differsDir?: string; commit?: string } = {}): Report {
  const root = options.repoRoot ?? DEFAULT_REPO_ROOT;
  const differs = options.differsDir ?? process.env.FACTSPDF_DIFFERS_DIR;
  return buildReportFromDisk({
    baselineDir: join(root, 'compat/baseline'),
    wptBaselineDir: join(root, 'compat/baseline/wpt'),
    productPath: join(root, 'compat/product.json'),
    projectDir: join(root, 'tests/compat'),
    differsDir: differs ? resolve(differs) : undefined,
    commit: options.commit ?? (process.env.GITHUB_SHA || 'local'),
  });
}

/** Collects per-page differing grammar PNG files to bundle alongside the static site. */
export function collectDifferPngAssets(differsDir: string | undefined): { fileName: string; source: Buffer }[] {
  if (!differsDir) return [];
  const root = resolve(differsDir);
  if (!existsSync(root)) return [];

  const assets: { fileName: string; source: Buffer }[] = [];
  const entries = readdirSync(root, { withFileTypes: true })
    .filter((entry) => entry.isDirectory())
    .sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));

  for (const entry of entries) {
    const caseDir = join(root, entry.name);
    const files = readdirSync(caseDir)
      .filter((name) => /^(?:chrome|factspdf)-\d+\.png$/.test(name))
      .sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
    for (const file of files) {
      assets.push({
        fileName: `differs/${entry.name}/${file}`,
        source: readFileSync(join(caseDir, file)),
      });
    }
  }
  return assets;
}
