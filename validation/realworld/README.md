# Real-world document validation

This directory contains the independent, document-level validation track for FactsPDF. It deliberately does **not** use the grammar feature score (`site` `scorePct`) or the WPT baseline approvals.

## What the report means

```text
real-world compatibility rate = documents drawn like Chrome / all documents
```

A document counts as drawn like Chrome (`passed`) only when every check below passes on every page. A refused conversion counts against the rate, exactly like a wrong page. There is no averaging: one misplaced table on page 40 fails the document.

The rate is reported with its 95% range (Wilson interval), because a small corpus proves little: 11 of 12 passing documents still allow a true rate anywhere from 65% to 99%.

| Corpus `kind` | What the rate means |
| --- | --- |
| `representative-sample` | Real-world compatibility. Only `holdout` documents are scored |
| `public-real-sample`, `seed-regression` | A development measurement over all documents. Never quote it as real-world compatibility |

The committed corpus is a seed regression corpus. The target population is business documents: invoices, statements, contracts and business reports. SEC filings are a stress test and do not decide the target.

## Checks performed for each complete HTML document

1. Run the real `FactsPDF.Cli` on the document with its declared fonts and options.
2. Check that the output is a complete PDF that PDF.js can read.
3. Print the same input with pinned Chromium, using the same fonts, page size and margins. Whatever an `@page` rule leaves out comes from the CLI defaults, A4 with 36pt margins.
4. The page counts are equal.
5. Every word and number of the source is in the searchable PDF text, unless Chrome does not print it either, and the text equals Chrome's (layout whitespace ignored).
6. Every line holds the same text as in Chrome, page by page.
7. Every line starts, ends and sits within 1pt of its place in Chrome.
8. The same text is italic, judged by font name and slant. Slanting barely moves ink, so the page comparison cannot see it.
9. Declared ordered content (invoice numbers, amounts) is present in order.
10. Every page looks the same. Pages are drawn at 144 dpi and compared for solid areas that differ, for ink that only one page has, for places with more or less ink than in Chrome, and for unbroken rules that are dotted or dashed on the other page. Both pages are drawn 0.01 pixels to the right and down, because the PDF reader rounds image edges to whole pixels and an edge exactly between two would fall to either side. This catches wrong lines, borders, backgrounds and images, which the text checks cannot see.

A document that already failed another check gets only a sample of six pages compared, as evidence.

### What the page comparison misses

- Moves of up to 1pt and glyph antialiasing, on purpose. A whole page that sits one CSS pixel (0.75pt) off passes.
- The faint line a PDF reader draws where two filled areas meet inside a pixel. Its place depends on sub-pixel position, and Chrome's own PDFs show it too. A real divider of 0.5pt or less that is just as faint (at most a quarter of the way from the fill to white) looks the same and is missed too.
- Small marks: a dot smaller than about 3 by 3 pixels, corner radii of up to 4pt on small boxes, the shape of a list bullet, and the dots of a rule shorter than 16pt or struck through text.
- Small differences in strength: a rule about a quarter thicker or paler, more when it runs through dense text, a fill that differs by up to 4 of 255 colour levels, and thin strokes such as hyphens up to a tenth of their contrast paler, which is how two PDF writers draw the same dash.
- One short word or amount that loses its bold weight while keeping its width, loses its strike-through, or is set at the wrong superscript size.

The comparison can also reject a page that looks right. When 19 PDFs were moved by up to 1pt in ten directions, 18 of 530 page pairs were reported. Eight of these come from a page background that moved off the paper edge, the others mostly from faint lines between dark cells. This lowers the rate, never raises it.

`tools/realworld-validate/calibrate.ts` holds the controls for these limits: differences that must be accepted and defects that must be found. A report cannot prove the target without a passing calibration of the same comparison code.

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
- `cliArgs` cannot hold `--page-size`, `--landscape` or `--margin`, because the Chrome reference would not get them. Declare the page with an `@page` rule.
- `referenceCss` is browser-only normalization for a documented limitation (for example a historical example without `font-family`). It is never sent to FactsPDF.
- `orderedPatterns` are regular expressions that must occur in the searchable PDF in order.
- `expectedTextFile` overrides visible source text extraction when browser-generated content (for example `::before`) is expected. It does not bypass the Chrome text comparison.

Global thresholds are not per-case. Changing the harness, comparator or calibration is a separate reviewed change; a feature PR must not loosen them.

## Human audit

People do not decide which documents pass. They check how often the machine accepts a wrong page. The report picks up to 20 passing documents by hash, so nobody chooses them, and lists them under `summary.rate.audit.sample`. A reviewer compares every page of those documents and records the verdict in `reviews.json` beside the manifest:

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

The hashes are in the generated `report.json`. PDF hashes leave out the creation time, so printing the same document again keeps its review, while any change to the input or a page drops it. A `fail` verdict turns the document into a failure and blocks the target claim until the comparator is fixed.

## Reproduce

```sh
dotnet publish src/FactsPDF.Cli/FactsPDF.Cli.csproj -c Release -r linux-x64 --self-contained -o artifacts/real-validation/cli
node tools/realworld-validate/calibrate.ts --out artifacts/real-validation/calibration.json
node --test tools/realworld-validate/*.test.ts

podman run --rm -v "${PWD}:/repo" -w /repo mcr.microsoft.com/playwright:v1.64.0-noble \
  bash -lc 'node tools/realworld-validate/run.ts --cli artifacts/real-validation/cli/FactsPDF.Cli --out artifacts/real-validation/latest'
```

Outputs are `report.json`, `index.html` (side-by-side page evidence), and per-case PDFs and PNGs. The runner also accepts `--only <text>` for focused development runs, but acceptance reports must run the full corpus.

When a document converts but a line is out of place, list every line of both PDFs side by side to find where the two part. A shift that starts at one line and stays constant below it points at the block just above that line:

```sh
node tools/realworld-validate/lines.ts <out>/cases/<id>/factspdf.pdf <out>/cases/<id>/chrome.pdf
```

## Reaching the 90% target

The report sets `summary.rate.targetProven` only when all of these hold; otherwise `notProvenBecause` lists what is missing:

- the corpus is a `representative-sample` and all of it ran;
- the lower end of the 95% range over the holdout documents is at least 90%, which takes about 96 of 100 documents;
- the page comparator has a passing calibration;
- the whole audit sample is reviewed and no reviewer rejected a document.
