export interface Raster {
  width: number;
  height: number;
  /** RGBA, row by row. */
  data: Uint8Array;
}

/** What a case did: `same` as Chrome, `differs` from Chrome, or the FPDF code it failed with. */
export type Outcome = string;

export interface Gap {
  outcome: Outcome;
  reason: string;
}

// Rounding of colours and alpha only: the range of nearby colours already covers antialiased edges.
const COLOUR_TOLERANCE = 4;
const RADIUS = 2;

/** Whether a's pixel lies within the range of colours b has around it, which any antialiased edge does. */
function near(a: Raster, x: number, y: number, b: Raster): boolean {
  const at = (y * a.width + x) * 4;
  for (let channel = 0; channel < 3; channel++) {
    let least = 255;
    let most = 0;
    for (let py = Math.max(0, y - RADIUS); py <= Math.min(b.height - 1, y + RADIUS); py++) {
      for (let px = Math.max(0, x - RADIUS); px <= Math.min(b.width - 1, x + RADIUS); px++) {
        const value = b.data[(py * b.width + px) * 4 + channel];
        if (value < least) least = value;
        if (value > most) most = value;
      }
    }
    const value = a.data[at + channel];
    if (value < least - COLOUR_TOLERANCE || value > most + COLOUR_TOLERANCE) return false;
  }
  return true;
}

/**
 * Pixels of either raster that the other has nowhere within RADIUS, counted only in two by two blocks: where two
 * painted edges meet, antialiasing leaves a seam one pixel wide that depends on subpixel position. The thinnest
 * line a page holds (1 CSS pixel, 1.5 raster pixels) is wider than that.
 */
export function differentPixels(a: Raster, b: Raster): number {
  if (a.width !== b.width || a.height !== b.height) return Math.max(a.width * a.height, b.width * b.height);
  const different = new Uint8Array(a.width * a.height);
  for (let y = 0; y < a.height; y++) {
    for (let x = 0; x < a.width; x++) {
      const at = (y * a.width + x) * 4;
      if (a.data[at] === b.data[at] && a.data[at + 1] === b.data[at + 1] && a.data[at + 2] === b.data[at + 2]) continue;
      if (!near(a, x, y, b) || !near(b, x, y, a)) different[y * a.width + x] = 1;
    }
  }
  let count = 0;
  for (let y = 1; y < a.height; y++)
    for (let x = 1; x < a.width; x++) {
      const at = y * a.width + x;
      if (different[at] && different[at - 1] && different[at - a.width] && different[at - a.width - 1]) count++;
    }
  return count;
}

/** A few stray pixels at glyph edges; anything a reader could see is far above this. */
export const ALLOWED_PIXELS = 8;

export function comparePages(chrome: readonly Raster[], factspdf: readonly Raster[]): Outcome {
  if (chrome.length !== factspdf.length) return 'differs';
  return chrome.every((page, index) => differentPixels(page, factspdf[index]) <= ALLOWED_PIXELS) ? 'same' : 'differs';
}

/** Problems between what happened and the listed gaps, which can only shrink. */
export function checkGaps(outcomes: ReadonlyMap<string, Outcome>, gaps: Readonly<Record<string, Gap>>): string[] {
  const problems: string[] = [];
  for (const [name, outcome] of outcomes) {
    const gap = gaps[name];
    if (outcome === 'same') {
      if (gap) problems.push(`${name}: now the same as Chrome; remove it from known-gaps.json`);
    } else if (!gap) {
      problems.push(`${name}: ${outcome}, expected the same as Chrome`);
    } else if (gap.outcome !== outcome) {
      problems.push(`${name}: ${outcome}, known-gaps.json says ${gap.outcome}`);
    } else if (!gap.reason.trim()) {
      problems.push(`${name}: its known gap has no reason`);
    }
  }
  for (const name of Object.keys(gaps)) if (!outcomes.has(name)) problems.push(`${name}: a known gap without a case`);
  return problems;
}

/** A row recorded as full cannot have a gap, and a row recorded as none cannot match Chrome everywhere. */
export function checkStatuses(
  outcomes: ReadonlyMap<string, Outcome>,
  statuses: ReadonlyMap<string, string>,
): string[] {
  const rows = new Map<string, Outcome[]>();
  for (const [name, outcome] of outcomes) {
    const row = name.slice(0, name.indexOf('/'));
    rows.set(row, [...(rows.get(row) ?? []), outcome]);
  }
  const problems: string[] = [];
  for (const [row, results] of rows) {
    const status = statuses.get(row);
    if (!status) problems.push(`${row}: not a Can I Render row`);
    else if (status === 'full' && results.some((result) => result !== 'same'))
      problems.push(`${row}: recorded as full, but a case is not the same as Chrome`);
    else if (status === 'none' && results.every((result) => result === 'same'))
      problems.push(`${row}: recorded as none, but every case is the same as Chrome`);
  }
  return problems;
}
