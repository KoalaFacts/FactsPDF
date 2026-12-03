import type { Outcome, Verdict } from './judge.ts';

export interface Gap {
  outcome: Outcome;
  code?: string;
  reason: string;
}

export function isPassing(verdict: Verdict): boolean {
  return verdict.outcome === 'same' && verdict.blocked === undefined;
}

/** Problems between what happened and the listed gaps, which can only shrink. */
export function checkGaps(outcomes: ReadonlyMap<string, Verdict>, gaps: Readonly<Record<string, Gap>>): string[] {
  const problems: string[] = [];
  for (const [name, verdict] of outcomes) {
    const gap = gaps[name];
    if (verdict.outcome === 'crash' || verdict.outcome === 'timeout') {
      problems.push(`${name}: ${verdict.outcome}${verdict.message ? ` (${verdict.message})` : ''}`);
      continue;
    }
    if (verdict.outcome === 'no judge') {
      continue;
    }
    if (isPassing(verdict)) {
      if (gap) problems.push(`${name}: now the same as Chrome; remove it from known-gaps.json`);
      continue;
    }
    if (!gap) {
      const codeSuffix = verdict.code ? ` (${verdict.code})` : '';
      problems.push(`${name}: ${verdict.outcome}${codeSuffix}, expected the same as Chrome`);
    } else if (
      gap.outcome !== verdict.outcome ||
      (gap.code ?? undefined) !== (verdict.outcome === 'refused' ? verdict.code : undefined)
    ) {
      const gapDesc = gap.code ? `${gap.outcome} (${gap.code})` : gap.outcome;
      const gotDesc = verdict.code ? `${verdict.outcome} (${verdict.code})` : verdict.outcome;
      problems.push(`${name}: ${gotDesc}, known-gaps.json says ${gapDesc}`);
    } else if (!gap.reason.trim()) {
      problems.push(`${name}: its known gap has no reason`);
    }
  }
  for (const name of Object.keys(gaps)) {
    if (!outcomes.has(name)) problems.push(`${name}: a known gap without a case`);
  }
  return problems;
}
