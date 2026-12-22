import type { DocumentStatus, Manifest } from './model.ts';
import { sha256 } from './model.ts';

export const TARGET_RATE = 0.9;
/** Passing documents a person re-checks, to measure how often the machine accepts a wrong page. */
export const AUDIT_SAMPLE_SIZE = 20;

export interface ScoredDocument {
  id: string;
  split: 'dev' | 'holdout';
  machinePass: boolean;
  status: DocumentStatus;
  review: 'pass' | 'fail' | null;
}

export interface RateReport {
  /** Which documents the rate covers: only holdout documents count on a representative corpus. */
  scope: 'holdout' | 'all documents (development measurement)';
  documents: number;
  passed: number;
  rate: number | null;
  interval95: { low: number; high: number } | null;
  audit: { sample: string[]; reviewed: number; falseAccepts: number; complete: boolean };
  /** Only true when the 90% claim is allowed; the reasons list what is missing otherwise. */
  targetProven: boolean;
  notProvenBecause: string[];
}

/** 95% Wilson score interval: how far the rate of all such documents may be from the sample's. */
export function wilson(passed: number, total: number): { low: number; high: number } | null {
  if (total === 0) return null;
  const z = 1.959964;
  const p = passed / total;
  const scale = 1 + (z * z) / total;
  const centre = p + (z * z) / (2 * total);
  const margin = z * Math.sqrt((p * (1 - p)) / total + (z * z) / (4 * total * total));
  return { low: Math.max(0, (centre - margin) / scale), high: Math.min(1, (centre + margin) / scale) };
}

/** Picks by hash, so nobody chooses which passing documents get reviewed. */
export function auditSample(ids: readonly string[], size = AUDIT_SAMPLE_SIZE): string[] {
  return ids
    .map((id) => ({ id, order: sha256(`audit:${id}`) }))
    .sort((a, b) => (a.order < b.order ? -1 : a.order > b.order ? 1 : 0))
    .slice(0, size)
    .map((entry) => entry.id);
}

export function rateReport(
  documents: readonly ScoredDocument[],
  context: { kind: Manifest['kind']; calibrated: boolean; fullCorpus: boolean },
): RateReport {
  const representative = context.kind === 'representative-sample';
  const scored = representative ? documents.filter((d) => d.split === 'holdout') : [...documents];
  const passed = scored.filter((d) => d.status === 'passed').length;
  const interval95 = wilson(passed, scored.length);

  // Drawn before reviews are applied: a document a reviewer failed stays in the sample.
  const sample = auditSample(scored.filter((d) => d.machinePass).map((d) => d.id));
  const sampled = scored.filter((d) => sample.includes(d.id));
  const audit = {
    sample,
    reviewed: sampled.filter((d) => d.review !== null).length,
    // Also on dev documents: a wrong page the machine accepts is a comparator fault wherever it shows up.
    falseAccepts: documents.filter((d) => d.machinePass && d.review === 'fail').length,
    complete: sample.length > 0 && sampled.every((d) => d.review !== null),
  };

  const notProvenBecause: string[] = [];
  if (!representative) notProvenBecause.push('the corpus is not a representative sample');
  if (!context.fullCorpus) notProvenBecause.push('only part of the corpus ran');
  if (!context.calibrated) notProvenBecause.push('the visual comparator has no passing calibration');
  if (!interval95 || interval95.low < TARGET_RATE) notProvenBecause.push('the lower 95% bound is below 90%');
  if (!audit.complete) notProvenBecause.push('the human audit sample is not fully reviewed');
  if (audit.falseAccepts > 0) notProvenBecause.push('a reviewer rejected a document the machine passed');
  return {
    scope: representative ? 'holdout' : 'all documents (development measurement)',
    documents: scored.length,
    passed,
    rate: scored.length > 0 ? passed / scored.length : null,
    interval95,
    audit,
    targetProven: notProvenBecause.length === 0,
    notProvenBecause,
  };
}
