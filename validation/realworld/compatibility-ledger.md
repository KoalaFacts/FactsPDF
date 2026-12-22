# Real-document compatibility ledger

The working ledger for the goal in the [corpus guide](README.md): at least 90% of business documents drawn like Chrome. Grammar feature scores are diagnostics only.

## Rules

- A document passes only when every check passes on every page. Refused documents count as failures.
- Fix work is chosen by how many documents it turns into passes, not by feature score.
- Every entry is measured again on the same frozen input and fonts after each change. No comparator limit is loosened to turn a failure into a pass.
- All documents below were used to tune the engine or the checker, so they are development data. None of them can count as holdout.

## Current measured state (page comparison v2, engine at 63d0d34a)

| Set | Documents | Converted | Drawn like Chrome |
| --- | ---: | ---: | ---: |
| SEC exhibits | 12 | 9 | **0** |
| Public documents | 10 | 1 | **0** |
| Seed regression | 5 | 5 | **2** |

The first version of the checker passed three of the SEC exhibits (Tesla 10-02 and both Apple exhibits). It did not look at line positions, rules or images, and all three have visible differences. The numbers dropped because the check got stricter; the engine did not change.

| Document | Pages (FactsPDF / Chrome) | First thing that differs |
| --- | --- | --- |
| Apple 2026-07-30 | 8 / 8 | A line is 1.07pt off on page 3; a rule is displaced on page 4 |
| Apple 2026-11-02 | 7 / 7 | A line is 1.12pt off and borders are shifted on page 3; page 6 differs |
| Coca-Cola 2026-11-23 | 4 / 4 | Text and line breaks |
| Coca-Cola 2026-12-14 | 2 / 2 | Table rows are 3.00pt off on page 2 (`vertical-align` on `tr` is ignored) |
| JPMorgan 2026-10-13, smaller | 13 / 12 | Page count, text and line breaks (`rowspan` is ignored) |
| JPMorgan 2026-10-13, large | refused | FPDF1201 |
| Microsoft 2026-09-02 | 22 / 22 | Text and line breaks |
| Microsoft 2026-10-28 | refused | FPDF1202, inline XBRL |
| Tesla 2026-10-02 | 2 / 2 | A line is 2.15pt off on page 1 |
| Tesla 2026-10-21 | refused | FPDF1302 |
| Walmart 2024-10-18 | 42 / 42 | Line breaks |
| Walmart 2024-10-18, second exhibit | 188 / 189 | Page count and line breaks |
| RFC 2119 | 3 / 3 | Line breaks |
| The other 9 public documents | refused | FPDF1602 x4, FPDF1103 x2, FPDF1001 x2, FPDF1201 x1 |
| Seed agreement | 2 / 2 | Passes |
| Seed invoice | 1 / 1 | Passes |
| Seed statement | 2 / 2 | A line is 1.25pt off on page 1 |
| Seed feature audit | 1 / 1 | Visible differences on page 1 |
| Seed project status | 2 / 2 | Line breaks |

## Ordered backlog (one item at a time)

"Documents" counts the SEC and public documents an item affects, out of 22. Most have more than one problem, so fixing one item does not always make them pass.

1. **Build the business corpus**: about 100 invoices, statements, contracts and reports, with a holdout that is never used for tuning. Its failures reorder this list.
2. **Seed documents**: the statement, project status and feature audit are the closest to the target population.
3. **`vertical-align` on `tr`** is ignored without a diagnostic, also in strict mode (2 documents).
4. **`rowspan`** is ignored in recovery mode (3 documents).
5. **RFC pages**: `pre` starts 5px off, and links to empty elements are refused (3 documents).
6. **Line-fit precision** at the wrap boundary (3 documents); see the investigation notes.
7. **Oversized images**: scaling and pagination (2 documents).
8. **Image formats**: SVG, PNG with an ICC profile, some JPEG files (4 documents).
9. **Inline XBRL** (4 documents): only SEC filings need it, so it comes last.

## Precision budget for long documents

Errors accumulate with page count, so a document-level pass is not enough: long filings must stay within a per-document precision budget.

- Page count error: at most 0.1% (for a 189-page filing, 0 pages; even a 1,000-page filing admits at most 1 page).
- Layout scale error: at most 0.1% (font size, line advance, table width). Walmart's second exhibit is currently about 0.03% off in font scale, which still accumulates into a one-page difference.
- Line breaks and page breaks: exact. No global wrap tolerance is allowed to absorb per-line drift; rounding must be applied at the same CSS-px/LayoutUnit boundary Chrome uses for each glyph, column and baseline.

## Precision investigation notes

