# Real-document compatibility ledger

This is the working ledger for the real HTML/CSS compatibility goal: **strict document-level pass rate >= 90%** on a frozen representative corpus. Feature grammar scores are diagnostics only and never qualify as real compatibility.

## Rules

- A document counts as a strict pass only when every automated check passes **and** `reviews.json` contains a matching independent human page review for the exact source, FactsPDF PDF and Chrome PDF hashes.
- Machine-passing documents are marked `machine-pass, human review pending`; they are not counted in the strict pass numerator.
- Fix work is chosen in ledger order: conversion blockers first, then text/line/pagination fidelity on converted documents, then corpus expansion and holdout verification.
- Every entry is re-measured on the same frozen input and fonts after each change. No comparator threshold is loosened to turn a failure into a pass.

## Breadth-first all-downloaded baseline

All 12 downloaded real SEC exhibits measured together (`artifacts/business-corpus/report-all12/report.json`): conversion **5/12 (42%)**, machine pass **3/12 (25%)**, strict pass **0/12**. Refusal frequencies: unsupported valid CSS/layout constructs FPDF1201 x2, input-limit FPDF1001 x2, then FPDF1202 x2 (box length units / legacy attribute), FPDF1103 x1, FPDF1604 x1 missing image. Conversion blockers are now the first priority by frequency, not further single-document precision.

Round 6 (regression repair, all 12 filings rerun): the Round 5 build converted 7/12, not the 9/12 recorded below, because the quirks-mode pixel rule from Round 3 also turned `opacity:1` into `1px` and crashed both Walmart notices. The rule now covers only width, height, horizontal margins and padding, and a rerun converts **9/12 (75%)**: Apple 8 and 7 pages, Coca-Cola 4 and 2, JPMorgan smaller 13, Microsoft 09-02 22, Tesla 10-02 2, Walmart 42 and 188. The refusals are unchanged: JPMorgan large (FPDF1201 mixed hidden cells), Microsoft large (FPDF1202 display), Tesla 10-21 (FPDF1302 line height). These counts are conversions only; the comparison with Chrome was not repeated.

Round 5 (breadth-first image/resource work): downloaded and bound the real EDGAR images for all six image-bearing exhibits (Tesla 33, Microsoft 22, JPMorgan 2+1, Coca-Cola 1+1), raised the CLI image cap to 128 and exposed `--max-image-resources/--max-total-image-bytes`. JPEG validation now accepts standard RGB ICC APP2, XMP APP1, Adobe APP13 and YCbCr APP14 markers. Also accepted legacy font/hr size, hr width/align and recovery-mode rowspan (strict rowspan still fails). Conversion rises from 5/12 to **9/12 (75%)**: Coca-Cola both, Microsoft 09-02 (22 pages), JPMorgan smaller (13 pages) now produce PDFs; remaining refusals are JPMorgan large (mixed hidden cells), Microsoft large (XBRL display inline), Tesla 10-21 (slide image line height). Full tests 9839 passed / 1 skipped.

Round 4: fixed integer `z-index` parsing (AllowLeadingSign rejected every digit) and kept quirks bare-number normalization from touching non-length z-index values; recovery-mode vertical margin:auto now passes the precheck while strict mode keeps FPDF1202. Tesla 10-21 remains at FPDF1604 image binding; Microsoft 6.3MB is next at its XBRL/SVG namespace declaration. Tests 9839 passed / 1 skipped.

Round 3: block vertical `margin:auto` computes to zero, CSS quirks-mode accepts bare nonzero box numbers as CSS pixels after the standards-mode runtime check, and syntax validation defers bare numbers so strict mode still reports FPDF1202. Tesla 10-21 now advances past CSS to FPDF1604 missing image; Microsoft 6.3MB advances past both unit/auto blockers to FPDF1202 `display:inline` on a div. Full tests: 9839 passed / 1 skipped.

Round 2 after accepting table row/group `vertical-align` as Chrome-ignored, approximating vertical margins on inline images, mapping legacy `align` to `text-align`, and exposing CSS budgets (`--max-css-characters/selectors/declarations/match-operations`): seven refusals become five missing-image-resource FPDF1604 (Coca-Cola x2, JPMorgan x2, Microsoft 09-02) plus two box-length-unit FPDF1202 (Microsoft large, Tesla 10-21). No previously converting document regressed; full tests 9839 passed / 1 skipped.

