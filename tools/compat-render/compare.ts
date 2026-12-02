export interface Raster {
  width: number;
  height: number;
  /** RGBA, row by row. */
  data: Uint8Array;
}

export const COMPARATOR_VERSION = '6';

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

function padWhite(raster: Raster, width: number, height: number): Raster {
  if (raster.width === width && raster.height === height) return raster;
  const data = new Uint8Array(width * height * 4).fill(255);
  for (let y = 0; y < raster.height; y++) {
    data.set(raster.data.subarray(y * raster.width * 4, (y + 1) * raster.width * 4), y * width * 4);
  }
  return { width, height, data };
}

function countOverhangDifferences(larger: Raster, smaller: Raster): number {
  let count = 0;
  for (let y = 0; y < larger.height; y++) {
    const startX = y >= smaller.height ? 0 : smaller.width;
    for (let x = startX; x < larger.width; x++) {
      if (!near(larger, x, y, smaller)) count++;
    }
  }
  return count;
}

/**
 * Pixels of either raster that the other has nowhere within RADIUS, counted in two by two blocks plus matching
 * contiguous edge runs (so a one-pixel antialiasing seam on one side is tolerated while a 3px word shift is caught).
 */
export function differentPixels(a: Raster, b: Raster): number {
  if (Math.abs(a.width - b.width) > RADIUS || Math.abs(a.height - b.height) > RADIUS) {
    return Math.max(1, a.width * a.height, b.width * b.height);
  }
  const overhang = countOverhangDifferences(a, b) + countOverhangDifferences(b, a);
  const width = Math.max(a.width, b.width);
  const height = Math.max(a.height, b.height);
  const left = padWhite(a, width, height);
  const right = padWhite(b, width, height);

  const different = new Uint8Array(width * height);
  const missingInB = new Uint8Array(width * height);
  const missingInA = new Uint8Array(width * height);
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const at = (y * width + x) * 4;
      if (
        left.data[at] === right.data[at] &&
        left.data[at + 1] === right.data[at + 1] &&
        left.data[at + 2] === right.data[at + 2]
      ) {
        continue;
      }
      const p = y * width + x;
      const aOnly = !near(left, x, y, right);
      const bOnly = !near(right, x, y, left);
      if (aOnly && !isOnePxSeam(left, x, y, right)) missingInB[p] = 1;
      if (bOnly && !isOnePxSeam(right, x, y, left)) missingInA[p] = 1;
      if (aOnly || bOnly) different[p] = 1;
    }
  }
  let blocks = 0;
  for (let y = 1; y < height; y++)
    for (let x = 1; x < width; x++) {
      const at = y * width + x;
      if (different[at] && different[at - 1] && different[at - width] && different[at - width - 1]) blocks++;
    }

  const runsA = countEdgeRunPixels(missingInB, width, height);
  const runsB = countEdgeRunPixels(missingInA, width, height);
  return Math.max(overhang, blocks, Math.min(runsA.horizontal, runsB.horizontal), Math.min(runsA.vertical, runsB.vertical));
}

/** A few stray pixels at glyph edges; anything a reader could see is far above this. */
export const ALLOWED_PIXELS = 8;

export function comparePages(chrome: readonly Raster[], factspdf: readonly Raster[]): 'same' | 'differs' {
  if (chrome.length !== factspdf.length) return 'differs';
  return chrome.every(
    (page, index) =>
      Math.abs(page.width - factspdf[index].width) <= RADIUS &&
      Math.abs(page.height - factspdf[index].height) <= RADIUS &&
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
