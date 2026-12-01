export interface Raster {
  width: number;
  height: number;
  /** RGBA, row by row. */
  data: Uint8Array;
}

export const COMPARATOR_VERSION = '2';

// Rounding of colours and alpha only: the range of nearby colours already covers antialiased edges.
const COLOUR_TOLERANCE = 4;
// One-point neighbourhood at 144 DPI: shifts within 1pt match, while 3px word shifts fall outside.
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
  if (a.width !== b.width || a.height !== b.height) return Math.max(1, a.width * a.height, b.width * b.height);
  const different = new Uint8Array(a.width * a.height);
  let onlyA = 0;
  let onlyB = 0;
  for (let y = 0; y < a.height; y++) {
    for (let x = 0; x < a.width; x++) {
      const at = (y * a.width + x) * 4;
      if (a.data[at] === b.data[at] && a.data[at + 1] === b.data[at + 1] && a.data[at + 2] === b.data[at + 2]) continue;
      const missingInB = !near(a, x, y, b);
      const missingInA = !near(b, x, y, a);
      if (missingInB) onlyA++;
      if (missingInA) onlyB++;
      if (missingInB || missingInA) different[y * a.width + x] = 1;
    }
  }
  let blocks = 0;
  for (let y = 1; y < a.height; y++)
    for (let x = 1; x < a.width; x++) {
      const at = y * a.width + x;
      if (different[at] && different[at - 1] && different[at - a.width] && different[at - a.width - 1]) blocks++;
    }
  return Math.max(blocks, Math.min(onlyA, onlyB));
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