The CLI now exposes positive `--max-input-characters`, `--max-elements`, `--max-depth`, `--max-pages`, `--max-output-bytes` limits and applies the input limit while reading the file. With raised limits the two large exhibitions move past FPDF1001 to their next real blockers: FPDF1205 CSS character budget (JPMorgan 3.4MB) and FPDF1202 box length units (Microsoft 6.3MB).

## Precision budget for long documents

Errors accumulate with page count, so a document-level pass is not enough: long filings must stay within a per-document precision budget.

- Page count error: at most 0.1% (for a 189-page filing, 0 pages; even a 1,000-page filing admits at most 1 page).
- Layout scale error: at most 0.1% (font size, line advance, table width). Walmart's second exhibit is currently about 0.03% off in font scale, which still accumulates into a one-page difference.
- Line breaks and page breaks: exact. No global wrap tolerance is allowed to absorb per-line drift; rounding must be applied at the same CSS-px/LayoutUnit boundary Chrome uses for each glyph, column and baseline.
- Visual strict-difference diagnostic: after exact layout, AA/raster differences should stay in the low per-mille range; page-shift artifacts are never accepted as visual noise.

## Current measured state (report31)

Business-document subset: 5 real SEC Form 8-K exhibits from the most recent filings of Apple, Tesla and Walmart; EDGAR complete-submission wrapper removed, exhibit HTML unchanged; offline font substitutions aligned with the pinned Chromium reference. Evidence: `artifacts/business-corpus/report31/report.json` (large filings use sampled page rasters; text, page count and line checks cover every page; no-@page documents now use matching 594.96x841.92pt paper geometry in CLI and Chrome).

| Order | Document | Conversion | Page count | Text vs Chrome | Line breaks | Visual diff | Status / next action |
| ---: | --- | --- | --- | --- | --- | ---: | --- |
| 1 | Tesla 2026-10-02 earnings exhibit | PDF, 2 pages | 2 / 2 | exact | equal | 5.33% | **machine-pass, human review pending**. First real business document to pass every automated check after quirks-mode line-box fix. Next: independent human page review to enter the strict pass numerator. |
| 2 | Apple 2026-11-02 earnings exhibit | PDF, 7 pages | 7 / 7 | exact | equal | 4.27% | **machine-pass, human review pending**. Proportionally scaled PDF glyph-rounding drift fixed both boundary wraps without loosening narrow table cells. |
| 3 | Apple 2026-07-30 earnings exhibit | PDF, 8 pages | 8 / 8 | exact | equal | 3.57% | **machine-pass, human review pending**. Same fix as order 2. |
| 4 | Walmart settlement notice 2024-10-18 | PDF, 42 pages | 42 / 42 | exact | differs | 6.12% | Searchable text now matches Chrome after fixing footer-page-number line grouping in the validator. Remaining: one justified-list wrap boundary on page 25; an isolated probe of the same paragraph fits the word while the full paginated document wraps, so the next step is instrumenting the cross-page LineWrapper state rather than changing global width tolerance. |
| 5 | Walmart settlement notice 2024-10-18 (second exhibit) | PDF, 188 pages | 188 / 189 | **exact** | differs | 5.77% | **Major progress:** inline-table now receives the parent's text-indent and alignment, table layout right edge is recorded for print overflow, so Chrome-style PrintShrink activates (factor ~0.945). Pages dropped from 204 to 188 vs Chrome 189; one page and text/line differences remain. Next: locate the final page/wrap difference. |

Subset totals: conversion **5 / 5 = 100%**; machine pass **3 / 5 = 60%**; strict (human-reviewed) pass **0 / 5 = 0%**.

Public external sample (10 real documents: GNU GPLv3, Creative Commons BY 4.0 legal code, Python documentation, 3 RFCs, 4 SEC filings): conversion 1 / 10; machine pass 0 / 10; strict pass 0 / 10. Evidence: `artifacts/real-corpus/report-final/report.json`.

Combined measured external documents: 15; conversion 6 / 15 = 40%; machine pass 3 / 15 = 20%; strict pass 0 / 15 = 0%.

## Precision investigation notes

