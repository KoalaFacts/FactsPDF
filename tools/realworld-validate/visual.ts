import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { ALLOWED_PIXELS, isOnePxSeam, near, type Raster } from '../compat-render/compare.ts';
import { sha256, type PageDefects } from './model.ts';

/** Must equal the position tolerance: 2 pixels at the 144 dpi raster scale are 1pt. */
const RADIUS = 2;
const COLOUR_TOLERANCE = 4;
/** A hairline split across two pixel rows keeps half its contrast; ink that is gone keeps none. */
const FADE_ALLOWANCE = 0.65;

/** Tiles are long enough to average the dots and gaps of a dotted rule; they overlap by half. */
const TILE = 24;
const CELL = TILE / 2;
const INK_TOLERANCE = 0.1;
/** One pixel of black: Chrome's own pages moved by up to 1pt stay below it. */
const MIN_INK = 255;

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

interface Region { left: number; top: number; right: number; bottom: number }

/** The lightest, darkest and middle values of a region: the paper or the fill that ink is measured against. */
function grounds(raster: Raster, region: Region, channel: number): [number, number, number] {
  const counts = new Uint32Array(256);
  let total = 0;
  for (let y = region.top; y < region.bottom; y++) {
    for (let x = region.left; x < region.right; x++) {
      counts[raster.data[(y * raster.width + x) * 4 + channel]]++;
      total++;
    }
  }
  let least = 0;
  while (counts[least] === 0) least++;
  let most = 255;
  while (counts[most] === 0) most--;
  let middle = 0;
  for (let seen = counts[0]; seen * 2 < total; seen += counts[middle]) middle++;
  return [least, middle, most];
}

/** Total darkness below the ground, or lightness above it. */
function inkIn(raster: Raster, region: Region, channel: number, ground: number, dark: boolean): number {
  let ink = 0;
  for (let y = region.top; y < region.bottom; y++) {
    for (let x = region.left; x < region.right; x++) {
      const value = raster.data[(y * raster.width + x) * 4 + channel];
      const distance = dark ? ground - value : value - ground;
      if (distance > COLOUR_TOLERANCE) ink += distance;
    }
  }
  return ink;
}

/** Whether a holds more ink in this tile than b has in the tile and everything within reach of it. */
function hasMoreInk(a: Raster, b: Raster, tile: Region, reach: Region): boolean {
  for (let channel = 0; channel < 3; channel++) {
    const [least, middle, most] = grounds(b, reach, channel);
    for (const ground of [most, middle]) {
      if (inkIn(a, tile, channel, ground, true) > inkIn(b, reach, channel, ground, true) * (1 + INK_TOLERANCE) + MIN_INK) return true;
    }
    for (const ground of [least, middle]) {
      // A light seam between dark fills is not ink; see isFillSeam.
      const seam = TILE * 0.25 * (255 - ground);
      if (inkIn(a, tile, channel, ground, false) > inkIn(b, reach, channel, ground, false) * (1 + INK_TOLERANCE) + MIN_INK + seam) return true;
    }
  }
  return false;
}

/**
 * Counts tiles where one page puts down more ink than the other. Moving or antialiasing a shape keeps its ink, so
 * this finds what the pixel ranges cannot: a dotted, thinner or paler rule in the right place.
 */
function unevenTiles(a: Raster, b: Raster, width: number, height: number, changed: Uint8Array): number {
  const columns = Math.ceil(width / CELL);
  let tiles = 0;
  for (let top = 0; top < height; top += CELL) {
    for (let left = 0; left < width; left += CELL) {
      const cell = (top / CELL) * columns + left / CELL;
      const last = left + CELL >= width;
      if (!changed[cell] && !changed[cell + columns] && (last || (!changed[cell + 1] && !changed[cell + columns + 1]))) continue;
      const tile = { left, top, right: Math.min(width, left + TILE), bottom: Math.min(height, top + TILE) };
      const reach = { left: Math.max(0, left - RADIUS), top: Math.max(0, top - RADIUS), right: Math.min(width, left + TILE + RADIUS), bottom: Math.min(height, top + TILE + RADIUS) };
      if (hasMoreInk(a, b, tile, reach) || hasMoreInk(b, a, tile, reach)) tiles++;
    }
  }
  return tiles;
}

/**
 * Counts what a reader could see: solid areas that differ (two by two pixel blocks), ink one page has and the other
 * lacks, and places with an uneven amount of ink. Moves of up to 1pt and glyph antialiasing count as nothing; see calibrate.ts for the controls.
 */
export function pageDefects(chrome: Raster, factspdf: Raster): PageDefects {
  if (Math.abs(chrome.width - factspdf.width) > RADIUS || Math.abs(chrome.height - factspdf.height) > RADIUS) {
    const pixels = Math.max(chrome.width * chrome.height, factspdf.width * factspdf.height);
    return { sizeMismatch: true, solidBlocks: pixels, missingInk: pixels, unevenInk: pixels };
  }
  const width = Math.min(chrome.width, factspdf.width);
  const height = Math.min(chrome.height, factspdf.height);
  const different = new Uint8Array(width * height);
  const columns = Math.ceil(width / CELL);
  const changed = new Uint8Array(columns * Math.ceil(height / CELL));
  let missingInk = 0;
  let solidBlocks = 0;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const c = (y * chrome.width + x) * 4;
      const f = (y * factspdf.width + x) * 4;
      if (chrome.data[c] === factspdf.data[f] && chrome.data[c + 1] === factspdf.data[f + 1] && chrome.data[c + 2] === factspdf.data[f + 2]) continue;
      changed[Math.floor(y / CELL) * columns + Math.floor(x / CELL)] = 1;
      const chromeOnly = !near(chrome, x, y, factspdf) && !isFillSeam(chrome, x, y, factspdf);
      const factsOnly = !near(factspdf, x, y, chrome) && !isFillSeam(factspdf, x, y, chrome);
      if (!chromeOnly && !factsOnly) continue;
      const at = y * width + x;
      different[at] = 1;
      if ((chromeOnly && absent(chrome, x, y, factspdf)) || (factsOnly && absent(factspdf, x, y, chrome))) missingInk++;
      if (x > 0 && y > 0 && different[at - 1] && different[at - width] && different[at - width - 1]) solidBlocks++;
    }
  }
  return { sizeMismatch: false, solidBlocks, missingInk, unevenInk: unevenTiles(chrome, factspdf, width, height, changed) };
}

/** Identifies the comparison code, so a calibration made with other code does not count. */
export function comparatorSha256(): string {
  return sha256(['visual.ts', '../compat-render/compare.ts'].map((file) => readFileSync(resolve(import.meta.dirname, file), 'utf8')).join('\0'));
}

export function isVisibleDefect(defects: PageDefects): boolean {
  return defects.sizeMismatch || Math.max(defects.solidBlocks, defects.missingInk) > VISIBLE_DEFECT_PIXELS || defects.unevenInk > 0;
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
