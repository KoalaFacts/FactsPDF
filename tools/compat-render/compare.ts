export interface Raster {
  width: number;
  height: number;
  /** RGBA, row by row. */
  data: Uint8Array;
}

export const COMPARATOR_VERSION = '4';

// Rounding of colours and alpha only: the range of nearby colours already covers antialiased edges.
const COLOUR_TOLERANCE = 4;
const RADIUS = 2;
const MIN_SHIFT_RUN = 5;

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

function countEdgeRunPixels(grid: Uint8Array, width: number, height: number): { horizontal: number; vertical: number } {
  let horizontal = 0;
  for (let y = 0; y < height; y++) {
    let run = 0;
    const row = y * width;
    for (let x = 0; x < width; x++) {
      if (grid[row + x]) {
        run++;
      } else {
        if (run >= MIN_SHIFT_RUN) horizontal += run;
        run = 0;
      }
    }
    if (run >= MIN_SHIFT_RUN) horizontal += run;
  }

  let vertical = 0;
  for (let x = 0; x < width; x++) {
    let run = 0;
    for (let y = 0; y < height; y++) {
      if (grid[y * width + x]) {
        run++;
      } else {
        if (run >= MIN_SHIFT_RUN) vertical += run;
        run = 0;
      }
    }
    if (run >= MIN_SHIFT_RUN) vertical += run;
  }

  return { horizontal, vertical };
}

function samePixel(u: Raster, ux: number, uy: number, v: Raster, vx: number, vy: number): boolean {
  const ua = (uy * u.width + ux) * 4;
  const va = (vy * v.width + vx) * 4;
  return (
    Math.abs(u.data[ua] - v.data[va]) <= COLOUR_TOLERANCE &&
    Math.abs(u.data[ua + 1] - v.data[va + 1]) <= COLOUR_TOLERANCE &&
    Math.abs(u.data[ua + 2] - v.data[va + 2]) <= COLOUR_TOLERANCE
  );
}

function isOnePxSeam(u: Raster, x: number, y: number, v: Raster): boolean {
  const horiz =
    x > 0 && x + 1 < u.width && samePixel(u, x - 1, y, v, x, y) && samePixel(u, x + 1, y, v, x, y);
  const vert =
    y > 0 && y + 1 < u.height && samePixel(u, x, y - 1, v, x, y) && samePixel(u, x, y + 1, v, x, y);
  return horiz || vert;
}

/**
 * Pixels of either raster that the other has nowhere within RADIUS, counted in two by two blocks plus matching
 * contiguous edge runs (so a one-pixel antialiasing seam on one side is tolerated while a 3px word shift is caught).
 */
export function differentPixels(a: Raster, b: Raster): number {
  if (a.width !== b.width || a.height !== b.height) return Math.max(1, a.width * a.height, b.width * b.height);
  const different = new Uint8Array(a.width * a.height);
  const missingInB = new Uint8Array(a.width * a.height);
  const missingInA = new Uint8Array(a.width * a.height);
  for (let y = 0; y < a.height; y++) {
    for (let x = 0; x < a.width; x++) {
      const at = (y * a.width + x) * 4;
      if (a.data[at] === b.data[at] && a.data[at + 1] === b.data[at + 1] && a.data[at + 2] === b.data[at + 2]) continue;
      const p = y * a.width + x;
      const aOnly = !near(a, x, y, b);
      const bOnly = !near(b, x, y, a);
      if (aOnly && !isOnePxSeam(a, x, y, b)) missingInB[p] = 1;
      if (bOnly && !isOnePxSeam(b, x, y, a)) missingInA[p] = 1;
      if (aOnly || bOnly) different[p] = 1;
    }
  }
  let blocks = 0;
  for (let y = 1; y < a.height; y++)
    for (let x = 1; x < a.width; x++) {
      const at = y * a.width + x;
      if (different[at] && different[at - 1] && different[at - a.width] && different[at - a.width - 1]) blocks++;
    }

  const runsA = countEdgeRunPixels(missingInB, a.width, a.height);
  const runsB = countEdgeRunPixels(missingInA, a.width, a.height);
  return Math.max(blocks, Math.min(runsA.horizontal, runsB.horizontal), Math.min(runsA.vertical, runsB.vertical));
}

/** A few stray pixels at glyph edges; anything a reader could see is far above this. */
export const ALLOWED_PIXELS = 8;

export function comparePages(chrome: readonly Raster[], factspdf: readonly Raster[]): 'same' | 'differs' {
  if (chrome.length !== factspdf.length) return 'differs';
  return chrome.every(
    (page, index) =>
      page.width === factspdf[index].width &&
      page.height === factspdf[index].height &&
      differentPixels(page, factspdf[index]) <= ALLOWED_PIXELS,
  )
    ? 'same'
    : 'differs';
}

export function identicalPages(a: readonly Raster[], b: readonly Raster[]): boolean {
  if (a.length !== b.length) return false;
  for (let p = 0; p < a.length; p++) {
    const left = a[p];
    const right = b[p];
    if (left.width !== right.width || left.height !== right.height) return false;
    if (left.data.length !== right.data.length) return false;
    if (Buffer.compare(left.data, right.data) !== 0) return false;
  }
  return true;
}
