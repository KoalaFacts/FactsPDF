import { comparePages, identicalPages, type Raster } from './compare.ts';
import type { Rendered } from './host.ts';

export type Outcome = 'same' | 'differs' | 'refused' | 'crash' | 'timeout' | 'no judge';

export interface Verdict {
  outcome: Outcome;
  code?: string;
  message?: string;
  inert?: true;
  ignored?: true;
  blocked?: string;
}

export interface JudgeInput {
  chromium: readonly Raster[] | undefined;
  factspdf: Rendered;
  pages?: readonly Raster[];
  control?: {
    chromium: readonly Raster[] | undefined;
    factspdf: Rendered;
    pages?: readonly Raster[];
  };
  inertCheck?: {
    chromium: readonly Raster[] | undefined;
  };
}

export function judge(input: JudgeInput): Verdict {
  const { chromium, factspdf, pages, control, inertCheck } = input;

  if (factspdf.kind === 'crash') return { outcome: 'crash', message: factspdf.message };
  if (control?.factspdf.kind === 'crash') return { outcome: 'crash', message: control.factspdf.message };
  if (factspdf.kind === 'timeout' || control?.factspdf.kind === 'timeout') return { outcome: 'timeout' };

  if (
    chromium === undefined ||
    (control !== undefined && control.chromium === undefined) ||
    (control === undefined && inertCheck !== undefined && inertCheck.chromium === undefined)
  ) {
    return { outcome: 'no judge' };
  }

  const inert =
    control !== undefined
      ? identicalPages(chromium, control.chromium!)
      : inertCheck !== undefined
        ? identicalPages(chromium, inertCheck.chromium!)
        : false;

  let blocked: string | undefined;
  if (control !== undefined) {
    if (control.factspdf.kind === 'refused') {
      blocked = control.factspdf.code;
    } else if (!control.pages || comparePages(control.chromium!, control.pages) !== 'same') {
      blocked = 'differs';
    }
  }

  if (factspdf.kind === 'refused') {
    return {
      outcome: 'refused',
      code: factspdf.code,
      message: factspdf.message,
      ...(inert ? { inert: true as const } : {}),
      ...(blocked !== undefined ? { blocked } : {}),
    };
  }

  if (blocked !== undefined) {
    return {
      outcome: 'differs',
      ...(inert ? { inert: true as const } : {}),
      blocked,
    };
  }

  if (control !== undefined && !inert && pages !== undefined && control.pages !== undefined && identicalPages(pages, control.pages)) {
    return { outcome: 'differs', ignored: true };
  }

  const outcome = pages !== undefined ? comparePages(chromium, pages) : 'differs';
  return inert ? { outcome, inert: true } : { outcome };
}
