import { createHash } from 'node:crypto';
import { resolve } from 'node:path';
import { validateReport } from '../src/model.ts';
import { buildRepoReport } from './report-source.ts';

const repoRoot = process.argv[2] ? resolve(process.argv[2]) : undefined;
const report = validateReport(buildRepoReport({ repoRoot }));
const json = `${JSON.stringify(report)}\n`;
const sha256 = createHash('sha256').update(json, 'utf8').digest('hex');

console.log(
  JSON.stringify(
    {
      schemaVersion: report.schemaVersion,
      commit: report.commit,
      scorePct: Number((report.summary.score * 100).toFixed(2)),
      featuresTotal: report.summary.featuresTotal,
      featuresInScore: report.summary.featuresInScore,
      statusCounts: report.summary.statusCounts,
      wptPassRatePct: Number((report.summary.wpt.passRate * 100).toFixed(2)),
      wptShareRunPct: Number((report.summary.wpt.shareRun * 100).toFixed(2)),
      productItems: report.product.length,
      sha256,
    },
    null,
    2,
  ),
);
