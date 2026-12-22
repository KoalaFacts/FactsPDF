import test from 'node:test';
import assert from 'node:assert/strict';
import { AUDIT_SAMPLE_SIZE, auditSample, rateReport, wilson, type ScoredDocument } from './rate.ts';

const all = { kind: 'representative-sample', calibrated: true, fullCorpus: true } as const;

function corpus(total: number, passed: number, reviewed = true): ScoredDocument[] {
  return Array.from({ length: total }, (_, index) => {
    const ok = index < passed;
    return { id: `doc-${index}`, split: 'holdout', machinePass: ok, status: ok ? 'passed' : index % 2 ? 'refused' : 'failed', review: ok && reviewed ? 'pass' : null };
  });
}

test('refused documents stay in the denominator', () => {
  const report = rateReport([...corpus(3, 1), { id: 'r', split: 'holdout', machinePass: false, status: 'refused', review: null }], all);
  assert.equal(report.rate, 0.25);
});

test('a representative rate counts holdout documents only', () => {
  const tuned: ScoredDocument[] = corpus(50, 50).map((d) => ({ ...d, id: `dev-${d.id}`, split: 'dev' }));
  const report = rateReport([...tuned, ...corpus(10, 4)], all);
  assert.equal(report.documents, 10);
  assert.equal(report.rate, 0.4);
});

test('90% needs a lower bound of 90%, not a lucky small sample', () => {
  assert.equal(rateReport(corpus(12, 11), all).targetProven, false);
  assert.equal(rateReport(corpus(100, 95), all).targetProven, false);
  assert.equal(rateReport(corpus(100, 96), all).targetProven, true);
  assert.ok(Math.abs(wilson(96, 100)!.low - 0.9016) < 0.001);
  assert.equal(wilson(0, 0), null);
});

test('the claim needs a representative, complete, calibrated and audited run', () => {
  const documents = corpus(100, 98);
  assert.equal(rateReport(documents, all).targetProven, true);
  assert.equal(rateReport(documents, { ...all, kind: 'public-real-sample' }).targetProven, false);
  assert.equal(rateReport(documents, { ...all, calibrated: false }).targetProven, false);
  assert.equal(rateReport(documents, { ...all, fullCorpus: false }).targetProven, false);
  assert.equal(rateReport(corpus(100, 98, false), all).targetProven, false);
});

test('a document the reviewer rejects fails, stays in the audit and blocks the claim', () => {
  const documents = corpus(100, 98);
  const [rejected] = rateReport(documents, all).audit.sample;
  const report = rateReport(documents.map((d) => (d.id === rejected ? { ...d, status: 'failed', review: 'fail' } : d)), all);
  assert.equal(report.passed, 97);
  assert.ok(report.audit.sample.includes(rejected));
  assert.equal(report.audit.falseAccepts, 1);
  assert.equal(report.targetProven, false);
});

test('the audit sample is fixed by document id, not by order', () => {
  const ids = Array.from({ length: 60 }, (_, index) => `doc-${index}`);
  assert.equal(auditSample(ids).length, AUDIT_SAMPLE_SIZE);
  assert.deepEqual(auditSample(ids), auditSample([...ids].reverse()));
});

test('a rejected development document also blocks the claim', () => {
  const documents: ScoredDocument[] = [...corpus(100, 98), { id: 'tuned', split: 'dev', machinePass: true, status: 'failed', review: 'fail' }];
  assert.equal(rateReport(documents, all).targetProven, false);
});
