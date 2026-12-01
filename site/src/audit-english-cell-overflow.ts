import { englishAudit as prior } from './audit-english-compat-site-batch56.ts';

if (prior.length !== 1046) throw new Error('Reconcile the previous English layer first.');
export const sourceDigest = '9c472c21e0cd459d5b9ddd27daff5c5b60b936cbe38895af096beeb64ddecef2';

// [first position, first position in the prior layer, length] of each run of unchanged strings.
const runs: ReadonlyArray<readonly [number, number, number]> = [
  [0, 0, 366], [367, 367, 228], [596, 596, 450],
];
const changes: ReadonlyArray<readonly [number, string]> = [
  [366, "overflow:scroll and overflowing auto outside table cells (which paint scrollbars in Chrome) fail FPDF1201; overflow-clip-margin is ignored on overflow:hidden per spec and rejects percentages or non-block clip targets (FPDF1202); td/th clip their content to the padding box on every page fragment (auto and scroll like hidden), where overflow-clip-margin fails FPDF1201; overflow other than visible on inline-block and other inline-level boxes fails FPDF1201, and on other non-block elements it changes no output."],
  [595, "Numeric column-span, column-fill:balance-all and groove/ridge/inset/outset column rules fail FPDF1202; nested multi-column, columns on p/h/lists/tables, non-direct-child spanners, forced breaks inside columns, overflowing fixed-height columns, spanners combined with fixed height/max-height, and intrinsic width sizing of multi-column containers fail FPDF1201; content that overflows a fixed-height box in balanced columns fails FPDF1302; column properties on flex/grid containers ignore harmlessly per Chrome; excessive draw commands fail FPDF1401."],
];

const layer: string[] = new Array(1046);
for (const [to, from, length] of runs)
  for (let offset = 0; offset < length; offset++) layer[to + offset] = prior[from + offset];
for (const [position, text] of changes) layer[position] = text;
export const englishAudit: readonly string[] = Object.freeze(layer);
for (let position = 0; position < englishAudit.length; position++)
  if (!englishAudit[position]) throw new Error('Incomplete English audit layer.');
