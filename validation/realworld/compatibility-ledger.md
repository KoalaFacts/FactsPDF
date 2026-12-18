# Real-document compatibility ledger

This is the working ledger for the real HTML/CSS compatibility goal: **strict document-level pass rate >= 90%** on a frozen representative corpus. Feature grammar scores are diagnostics only and never qualify as real compatibility.

## Rules

- A document counts as a strict pass only when every automated check passes **and** `reviews.json` contains a matching independent human page review for the exact source, FactsPDF PDF and Chrome PDF hashes.
- Machine-passing documents are marked `machine-pass, human review pending`; they are not counted in the strict pass numerator.
- Fix work is chosen in ledger order: conversion blockers first, then text/line/pagination fidelity on converted documents, then corpus expansion and holdout verification.
- Every entry is re-measured on the same frozen input and fonts after each change. No comparator threshold is loosened to turn a failure into a pass.

## Current measured state (commit after 67e370d8, report16)

Business-document subset: 5 real SEC Form 8-K exhibits from the most recent filings of Apple, Tesla and Walmart; EDGAR complete-submission wrapper removed, exhibit HTML unchanged; offline font substitutions aligned with the pinned Chromium reference. Evidence: `artifacts/business-corpus/report16/report.json`.

| Order | Document | Conversion | Page count | Text vs Chrome | Line breaks | Visual diff | Status / next action |
| ---: | --- | --- | --- | --- | --- | ---: | --- |
| 1 | Tesla 2026-10-02 earnings exhibit | PDF, 2 pages | 2 / 2 | exact | equal | 5.57% | **machine-pass, human review pending**. First real business document to pass every automated check after quirks-mode line-box fix. Next: independent human page review to enter the strict pass numerator. |
| 2 | Apple 2026-11-02 earnings exhibit | PDF, 7 pages | 7 / 7 | exact | differs | 5.06% | Page count and searchable text now match Chrome after weighted font aliases and working `<hr>` forced breaks. Remaining: one quote paragraph wraps one word earlier; next action on the ledger. |
| 3 | Apple 2026-07-30 earnings exhibit | PDF, 8 pages | 8 / 8 | exact | differs | 4.18% | Page count and searchable text now match Chrome. Remaining: line wrapping in the quoted statement; same next action as order 2. |
| 4 | Walmart settlement notice 2024-10-18 | refused FPDF1202 | - | - | - | - | Real absolutely positioned footer page numbers (non-empty content). Next: positioned block layout inside fixed-height containing blocks. |
| 5 | Walmart settlement notice 2024-10-18 (second exhibit) | refused FPDF1202 | - | - | - | - | Same positioned-footer blocker as order 4. |

Subset totals: conversion **3 / 5 = 60%**; machine pass **1 / 5 = 20%**; strict (human-reviewed) pass **0 / 5 = 0%**.

Public external sample (10 real documents: GNU GPLv3, Creative Commons BY 4.0 legal code, Python documentation, 3 RFCs, 4 SEC filings): conversion 1 / 10; machine pass 0 / 10; strict pass 0 / 10. Evidence: `artifacts/real-corpus/report-final/report.json`.

Combined measured external documents: 15; conversion 4 / 15 = 26.67%; machine pass 1 / 15 = 6.67%; strict pass 0 / 15 = 0%.

## Ordered backlog (one item at a time)

1. **Tesla human review** - inspect both pages against Chrome and record a matching review only if independently accepted; keep machine-pass separate from strict pass until then.
2. **Workiva line wrapping on the Apple quote paragraphs (Apple 2 documents)** - page counts and text now match Chrome; isolate the one-word wrap difference in the quoted statement (measure Chrome vs FactsPDF glyph advances at the boundary), then confirm exact line breaks on both pages.
3. **Positioned footer page numbers (Walmart 2 documents)** - implement painted absolute blocks anchored in fixed-height containing blocks; target: conversion and Chrome page-count match.
4. **Corpus expansion** - evaluate all 12 downloaded SEC exhibits, then add real invoices, statements, agreements and reports to reach a frozen 30-document corpus with dev/holdout split.
5. **Image/long-document conversion blockers** from the public sample - EXIF/Adobe JFIF JPEG, sRGB ICC PNG, external SVG images and raised/configurable input limits.
6. **Holdout and 90% gate** - require >= 90% strict passes on the frozen representative corpus and its holdout before claiming the goal.