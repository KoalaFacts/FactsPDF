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
function broken(on: number, off: number, colour: Colour, y = 640): (raster: Page) => void {
  return (raster) => { for (let x = 60; x < 540; x += on + off) fillRect(raster, x, y, on, 2, colour); };
}
function panel(border: (raster: Page) => void): (raster: Page) => void {
  return (raster) => { fillRect(raster, 60, 640, 480, 80, [241, 245, 249]); border(raster); };
}
function onDark(line: (raster: Page) => void): (raster: Page) => void {
  return (raster) => { fillRect(raster, 60, 610, 480, 60, [18, 59, 93]); line(raster); };
}
/** Heavy text just above the rule, so the tile holds far more text than rule. */
function underlined(line: (raster: Page) => void): (raster: Page) => void {
  return (raster) => { for (let x = 60; x < 540; x += 7) fillRect(raster, x, 78, 4, 16, INK); line(raster); };
}
const PALE: Colour = [203, 213, 225];
/** Dashes, a pale border and a rule, each antialiased over the two pixel rows it falls between. */
function details(down = 0): (raster: Page) => void {
  const mix = (colour: Colour, share: number): Colour => colour.map((value) => Math.round(255 - (255 - value) * share)) as Colour;
  return (raster) => {
    for (const [y, colour] of [[620, INK], [660, PALE], [700, [138, 154, 168]]] as [number, Colour][]) {
      for (let x = 60; x < 540; x += y === 620 ? 60 : 480) {
        const width = y === 620 ? 14 : 480;
        fillRect(raster, x, y, width, 1, mix(colour, 1 - down));
        fillRect(raster, x, y + 1, width, 1, mix(colour, down));
      }
    }
  };
}
/** Dashes 1.4 pixels thick over two pixel rows, as Chrome (89, 89) and FactsPDF (105, 95) draw the same hyphen. */
function hyphens(upper: number, lower: number): (raster: Page) => void {
  return (raster) => {
    for (let y = 620; y < 740; y += 20) {
      fillRect(raster, 300, y, 7, 1, [upper, upper, upper]);
      fillRect(raster, 300, y + 1, 7, 1, [lower, lower, lower]);
    }
  };
}
const noisy = page();
for (let i = 0; i < noisy.data.length; i++) if (i % 4 !== 3) noisy.data[i] = Math.max(0, Math.min(255, noisy.data[i] + (i % 2 ? 3 : -3)));

const accept: [string, Page, Page][] = [
  ['identical pages', page(), page()],
  ['rounding noise within 3 channel levels', page(), noisy],
  ['whole page moved by 1pt (2px)', page(), page(undefined, 0, 2)],
  ['hairline antialiased over two pixel rows', page(rule(640, 1, [0, 0, 0])), page(rule(640, 2, [128, 128, 128]))],
  ['faint seam between two dark table cells', page(header()), page(header([102, 102, 102]))],
  ['page of dashes and rules moved by a third of a pixel', page(details()), page(details(1 / 3))],
  ['hyphens drawn slightly paler by another PDF writer', page(hyphens(89, 89)), page(hyphens(105, 95))],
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
  ['dotted underline drawn solid under text', page(underlined(broken(2, 2, INK, 98))), page(underlined(rule(98, 2, INK)))],
  ['mid-tone dotted rule on a dark fill drawn solid', page(onDark(broken(2, 2, [91, 127, 157]))), page(onDark(rule(640, 2, [91, 127, 157])))],
  ['rule at half its thickness', page(rule(640, 2, INK)), page(rule(640, 1, INK))],
  ['fill of a slightly different colour', page((r) => fillRect(r, 60, 640, 480, 60, [241, 245, 249])), page((r) => fillRect(r, 60, 640, 480, 60, [235, 239, 243]))],
  ['grey rule drawn black, antialiased over two pixel rows', page((r) => { fillRect(r, 60, 640, 60, 1, [136, 136, 136]); fillRect(r, 60, 641, 60, 1, [196, 196, 196]); }),
    page((r) => { fillRect(r, 60, 640, 60, 1, [0, 0, 0]); fillRect(r, 60, 641, 60, 1, [128, 128, 128]); })],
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
