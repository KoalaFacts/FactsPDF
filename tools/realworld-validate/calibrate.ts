import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { VISUAL_COLOR_TOLERANCE, fillRect, makeRaster, strictPixelDiff } from './visual.ts';
import { sha256 } from './model.ts';

const args = process.argv.slice(2);
function option(name: string, fallback?: string): string | undefined {
  const index = args.indexOf(name);
  return index >= 0 && index + 1 < args.length ? args[index + 1] : fallback;
}
const root = resolve(import.meta.dirname, '../..');
const out = resolve(root, option('--out', 'artifacts/realworld-validation/calibration.json')!);
const MIN_VISIBLE_DEFECT_PCT = 0.0002;

function drawTextLike(raster: ReturnType<typeof makeRaster>, shiftX = 0): void {
  const ink: [number, number, number] = [32, 36, 42];
  for (let line = 0; line < 12; line++) {
    const y = 80 + line * 42;
    for (let word = 0; word < 7; word++) {
      const x = 60 + word * 68 + shiftX;
      fillRect(raster, x, y, 48, 3, ink);
      fillRect(raster, x, y + 6, 39, 3, ink);
      fillRect(raster, x + 8, y + 12, 30, 3, ink);
    }
  }
}

const base = makeRaster(600, 800);
drawTextLike(base);

const identical = strictPixelDiff(base, base);
const roundingNoise = { width: base.width, height: base.height, data: new Uint8Array(base.data) };
for (let i = 0; i < roundingNoise.data.length; i += 4) {
  const delta = (i / 4) % 3 === 0 ? 3 : -3;
  roundingNoise.data[i] = Math.max(0, Math.min(255, roundingNoise.data[i] + delta));
}
const noise = strictPixelDiff(base, roundingNoise);

const edgeRound = { width: base.width, height: base.height, data: new Uint8Array(base.data) };
for (let i = 0; i < edgeRound.data.length; i += 4) {
  const dark = edgeRound.data[i] < 100;
  const value = dark ? edgeRound.data[i] + 5 : Math.max(0, edgeRound.data[i] - 5);
  edgeRound.data[i] = edgeRound.data[i + 1] = edgeRound.data[i + 2] = value;
}
const edge = strictPixelDiff(base, edgeRound);

const shifted = makeRaster(600, 800);
drawTextLike(shifted, 1);
const onePixelShift = strictPixelDiff(base, shifted);

const missingUnderline = makeRaster(600, 800);
drawTextLike(missingUnderline);
fillRect(missingUnderline, 60, 640, 1, 1, [255, 255, 255]);
const underlineBase = makeRaster(600, 800);
drawTextLike(underlineBase);
fillRect(underlineBase, 60, 640, 320, 2, [30, 90, 180]);
const missingLine = strictPixelDiff(underlineBase, missingUnderline);

const wrongColour = makeRaster(600, 800);
drawTextLike(wrongColour);
fillRect(wrongColour, 380, 80, 120, 60, [210, 40, 40]);
const wrongColourOther = makeRaster(600, 800);
drawTextLike(wrongColourOther);
fillRect(wrongColourOther, 380, 80, 120, 60, [40, 110, 210]);
const colourChange = strictPixelDiff(wrongColour, wrongColourOther);

// A lone small glyph disappearing is below a full-page percentage but must still exceed the calibrated floor.
const glyphA = makeRaster(600, 800);
const glyphB = makeRaster(600, 800);
fillRect(glyphA, 60, 740, 12, 14, [20, 20, 20]);
const missingGlyphDiff = strictPixelDiff(glyphA, glyphB);

const controls = [
  { name: 'identical pages', kind: 'positive', expected: 'accept', diff: identical, passed: identical.differentPixels === 0 },
  { name: 'rounding noise within 3 channel levels', kind: 'positive', expected: 'accept', diff: noise, passed: noise.differentPixels === 0 },
  { name: 'edge antialias within 5 channel levels', kind: 'positive', expected: 'accept', diff: edge, passed: edge.differentPixels === 0 },
  { name: 'whole text grid shifted by 1px', kind: 'negative', expected: 'detect', diff: onePixelShift, passed: onePixelShift.differentPct > MIN_VISIBLE_DEFECT_PCT },
  { name: 'missing underline rule', kind: 'negative', expected: 'detect', diff: missingLine, passed: missingLine.differentPct > MIN_VISIBLE_DEFECT_PCT },
  { name: 'wrong colour block', kind: 'negative', expected: 'detect', diff: colourChange, passed: colourChange.differentPct > MIN_VISIBLE_DEFECT_PCT },
  { name: 'missing 12x14 glyph patch', kind: 'negative', expected: 'detect', diff: missingGlyphDiff, passed: missingGlyphDiff.differentPct > MIN_VISIBLE_DEFECT_PCT },
];
const report = {
  schemaVersion: 1,
  policy: 'real-world-visual-v1',
  colorTolerance: VISUAL_COLOR_TOLERANCE,
  minVisibleDefectPct: MIN_VISIBLE_DEFECT_PCT,
  allPassed: controls.every((control) => control.passed),
  controls: controls.map((control) => ({ ...control, diff: { ...control.diff, sha256: sha256(JSON.stringify(control.diff)) } })),
};
mkdirSync(dirname(out), { recursive: true });
writeFileSync(out, JSON.stringify(report, null, 2) + '\n');
console.log(JSON.stringify({ allPassed: report.allPassed, controls: controls.map((c) => ({ name: c.name, passed: c.passed, differentPct: Number((c.diff.differentPct * 100).toFixed(4)) })) }, null, 2));
process.exit(report.allPassed ? 0 : 1);