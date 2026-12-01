import { englishAudit as prior } from './audit-english-cell-overflow.ts';

if (prior.length !== 1046) throw new Error('Reconcile the previous English layer first.');
export const sourceDigest = '916b0fd9091433ac2d1d0f76318f2cfbfc3620ed83048b74c6ed78344d8e851e';

// [first position, first position in the prior layer, length] of each run of unchanged strings.
const runs: ReadonlyArray<readonly [number, number, number]> = [
  [0, 0, 583], [584, 584, 3], [588, 588, 1], [590, 590, 456],
];
const changes: ReadonlyArray<readonly [number, string]> = [
  [583, "gap shorthand (also under its legacy name grid-gap) sets row-gap and column-gap (normal, non-negative lengths, percentages or em/rem, 1 or 2 values): inserts gaps in flex, grid and (via column-gap) multi-column containers; no effect elsewhere."],
  [587, "row-gap at a page break is dropped, as in Chrome; the legacy name grid-row-gap is the same property; negative values, auto and invalid values fail FPDF1202."],
  [589, "The legacy name grid-column-gap is the same property. Negative values, auto and invalid values fail FPDF1202."],
];

const layer: string[] = new Array(1046);
for (const [to, from, length] of runs)
  for (let offset = 0; offset < length; offset++) layer[to + offset] = prior[from + offset];
for (const [position, text] of changes) layer[position] = text;
export const englishAudit: readonly string[] = Object.freeze(layer);
for (let position = 0; position < englishAudit.length; position++)
  if (!englishAudit[position]) throw new Error('Incomplete English audit layer.');
