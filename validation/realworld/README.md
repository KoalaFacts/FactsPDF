# Real-world document validation

This directory contains the independent, document-level validation track for FactsPDF. It deliberately does **not** use the grammar feature score (`site` `scorePct`) or the WPT baseline approvals.

## What the report means

A document is counted as passed only when all machine checks pass **and** a matching independent human review exists for the exact source, FactsPDF PDF and Chrome reference PDF hashes. The primary metric of a representative corpus is:

```text
real-world document pass rate = passed documents / corpus documents
```

Machine-pass documents without a review stay `needs-human-review` and are not counted as passes. Refused, unreadable, text-different and line-break-different documents are failures with explicit reasons.

The committed corpus is a **seed regression corpus**, not a representative production sample. Its `machinePassRate` is useful for development and calibration; it must not be quoted as the real-world compatibility rate.

## Checks performed for each complete HTML document

1. Build the real `FactsPDF.Cli` and run it on the document with declared fonts and CLI options.
2. Verify the emitted file is a complete PDF and parse it independently with PDF.js.
3. Print the same input with pinned Chromium using the same font files, page size, margins and print background.
4. Check page count equality.
5. Check every source word/number token is present in the searchable PDF, and searchable PDF text equals the Chrome reference text (layout whitespace ignored). Token presence avoids treating browser-generated list markers or PDF table-cell reading order as source content.
6. Reconstruct visual PDF lines from glyph coordinates and compare line breaks page by page against the Chrome reference (paint order, text-stroke passes and emphasis marks are not allowed to scramble line comparison).
7. Check declared ordered content patterns (for example invoice numbers and amounts).
8. Compare rasters with the calibrated strict comparator: colour tolerance 8 and no spatial-shift tolerance; visual difference is diagnostic and every page needs human review.
9. Save PDFs, per-page PNGs and hashes for review.

The comparator calibration lives in `tools/realworld-validate/calibrate.ts`. Positive controls (identical pages, rounding noise, edge rounding) must produce zero differences; negative controls (1px shift, missing underline, wrong colour, missing glyph) must exceed the calibrated visible-defect floor.

## Corpus format

A corpus is a manifest JSON file plus optional `reviews.json` and case files. Use `--corpus /path/to/manifest.json` to validate a private or desensitized corpus without committing it here.

```json
{
  "schemaVersion": 1,
  "kind": "representative-sample",
  "name": "Invoices and statements — November 2026",
  "cases": [{
    "id": "invoice-1048",
    "title": "Service invoice",
    "category": "invoice",
    "split": "holdout",
    "source": "cases/invoice-1048/source.html",
    "description": "Why this document is in the corpus",
    "fonts": [{
      "family": "DejaVu Sans",
      "path": "tools/compat-render/node_modules/dejavu-fonts-ttf/ttf/DejaVuSans.ttf",
      "weight": 400,
      "style": "normal"
    }],
    "cliArgs": ["--subset-fonts"],
    "referenceCss": "",
    "orderedPatterns": ["INV-1048", "1,735.44"]
  }]
}
```

- `kind` is `seed-regression`, `public-real-sample` (verbatim external public documents) or `representative-sample` (audited production distribution).
- `split` is `dev` or `holdout`. Tune against `dev`; run `holdout` only for acceptance and do not change the holdout to make a feature pass.
- Paths are relative to the repository root. `source` may point to any complete document, including user-provided templates outside the repository.
- `fonts` are registered on the CLI as `--font-face` and injected into the Chrome reference as matching `@font-face` resources. Set `defaultFontRoles: true` only when the document has no `font-family` CSS and should use those faces as CLI defaults.
- `referenceCss` is browser-only normalization for a documented limitation (for example a historical example without `font-family`). It is never sent to FactsPDF.
- `orderedPatterns` are regular expressions that must occur in the searchable PDF in order.
- `expectedTextFile` overrides visible source text extraction when browser-generated content (for example `::before`) is expected. It does not bypass the Chrome text comparison.

Global thresholds are not per-case. Changing the harness, comparator or calibration is a separate reviewed change; a feature PR must not loosen them.

## Human review ledger

`reviews.json` beside the manifest records independent page-by-page visual review:

```json
{
  "schemaVersion": 1,
  "reviews": {
    "invoice-1048": [{
      "sourceSha256": "…",
      "factsPdfSha256": "…",
      "chromePdfSha256": "…",
      "reviewer": "Independent reviewer",
      "date": "2026-11-04",
      "verdict": "pass",
      "notes": "All pages inspected side by side; no clipping, overlap or missing content."
    }]
  }
}
```

The hashes are in the generated `report.json`. A changed input or PDF invalidates an old review automatically. Review every page pair under `cases/<id>/factspdf-pages` and `cases/<id>/chrome-pages`.

## Reproduce

```sh
dotnet publish src/FactsPDF.Cli/FactsPDF.Cli.csproj -c Release -r linux-x64 --self-contained -o artifacts/real-validation/cli
node tools/realworld-validate/calibrate.ts --out artifacts/real-validation/calibration.json
node --test tools/realworld-validate/model.test.ts

podman run --rm -v "${PWD}:/repo" -w /repo mcr.microsoft.com/playwright:v1.64.0-noble \
  bash -lc 'node tools/realworld-validate/run.ts --cli artifacts/real-validation/cli/FactsPDF.Cli --out artifacts/real-validation/latest'
```

Outputs are `report.json`, `index.html` (side-by-side page evidence), and per-case PDFs and PNGs. The runner also accepts `--only <text>` for focused development runs, but acceptance reports must run the full corpus.

## Reaching the 90% target

90% is only claimed on a frozen `representative-sample` corpus when at least 90% of documents have a matching human pass, every machine-passing document has been reviewed, and the regression seed has no regressions. A high `seed-regression` machine pass rate or the grammar feature score is never reported as real-world compatibility.