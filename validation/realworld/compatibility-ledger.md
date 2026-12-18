# Real-document compatibility ledger

This is the working ledger for the real HTML/CSS compatibility goal: **strict document-level pass rate >= 90%** on a frozen representative corpus. Feature grammar scores are diagnostics only and never qualify as real compatibility.

## Rules

- A document counts as a strict pass only when every automated check passes **and** `reviews.json` contains a matching independent human page review for the exact source, FactsPDF PDF and Chrome PDF hashes.
- Machine-passing documents are marked `machine-pass, human review pending`; they are not counted in the strict pass numerator.
- Fix work is chosen in ledger order: conversion blockers first, then text/line/pagination fidelity on converted documents, then corpus expansion and holdout verification.
- Every entry is re-measured on the same frozen input and fonts after each change. No comparator threshold is loosened to turn a failure into a pass.

## Current measured state (report21)

Business-document subset: 5 real SEC Form 8-K exhibits from the most recent filings of Apple, Tesla and Walmart; EDGAR complete-submission wrapper removed, exhibit HTML unchanged; offline font substitutions aligned with the pinned Chromium reference. Evidence: `artifacts/business-corpus/report21/report.json`.

| Order | Document | Conversion | Page count | Text vs Chrome | Line breaks | Visual diff | Status / next action |
| ---: | --- | --- | --- | --- | --- | ---: | --- |
| 1 | Tesla 2026-10-02 earnings exhibit | PDF, 2 pages | 2 / 2 | exact | equal | 5.57% | **machine-pass, human review pending**. First real business document to pass every automated check after quirks-mode line-box fix. Next: independent human page review to enter the strict pass numerator. |
| 2 | Apple 2026-11-02 earnings exhibit | PDF, 7 pages | 7 / 7 | exact | equal | 4.52% | **machine-pass, human review pending**. Proportionally scaled PDF glyph-rounding drift fixed both boundary wraps without loosening narrow table cells. |
| 3 | Apple 2026-07-30 earnings exhibit | PDF, 8 pages | 8 / 8 | exact | equal | 3.79% | **machine-pass, human review pending**. Same fix as order 2. |
| 4 | Walmart settlement notice 2024-10-18 | refused FPDF1202 | - | - | - | - | Real absolutely positioned footer page numbers (non-empty content). Next: positioned block layout inside fixed-height containing blocks. |
| 5 | Walmart settlement notice 2024-10-18 (second exhibit) | refused FPDF1202 | - | - | - | - | Same positioned-footer blocker as order 4. |

Subset totals: conversion **3 / 5 = 60%**; machine pass **3 / 5 = 60%**; strict (human-reviewed) pass **0 / 5 = 0%**.

Public external sample (10 real documents: GNU GPLv3, Creative Commons BY 4.0 legal code, Python documentation, 3 RFCs, 4 SEC filings): conversion 1 / 10; machine pass 0 / 10; strict pass 0 / 10. Evidence: `artifacts/real-corpus/report-final/report.json`.

Combined measured external documents: 15; conversion 4 / 15 = 26.67%; machine pass 3 / 15 = 20%; strict pass 0 / 15 = 0%.

## Ordered backlog (one item at a time)

1. **Independent human review of Tesla and both Apple documents** - inspect every page against Chrome and record matching reviews in `reviews.json` only if independently accepted; three machine-pass documents are now ready for review and none are counted as strict passes yet.
2. **Positioned footer page numbers (Walmart 2 documents)** - implement painted absolute blocks anchored in fixed-height containing blocks; target: conversion and Chrome page-count match, taking the business subset to 5/5 conversion.
3. **Expand the frozen corpus** - evaluate all 12 downloaded SEC exhibits and add invoices, statements, agreements and reports.
4. **Corpus expansion** - evaluate all 12 downloaded SEC exhibits, then add real invoices, statements, agreements and reports to reach a frozen 30-document corpus with dev/holdout split.
5. **Image/long-document conversion blockers** from the public sample - EXIF/Adobe JFIF JPEG, sRGB ICC PNG, external SVG images and raised/configurable input limits.
6. **Holdout and 90% gate** - require >= 90% strict passes on the frozen representative corpus and its holdout before claiming the goal.