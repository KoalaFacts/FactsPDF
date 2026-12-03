import test from 'node:test';
import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { buildRepoReport } from '../scripts/report-source.ts';
import { validateReport } from '../src/model.ts';

test('site/scripts/validate.ts validates computed report against committed repository baselines', () => {
  const out = execFileSync(process.execPath, [new URL('../scripts/validate.ts', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')], {
    encoding: 'utf8',
  });
  const parsed = JSON.parse(out);
  const direct = validateReport(buildRepoReport());
  assert.equal(parsed.schemaVersion, 2);
  assert.equal(parsed.featuresTotal, direct.summary.featuresTotal);
  assert.equal(parsed.featuresInScore, direct.summary.featuresInScore);
  assert.equal(parsed.productItems, 36);
  assert.match(parsed.sha256, /^[0-9a-f]{64}$/);
});