- Walmart second exhibit: Chrome print layout at the real content viewport (697 CSS px) gives body width 681px, inline-table width 681px, table right edge 737px. Engine table width is 681.28px (510.96pt), so the 0.17pt shrink difference is not a whole-pixel table rounding error. Next: reproduce Chrome's print scale calculation directly with a minimal text-indent inline-table probe and compare the PrintShrink ratio at page areas of different widths.
- Whole-CSS-pixel quantization of the expanded shrink layout was rejected: it breaks the existing Chrome-measured 260/350 shrink contract (0.7428571) even though it narrowed Walmart's font scale gap.
- Minimal print-shrink probes with a clean CLI build: both a bare `text-indent:36pt + display:inline-table;width:100%` table and the exact 7.2KB Walmart table reproduce the full document exactly (Chrome font height 13.23646pt, engine 13.24045pt; overflow right 588.9600pt in both probe and Walmart page 94). So the 0.17pt shrink difference is intrinsic to the inline-table box, not document context. An earlier 13.23709pt probe reading came from a stale CLI binary and is discarded. Next: change one inline-table property at a time (text-indent, cell padding, percentage columns, borders) in the minimal probe to find the exact Chrome shrink trigger.
- **Print-shrink precision:** when a browser-recovery page overflows, the print area is snapped to whole CSS pixels before measuring overflow and shrink (698px content width on the 594.96pt A4 geometry). Report31 keeps Apple/Tesla machine-passing, makes Walmart second exhibit searchable text match Chrome exactly, reduces its visual difference 6.15% -> 5.77%, and keeps it at 188/189 pages. Full tests: 9842 passed / 1 skipped.
- **Resolved font-size mystery:** Chrome's PDF serializer writes font sizes in CSS pixels truncated to two decimals (`14pt -> 18.66px`, while `12pt -> 16px`). The earlier 0.17pt "PrintShrink" difference was mostly this serialization rounding, not table width. Quirks-mode PDF output now applies the same truncation: Walmart page-1 heading height is 13.23572pt vs Chrome 13.23646pt (0.00074pt error, down from 0.004pt) and width 461.74pt vs 461.68pt (0.06pt, down from 0.23pt). Visual difference improved 6.19% -> 6.15%. Layout wrapping still happens before PDF serialization, so the 188/189 page difference remains for the next step.
- Walmart second exhibit residual after print-area snapping: first line difference is page 5 paragraph `...opioids and CSA-related issues.` FactsPDF justifies the line ending `CSA-related` and puts `issues.` alone on the next baseline (45.18pt wide), pushing the page-3 footer to a new page and leaving a 188/189 page difference. Extracting that exact div (including trailing spaces) into an isolated probe does not reproduce the wrap, so the trigger is layout context (inline padding/first-line indent or page continuation state), not word width alone. Next: instrument LineWrapper capacity/fit at this paragraph in the full document.
- Walmart first exhibit: justified page-25 wrap cannot be fixed with a global tolerance; 0.83pt keeps page 7 correct but still wraps page 25, while 1.05pt fixes page 25 and wrongly fits `demand` on page 7. Needs per-glyph LayoutUnit advance rounding.

## Conversion history

These rounds were measured with the first version of the checker. "Machine pass" there does not mean drawn like Chrome.

Round 6 (regression repair, all 12 filings rerun): the Round 5 build converted 7/12, not the 9/12 recorded below, because the quirks-mode pixel rule from Round 3 also turned `opacity:1` into `1px` and crashed both Walmart notices. The rule now covers only width, height, horizontal margins and padding, and a rerun converts **9/12 (75%)**: Apple 8 and 7 pages, Coca-Cola 4 and 2, JPMorgan smaller 13, Microsoft 09-02 22, Tesla 10-02 2, Walmart 42 and 188. The refusals are unchanged: JPMorgan large (FPDF1201 mixed hidden cells), Microsoft large (FPDF1202 display), Tesla 10-21 (FPDF1302 line height). These counts are conversions only; the comparison with Chrome was not repeated.

Round 5 (breadth-first image/resource work): downloaded and bound the real EDGAR images for all six image-bearing exhibits (Tesla 33, Microsoft 22, JPMorgan 2+1, Coca-Cola 1+1), raised the CLI image cap to 128 and exposed `--max-image-resources/--max-total-image-bytes`. JPEG validation now accepts standard RGB ICC APP2, XMP APP1, Adobe APP13 and YCbCr APP14 markers. Also accepted legacy font/hr size, hr width/align and recovery-mode rowspan (strict rowspan still fails). Conversion rises from 5/12 to **9/12 (75%)**: Coca-Cola both, Microsoft 09-02 (22 pages), JPMorgan smaller (13 pages) now produce PDFs; remaining refusals are JPMorgan large (mixed hidden cells), Microsoft large (XBRL display inline), Tesla 10-21 (slide image line height). Full tests 9839 passed / 1 skipped.

Round 4: fixed integer `z-index` parsing (AllowLeadingSign rejected every digit) and kept quirks bare-number normalization from touching non-length z-index values; recovery-mode vertical margin:auto now passes the precheck while strict mode keeps FPDF1202. Tesla 10-21 remains at FPDF1604 image binding; Microsoft 6.3MB is next at its XBRL/SVG namespace declaration. Tests 9839 passed / 1 skipped.

Round 3: block vertical `margin:auto` computes to zero, CSS quirks-mode accepts bare nonzero box numbers as CSS pixels after the standards-mode runtime check, and syntax validation defers bare numbers so strict mode still reports FPDF1202. Tesla 10-21 now advances past CSS to FPDF1604 missing image; Microsoft 6.3MB advances past both unit/auto blockers to FPDF1202 `display:inline` on a div. Full tests: 9839 passed / 1 skipped.

Round 2 after accepting table row/group `vertical-align` as Chrome-ignored, approximating vertical margins on inline images, mapping legacy `align` to `text-align`, and exposing CSS budgets (`--max-css-characters/selectors/declarations/match-operations`): seven refusals become five missing-image-resource FPDF1604 (Coca-Cola x2, JPMorgan x2, Microsoft 09-02) plus two box-length-unit FPDF1202 (Microsoft large, Tesla 10-21). No previously converting document regressed; full tests 9839 passed / 1 skipped.

The CLI now exposes positive `--max-input-characters`, `--max-elements`, `--max-depth`, `--max-pages`, `--max-output-bytes` limits and applies the input limit while reading the file. With raised limits the two large exhibitions move past FPDF1001 to their next real blockers: FPDF1205 CSS character budget (JPMorgan 3.4MB) and FPDF1202 box length units (Microsoft 6.3MB).
