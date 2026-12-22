import { mkdirSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { VISIBLE_DEFECT_PIXELS, comparatorSha256, fillRect, isVisibleDefect, makeRaster, pageDefects } from './visual.ts';
import { REVIEW_POLICY } from './model.ts';

const args = process.argv.slice(2);
function option(name: string, fallback: string): string {
  const index = args.indexOf(name);
  return index >= 0 && index + 1 < args.length ? args[index + 1] : fallback;
}
const root = resolve(import.meta.dirname, '../..');
const out = resolve(root, option('--out', 'artifacts/real-validation/calibration.json'));

type Page = ReturnType<typeof makeRaster>;
type Colour = [number, number, number];
const INK: Colour = [32, 36, 42];

function page(draw?: (raster: Page) => void, shiftX = 0, shiftY = 0): Page {
  const raster = makeRaster(600, 800);
  for (let line = 0; line < 12; line++) {
    for (let word = 0; word < 7; word++) {
      const x = 60 + word * 68 + shiftX;
      const y = 80 + line * 42 + shiftY;
      fillRect(raster, x, y, 48, 3, INK);
      fillRect(raster, x, y + 6, 39, 3, INK);
      fillRect(raster, x + 8, y + 12, 30, 3, INK);
    }
  }
  draw?.(raster);
  return raster;
}
function rule(y: number, height: number, colour: Colour): (raster: Page) => void {
  return (raster) => fillRect(raster, 60, y, 480, height, colour);
}
function header(divider?: Colour): (raster: Page) => void {
  return (raster) => {
    fillRect(raster, 60, 640, 480, 50, [51, 51, 51]);
    if (divider) fillRect(raster, 300, 640, 1, 50, divider);
  };
}
/** A 1pt rule or panel border whose dots or dashes are `on` pixels long with gaps of `off` pixels. */
function broken(on: number, off: number, colour: Colour): (raster: Page) => void {
  return (raster) => { for (let x = 60; x < 540; x += on + off) fillRect(raster, x, 640, on, 2, colour); };
}
function panel(border: (raster: Page) => void): (raster: Page) => void {
  return (raster) => { fillRect(raster, 60, 640, 480, 80, [241, 245, 249]); border(raster); };
}
const PALE: Colour = [203, 213, 225];
const noisy = page();
for (let i = 0; i < noisy.data.length; i++) if (i % 4 !== 3) noisy.data[i] = Math.max(0, Math.min(255, noisy.data[i] + (i % 2 ? 3 : -3)));

const accept: [string, Page, Page][] = [
  ['identical pages', page(), page()],
  ['rounding noise within 3 channel levels', page(), noisy],
  ['whole page moved by 1pt (2px)', page(), page(undefined, 0, 2)],
  ['hairline antialiased over two pixel rows', page(rule(640, 1, [0, 0, 0])), page(rule(640, 2, [128, 128, 128]))],
  ['faint seam between two dark table cells', page(header()), page(header([102, 102, 102]))],
];
const detect: [string, Page, Page][] = [
  ['whole page moved by 1.5pt (3px)', page(), page(undefined, 0, 3)],
  ['whole page moved sideways by 1.5pt (3px)', page(), page(undefined, 3)],
  ['missing underline', page(rule(640, 2, [30, 90, 180])), page()],
  ['missing pale hairline', page(rule(640, 1, [200, 200, 200])), page()],
  ['rule drawn 18pt lower', page(rule(640, 2, [128, 128, 128])), page(rule(676, 2, [128, 128, 128]))],
  ['wrong colour block', page((r) => fillRect(r, 380, 640, 120, 60, [210, 40, 40])), page((r) => fillRect(r, 380, 640, 120, 60, [40, 110, 210]))],
  ['missing white line between two dark table cells', page(header([255, 255, 255])), page(header())],
  ['dotted rule drawn solid', page(broken(2, 2, INK)), page(rule(640, 2, INK))],
  ['pale dashed rule drawn solid', page(broken(5, 3, PALE)), page(rule(640, 2, PALE))],
  ['dashed panel border drawn solid', page(panel(broken(5, 3, PALE))), page(panel(rule(640, 2, PALE)))],
  ['rule at half its thickness', page(rule(640, 2, INK)), page(rule(640, 1, INK))],
  ['paler rule', page(rule(640, 2, [18, 59, 93])), page(rule(640, 2, [138, 154, 168]))],
  ['missing 3x3 bullet', page((r) => fillRect(r, 60, 740, 3, 3, INK)), page()],
];
const controls = [
  ...accept.map(([name, a, b]) => ({ name, expected: 'accept', defects: pageDefects(a, b), passed: !isVisibleDefect(pageDefects(a, b)) })),
  ...detect.map(([name, a, b]) => ({ name, expected: 'detect', defects: pageDefects(a, b), passed: isVisibleDefect(pageDefects(a, b)) })),
];
const report = {
  schemaVersion: 2,
  policy: REVIEW_POLICY,
  comparatorSha256: comparatorSha256(),
  visibleDefectPixels: VISIBLE_DEFECT_PIXELS,
  allPassed: controls.every((control) => control.passed),
  controls,
};
mkdirSync(dirname(out), { recursive: true });
writeFileSync(out, JSON.stringify(report, null, 2) + '\n');
console.log(JSON.stringify(report, null, 2));
process.exit(report.allPassed ? 0 : 1);
