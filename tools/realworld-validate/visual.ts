import { ALLOWED_PIXELS, isOnePxSeam, near, type Raster } from '../compat-render/compare.ts';
import type { PageDefects } from './model.ts';

/** Must equal the position tolerance: 2 pixels at the 144 dpi raster scale are 1pt. */
const RADIUS = 2;
const COLOUR_TOLERANCE = 4;
/** A hairline split across two pixel rows keeps half its contrast; ink that is gone keeps none. */
const FADE_ALLOWANCE = 0.65;

export const VISIBLE_DEFECT_PIXELS = ALLOWED_PIXELS;

function range(raster: Raster, x: number, y: number, channel: number): [number, number] {
  let least = 255;
  let most = 0;
  for (let py = Math.max(0, y - RADIUS); py <= Math.min(raster.height - 1, y + RADIUS); py++) {
    for (let px = Math.max(0, x - RADIUS); px <= Math.min(raster.width - 1, x + RADIUS); px++) {
      const value = raster.data[(py * raster.width + px) * 4 + channel];
      if (value < least) least = value;
      if (value > most) most = value;
    }
  }
  return [least, most];
}

/** Whether a's ink at this pixel has no counterpart in b nearby, not even a fainter antialiased one. */
function absent(a: Raster, x: number, y: number, b: Raster): boolean {
  for (let channel = 0; channel < 3; channel++) {
    const value = a.data[(y * a.width + x) * 4 + channel];
    const [ownLeast, ownMost] = range(a, x, y, channel);
    const [least, most] = range(b, x, y, channel);
    if (least > value + COLOUR_TOLERANCE + FADE_ALLOWANCE * (ownMost - value)) return true;
    if (most < value - COLOUR_TOLERANCE - FADE_ALLOWANCE * (value - ownLeast)) return true;
  }
  return false;
}

/**
 * Two fills that meet inside a pixel let at most a quarter of the white page through. Where the reader puts that
 * faint line depends on sub-pixel position, and Chrome's own PDFs show it too, so it is not a difference.
 */
function isFillSeam(a: Raster, x: number, y: number, b: Raster): boolean {
  const own = (y * a.width + x) * 4;
  const fill = (y * b.width + x) * 4;
  for (let channel = 0; channel < 3; channel++) {
    const lighter = a.data[own + channel] - b.data[fill + channel];
    if (lighter < 0 || lighter > COLOUR_TOLERANCE + 0.25 * (255 - b.data[fill + channel])) return false;
  }
  return isOnePxSeam(a, x, y, b);
}

/**
 * Counts what a reader could see: solid areas that differ (two by two pixel blocks) and ink one page has and the
 * other lacks. Moves of up to 1pt and glyph antialiasing count as nothing; see calibrate.ts for the controls.
 */
export function pageDefects(chrome: Raster, factspdf: Raster): PageDefects {
  if (Math.abs(chrome.width - factspdf.width) > RADIUS || Math.abs(chrome.height - factspdf.height) > RADIUS) {
    const pixels = Math.max(chrome.width * chrome.height, factspdf.width * factspdf.height);
    return { sizeMismatch: true, solidBlocks: pixels, missingInk: pixels };
  }
  const width = Math.min(chrome.width, factspdf.width);
  const height = Math.min(chrome.height, factspdf.height);
  const different = new Uint8Array(width * height);
  let missingInk = 0;
  let solidBlocks = 0;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const c = (y * chrome.width + x) * 4;
      const f = (y * factspdf.width + x) * 4;
      if (chrome.data[c] === factspdf.data[f] && chrome.data[c + 1] === factspdf.data[f + 1] && chrome.data[c + 2] === factspdf.data[f + 2]) continue;
      const chromeOnly = !near(chrome, x, y, factspdf) && !isFillSeam(chrome, x, y, factspdf);
      const factsOnly = !near(factspdf, x, y, chrome) && !isFillSeam(factspdf, x, y, chrome);
      if (!chromeOnly && !factsOnly) continue;
      const at = y * width + x;
      different[at] = 1;
      if ((chromeOnly && absent(chrome, x, y, factspdf)) || (factsOnly && absent(factspdf, x, y, chrome))) missingInk++;
      if (x > 0 && y > 0 && different[at - 1] && different[at - width] && different[at - width - 1]) solidBlocks++;
    }
  }
  return { sizeMismatch: false, solidBlocks, missingInk };
}

export function isVisibleDefect(defects: PageDefects): boolean {
  return defects.sizeMismatch || Math.max(defects.solidBlocks, defects.missingInk) > VISIBLE_DEFECT_PIXELS;
}

export function makeRaster(width: number, height: number, fill: [number, number, number] = [255, 255, 255]): Raster {
  const data = new Uint8Array(width * height * 4);
  for (let i = 0; i < width * height; i++) {
    data[i * 4] = fill[0]; data[i * 4 + 1] = fill[1]; data[i * 4 + 2] = fill[2]; data[i * 4 + 3] = 255;
  }
  return { width, height, data };
}

export function fillRect(raster: Raster, x0: number, y0: number, width: number, height: number, colour: [number, number, number]): void {
  for (let y = Math.max(0, y0); y < Math.min(raster.height, y0 + height); y++) {
    for (let x = Math.max(0, x0); x < Math.min(raster.width, x0 + width); x++) {
      const i = (y * raster.width + x) * 4;
      raster.data[i] = colour[0]; raster.data[i + 1] = colour[1]; raster.data[i + 2] = colour[2]; raster.data[i + 3] = 255;
    }
  }
}
