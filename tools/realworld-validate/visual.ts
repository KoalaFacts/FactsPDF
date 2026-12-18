import type { StrictDiff } from './model.ts';
import type { Raster } from '../compat-render/compare.ts';

export const VISUAL_COLOR_TOLERANCE = 8;

/** Strict page comparison: only small per-channel rounding differences are ignored; no spatial-radius tolerance. */
export function strictPixelDiff(a: Pick<Raster, 'width' | 'height' | 'data'>, b: Pick<Raster, 'width' | 'height' | 'data'>, colorTolerance = VISUAL_COLOR_TOLERANCE): StrictDiff {
  const widthMismatch = a.width !== b.width;
  const heightMismatch = a.height !== b.height;
  const overlapWidth = Math.min(a.width, b.width);
  const overlapHeight = Math.min(a.height, b.height);
  let differentPixels = 0;
  let totalDelta = 0;
  for (let y = 0; y < overlapHeight; y++) {
    for (let x = 0; x < overlapWidth; x++) {
      const ia = (y * a.width + x) * 4;
      const ib = (y * b.width + x) * 4;
      const dr = Math.abs(a.data[ia] - b.data[ib]);
      const dg = Math.abs(a.data[ia + 1] - b.data[ib + 1]);
      const db = Math.abs(a.data[ia + 2] - b.data[ib + 2]);
      const delta = Math.max(dr, dg, db);
      totalDelta += dr + dg + db;
      if (delta > colorTolerance) differentPixels++;
    }
  }
  const totalPixels = Math.max(a.width * a.height, b.width * b.height);
  const overlapPixels = Math.max(1, overlapWidth * overlapHeight);
  // Non-overlapping page area caused by a dimension mismatch is a real difference, not blank tolerance.
  differentPixels += totalPixels - overlapWidth * overlapHeight;
  return {
    widthMismatch,
    heightMismatch,
    differentPixels,
    overlapPixels,
    totalPixels,
    differentPct: totalPixels > 0 ? differentPixels / totalPixels : 0,
    meanAbsChannelDelta: totalDelta / (overlapPixels * 3),
  };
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