- Walmart second exhibit: Chrome print layout at the real content viewport (697 CSS px) gives body width 681px, inline-table width 681px, table right edge 737px. Engine table width is 681.28px (510.96pt), so the 0.17pt shrink difference is not a whole-pixel table rounding error. Next: reproduce Chrome's print scale calculation directly with a minimal text-indent inline-table probe and compare the PrintShrink ratio at page areas of different widths.
- Whole-CSS-pixel quantization of the expanded shrink layout was rejected: it breaks the existing Chrome-measured 260/350 shrink contract (0.7428571) even though it narrowed Walmart's font scale gap.
- Minimal print-shrink probes with a clean CLI build: both a bare `text-indent:36pt + display:inline-table;width:100%` table and the exact 7.2KB Walmart table reproduce the full document exactly (Chrome font height 13.23646pt, engine 13.24045pt; overflow right 588.9600pt in both probe and Walmart page 94). So the 0.17pt shrink difference is intrinsic to the inline-table box, not document context. An earlier 13.23709pt probe reading came from a stale CLI binary and is discarded. Next: change one inline-table property at a time (text-indent, cell padding, percentage columns, borders) in the minimal probe to find the exact Chrome shrink trigger.
- **Print-shrink precision:** when a browser-recovery page overflows, the print area is snapped to whole CSS pixels before measuring overflow and shrink (698px content width on the 594.96pt A4 geometry). Report31 keeps Apple/Tesla machine-passing, makes Walmart second exhibit searchable text match Chrome exactly, reduces its visual difference 6.15% -> 5.77%, and keeps it at 188/189 pages. Full tests: 9842 passed / 1 skipped.
- **Resolved font-size mystery:** Chrome's PDF serializer writes font sizes in CSS pixels truncated to two decimals (`14pt -> 18.66px`, while `12pt -> 16px`). The earlier 0.17pt "PrintShrink" difference was mostly this serialization rounding, not table width. Quirks-mode PDF output now applies the same truncation: Walmart page-1 heading height is 13.23572pt vs Chrome 13.23646pt (0.00074pt error, down from 0.004pt) and width 461.74pt vs 461.68pt (0.06pt, down from 0.23pt). Visual difference improved 6.19% -> 6.15%. Layout wrapping still happens before PDF serialization, so the 188/189 page difference remains for the next step.
- Walmart second exhibit residual after print-area snapping: first line difference is page 5 paragraph `...opioids and CSA-related issues.` FactsPDF justifies the line ending `CSA-related` and puts `issues.` alone on the next baseline (45.18pt wide), pushing the page-3 footer to a new page and leaving a 188/189 page difference. Extracting that exact div (including trailing spaces) into an isolated probe does not reproduce the wrap, so the trigger is layout context (inline padding/first-line indent or page continuation state), not word width alone. Next: instrument LineWrapper capacity/fit at this paragraph in the full document.
- Walmart first exhibit: justified page-25 wrap cannot be fixed with a global tolerance; 0.83pt keeps page 7 correct but still wraps page 25, while 1.05pt fixes page 25 and wrongly fits `demand` on page 7. Needs per-glyph LayoutUnit advance rounding.

## Ordered backlog (one item at a time)

1. **Independent human review of Tesla and both Apple documents** - inspect every page against Chrome and record matching reviews in `reviews.json` only if independently accepted; three machine-pass documents are now ready for review and none are counted as strict passes yet.
2. **Walmart long-document pagination and text order** - first document now matches 42/42 pages but text order/line breaks differ; second produces 204 pages vs Chrome 189 and text/line differences. Diagnose footer flex item pagination, table row splitting and line reconstruction on real settlement HTML.
3. **Expand the frozen corpus** - evaluate all 12 downloaded SEC exhibits and add invoices, statements, agreements and reports.
4. **Corpus expansion** - evaluate all 12 downloaded SEC exhibits, then add real invoices, statements, agreements and reports to reach a frozen 30-document corpus with dev/holdout split.
5. **Image/long-document conversion blockers** from the public sample - EXIF/Adobe JFIF JPEG, sRGB ICC PNG, external SVG images and raised/configurable input limits.
6. **Holdout and 90% gate** - require >= 90% strict passes on the frozen representative corpus and its holdout before claiming the goal.