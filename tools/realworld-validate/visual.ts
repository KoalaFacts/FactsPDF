import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { ALLOWED_PIXELS, isOnePxSeam, near, type Raster } from '../compat-render/compare.ts';
import { sha256, type PageDefects } from './model.ts';

/** Must equal the position tolerance: 2 pixels at the 144 dpi raster scale are 1pt. */
const RADIUS = 2;
const COLOUR_TOLERANCE = 4;
/** A hairline split across two pixel rows keeps half its contrast; ink that is gone keeps none. */
const FADE_ALLOWANCE = 0.65;
/** Two PDF writers draw a thin stroke, such as a dash, up to this share of its contrast darker or paler. */
const STROKE_ALLOWANCE = 0.1;
/** A two by two block of differing pixels counts when at least one of them is beyond the stroke allowance. */
const SLIGHT = 1;
const STRONG = 2;

/** Tiles are long enough to average the dots and gaps of a dotted rule; they overlap by half. */
const TILE = 24;
const CELL = TILE / 2;
const INK_TOLERANCE = 0.1;
/** Tiles that may differ: sub-pixel placement alone changes the ink of a dash or heading in a few tiles. */
const ALLOWED_TILES = 20;
/** A rule is an unbroken line this long, thinner than the clearance on both sides. */
const RULE_LENGTH = 32;
const RULE_CLEARANCE = 5;
const RULE_CONTRAST = 24;
/** Between its dots a dotted rule falls below this share of its strength; a solid one never does, however antialiased. */
const RULE_GAP_STRENGTH = 0.6;
const RULE_GAPS = 3;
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

/**
 * Whether b has nothing nearby that comes within the given share of the contrast a's pixel has with its own
 * surroundings. Inside a wide fill there is no contrast, so there is no allowance either.
 */
function exceeds(a: Raster, x: number, y: number, b: Raster, allowance: number): boolean {
  for (let channel = 0; channel < 3; channel++) {
    const value = a.data[(y * a.width + x) * 4 + channel];
    const [ownLeast, ownMost] = range(a, x, y, channel);
    const [least, most] = range(b, x, y, channel);
    if (least > value + COLOUR_TOLERANCE + allowance * (ownMost - value)) return true;
    if (most < value - COLOUR_TOLERANCE - allowance * (value - ownLeast)) return true;
  }
  return false;
}

/** Whether a's pixel is b's fill with at most a quarter of the white page showing through. */
function isFaint(a: Raster, own: number, b: Raster, fill: number): boolean {
  for (let channel = 0; channel < 3; channel++) {
    const lighter = a.data[own + channel] - b.data[fill + channel];
    if (lighter < 0 || lighter > COLOUR_TOLERANCE + 0.25 * (255 - b.data[fill + channel])) return false;
  }
  return true;
}

/**
 * Two fills that meet inside a pixel let at most a quarter of the white page through. Where the reader puts that
 * faint line depends on sub-pixel position, and Chrome's own PDFs show it too, so it is not a difference.
 */
function isFillSeam(a: Raster, x: number, y: number, b: Raster): boolean {
  const own = (y * a.width + x) * 4;
  const fill = (y * b.width + x) * 4;
  return isFaint(a, own, b, fill) && isOnePxSeam(a, x, y, b);
}

interface Region { left: number; top: number; right: number; bottom: number }

/** How many pixels of a region hold each value of one channel. */
function histogram(raster: Raster, region: Region, channel: number): Uint32Array {
  const counts = new Uint32Array(256);
  for (let y = region.top; y < region.bottom; y++) {
    let at = (y * raster.width + region.left) * 4 + channel;
    for (let x = region.left; x < region.right; x++, at += 4) counts[raster.data[at]]++;
  }
  return counts;
}

/** The lightest, darkest and middle values: the paper or the fill that ink is measured against. */
function grounds(counts: Uint32Array): [number, number, number] {
  let total = 0;
  for (const count of counts) total += count;
  let least = 0;
  while (counts[least] === 0) least++;
  let most = 255;
  while (counts[most] === 0) most--;
  let middle = 0;
  for (let seen = counts[0]; seen * 2 < total; seen += counts[middle]) middle++;
  return [least, middle, most];
}

/** Total darkness below the ground, or lightness above it, without rounding noise. */
function inkIn(counts: Uint32Array, ground: number, dark: boolean): number {
  let ink = 0;
  if (dark) for (let value = 0; value < ground - COLOUR_TOLERANCE; value++) ink += counts[value] * (ground - value);
  else for (let value = ground + COLOUR_TOLERANCE + 1; value < 256; value++) ink += counts[value] * (value - ground);
  return ink;
}

/** Whether a holds more ink in this tile than b has in the tile and everything within reach of it. */
function hasMoreInk(a: Raster, b: Raster, tile: Region, reach: Region): boolean {
  for (let channel = 0; channel < 3; channel++) {
    const own = histogram(a, tile, channel);
    const other = histogram(b, reach, channel);
    const [least, middle, most] = grounds(other);
    for (const ground of [most, middle]) {
      if (inkIn(own, ground, true) > inkIn(other, ground, true) * (1 + INK_TOLERANCE) + MIN_INK) return true;
    }
    for (const ground of [least, middle]) {
      // A light seam between dark fills is not ink; see isFillSeam.
      const seam = TILE * 0.25 * (255 - ground);
      if (inkIn(own, ground, false) > inkIn(other, ground, false) * (1 + INK_TOLERANCE) + MIN_INK + seam) return true;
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

/** Colour difference of two pixels: the largest over the channels. */
function distance(a: Raster, p: number, b: Raster, q: number): number {
  return Math.max(Math.abs(a.data[p] - b.data[q]), Math.abs(a.data[p + 1] - b.data[q + 1]), Math.abs(a.data[p + 2] - b.data[q + 2]));
}

/** How many short gaps a rule has along its length, taking the strongest of the pixel rows within reach. */
function gapsAlong(b: Raster, a: Raster, own: number, ground: number, at: (step: number, lane: number) => number): number {
  // Text within reach may be stronger than the rule; it must not make the rule itself look like a gap.
  const full = distance(a, own, a, ground);
  const strength = new Array<number>(RULE_LENGTH);
  for (let step = 0; step < RULE_LENGTH; step++) {
    strength[step] = 0;
    for (let lane = -RADIUS; lane <= RADIUS; lane++) strength[step] = Math.max(strength[step], Math.min(full, distance(b, at(step, lane), a, ground)));
  }
  const gap = RULE_GAP_STRENGTH * Math.max(...strength);
  let gaps = 0;
  for (let step = 1; step < RULE_LENGTH; step++) if (strength[step - 1] < gap && strength[step] >= gap) gaps++;
  return gaps;
}

/**
 * Counts pixels where a carries an unbroken thin rule and b, within reach, has a dotted or dashed one.
 * This looks along the rule, so text beside it does not matter, as it does for the ink of a tile.
 */
function brokenRules(a: Raster, b: Raster, width: number, height: number, vertical: boolean, changedLane: Uint8Array): number {
  const at = (raster: Raster, along: number, across: number): number =>
    (vertical ? along * raster.width + across : across * raster.width + along) * 4;
  const length = vertical ? height : width;
  const lanes = vertical ? width : height;
  let broken = 0;
  for (let across = RULE_CLEARANCE; across < lanes - RULE_CLEARANCE; across++) {
    let run = 0;
    if (!changedLane[across]) continue;
    for (let along = 0; along < length; along++) {
      const own = at(a, along, across);
      const before = at(a, along, across - RULE_CLEARANCE);
      const after = at(a, along, across + RULE_CLEARANCE);
      const isRule = distance(a, own, a, before) > RULE_CONTRAST && distance(a, own, a, after) > RULE_CONTRAST
        && (run === 0 || distance(a, own, a, at(a, along - 1, across)) <= COLOUR_TOLERANCE);
      run = isRule ? run + 1 : 0;
      if (run < RULE_LENGTH || isFaint(a, own, a, after)) continue;
      if (gapsAlong(b, a, own, after, (step, lane) => at(b, along - step, across + lane)) >= RULE_GAPS) broken++;
    }
  }
  return broken;
}

/**
 * Counts what a reader could see: solid areas that differ (two by two pixel blocks), ink one page has and the other
 * lacks, and places with an uneven amount of ink. Moves of up to 1pt and glyph antialiasing count as nothing; see calibrate.ts for the controls.
 */
export function pageDefects(chrome: Raster, factspdf: Raster): PageDefects {
  if (Math.abs(chrome.width - factspdf.width) > RADIUS || Math.abs(chrome.height - factspdf.height) > RADIUS) {
    const pixels = Math.max(chrome.width * chrome.height, factspdf.width * factspdf.height);
    return { sizeMismatch: true, solidBlocks: pixels, missingInk: pixels, unevenInk: pixels, brokenRules: pixels };
  }
  const width = Math.min(chrome.width, factspdf.width);
  const height = Math.min(chrome.height, factspdf.height);
  const different = new Uint8Array(width * height);
  const columns = Math.ceil(width / CELL);
  const changed = new Uint8Array(columns * Math.ceil(height / CELL));
  const changedRows = new Uint8Array(height);
  const changedColumns = new Uint8Array(width);
  let missingInk = 0;
  let solidBlocks = 0;
  for (let y = 0; y < height; y++) {
    for (let x = 0; x < width; x++) {
      const c = (y * chrome.width + x) * 4;
      const f = (y * factspdf.width + x) * 4;
      if (chrome.data[c] === factspdf.data[f] && chrome.data[c + 1] === factspdf.data[f + 1] && chrome.data[c + 2] === factspdf.data[f + 2]) continue;
      changed[Math.floor(y / CELL) * columns + Math.floor(x / CELL)] = 1;
      changedRows[y] = 1;
      changedColumns[x] = 1;
      const chromeOnly = !near(chrome, x, y, factspdf) && !isFillSeam(chrome, x, y, factspdf);
      const factsOnly = !near(factspdf, x, y, chrome) && !isFillSeam(factspdf, x, y, chrome);
      if (!chromeOnly && !factsOnly) continue;
      const at = y * width + x;
      const strong = (chromeOnly && exceeds(chrome, x, y, factspdf, STROKE_ALLOWANCE)) || (factsOnly && exceeds(factspdf, x, y, chrome, STROKE_ALLOWANCE));
      different[at] = strong ? STRONG : SLIGHT;
      if ((chromeOnly && exceeds(chrome, x, y, factspdf, FADE_ALLOWANCE)) || (factsOnly && exceeds(factspdf, x, y, chrome, FADE_ALLOWANCE))) missingInk++;
      if (x > 0 && y > 0 && different[at - 1] && different[at - width] && different[at - width - 1]
        && Math.max(different[at], different[at - 1], different[at - width], different[at - width - 1]) === STRONG) solidBlocks++;
    }
  }
  return {
    sizeMismatch: false,
    solidBlocks,
    missingInk,
    unevenInk: unevenTiles(chrome, factspdf, width, height, changed),
    brokenRules: brokenRules(chrome, factspdf, width, height, false, changedRows) + brokenRules(factspdf, chrome, width, height, false, changedRows)
      + brokenRules(chrome, factspdf, width, height, true, changedColumns) + brokenRules(factspdf, chrome, width, height, true, changedColumns),
  };
}

/** Identifies the comparison code, so a calibration made with other code does not count. */
export function comparatorSha256(): string {
  return sha256(['visual.ts', '../compat-render/compare.ts'].map((file) => readFileSync(resolve(import.meta.dirname, file), 'utf8')).join('\0'));
}

export function isVisibleDefect(defects: PageDefects): boolean {
  return defects.sizeMismatch || Math.max(defects.solidBlocks, defects.missingInk, defects.brokenRules) > VISIBLE_DEFECT_PIXELS
    || defects.unevenInk > ALLOWED_TILES;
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
