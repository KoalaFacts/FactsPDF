---
name: verify-factspdf
description: How to exercise FactsPDF for real (CLI and Pdf.Write() SDK rendering examples/*.html into PDFs), which evidence to capture per feature area, and what looks green here but proves nothing.
---

# Verify FactsPDF

The real boundary is the CLI (`src/FactsPDF.Cli`) and the `Pdf.Write()` SDK
(`src/FactsPDF/Pdf.cs`) turning `examples/*.html` into PDF bytes. Evidence is
exit codes, the CLI's `Wrote N page(s), B bytes.` line or its `FPDF####` error,
byte parity against `main`, and rendered pages rasterised and looked at.

## Setup
- .NET 11 SDK: `curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 11.0 --install-dir ~/.dotnet`,
  then `export DOTNET_ROOT=$HOME/.dotnet PATH=$HOME/.dotnet:$PATH`. Without
  `DOTNET_ROOT` the built apphost `FactsPDF.Cli` exits 131 ("You must install .NET"). The tests
  also run on `net8.0`, `net9.0` and `net10.0` (the CLI's target); add each runtime with
  `--channel 8.0 --runtime dotnet`, then `9.0` and `10.0`.
- Build: `dotnet build src/FactsPDF.Cli -c Release`; run
  `src/FactsPDF.Cli/bin/Release/net10.0/FactsPDF.Cli <in.html> <out.pdf> [options]` (`--help` lists them).
- Fonts: Latin `/usr/share/fonts/truetype/dejavu/DejaVuSans*.ttf`. Chinese examples need a
  static TrueType font; the system only has collections, so extract one:
  `python3 -c "from fontTools.ttLib import TTCollection; TTCollection('/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc').fonts[0].save('zh.ttf')"`.
  Bold/italic text needs its own chain (`--font-bold`, `--font-italic`, `--font-bold-italic`), else FPDF1507.
- Images: `python3 scripts/png_fixtures.py --output <dir>`, then
  `--image logo=<dir>/brand-mark.png --image chart=<dir>/rgb.png --image quality-chart=<dir>/rgba.png`.
- On Windows the CLI is `FactsPDF.Cli.exe`. After `npm ci` in
  `tools/compat-render`, `node tools/compat-render/install-fonts.ts` installs DejaVu for
  the current user; pass the file to parity with `--font <path.ttf>`,
  because its default is a Linux path.
- Look at pages: `pdftoppm -r 40 -png -f 1 -l 1 out.pdf page` and open the PNG.

## Feature map
Areas follow the compatibility suite areas in `compat/baseline/manifest.json` and
`compat/product.json`. Find the rows a change touches, render their examples before
and after, and run the listed tests. Examples marked "fonts" need DejaVu and `zh.ttf`.
The exact contract, including which values fail with which `FPDF` code, lives in the
tests and in `docs/css-stylesheets.md`; do not copy it here.

Filter tests with `dotnet test tests/FactsPDF.Tests -c Release -f net10.0 --filter "FullyQualifiedName~NameTests"`.
A filter that selects 0 tests proves nothing.

| Area | Code entry points | Examples to render | Tests to start from | Also check |
| --- | --- | --- | --- | --- |
| HTML elements | `HtmlDocumentReader.cs`, `HtmlTokens.cs`, `DocumentModel.cs`, `BlockLayout.cs`, `ListLayout.cs`, `Tables/`, `Svg/`, `Css/UserAgentStyleSheet.cs` | `examples/first-document.html`; `examples/lists-report.html` (fonts); `examples/css-visual/svg-inline.html` | `UaDefaultsTests`, `UserAgentStyleSheetTests`, `InlineSvgTests`, and the `*ElementTests` of the element | tables, pagination, list markers; element defaults against Chrome with `python3 scripts/ua_defaults_browser_differential.py` |
| HTML attributes and parsing | `HtmlDocumentReader.cs`, `HtmlTokens.cs`, the `MaxInputCharacters`, `MaxElements` and `MaxDepth` limits | `examples/report-display-visibility.html` | `ConversionTests`, `EarlyDepthLimitTests`, and the `*AttributeTests` of the attribute | FPDF1001 to 1003 at the limits; CSS attribute selectors |
| CSS properties | `InlineCss.cs`, `Css/`, `BlockLayout.cs`, `FlexLayout.cs`, `GridLayout.cs` | `examples/stylesheet-document.html` (fonts, `--subset-fonts`) | `InitialValueNoOpTests`, `InteractionOnlyCssTests`, `LegacyPrefixAliasTests`, `FlexLayoutTests` | every `report-*` example, through parity |
| CSS values | `Css/` (colours, lengths, keywords), `PdfAlphaStates.cs` | `examples/report-hsl-colours.html` | `TranslucentColourTests` | colours visible in the raster; opaque colours keep their PDF bytes |
| Selectors and syntax | `CssSyntax/`, `Css/` stylesheets, the CSS budgets (FPDF1205) | `examples/report-attribute-operators.html`; `examples/report-custom-properties.html` equals its `-oracle` file | `SelectorMatchingTests`, `StructuralPseudoClassTests`, `CustomPropertyTests`, `EarlyCssDepthLimitTests`, `EarlyCssNodeLimitTests`, `EarlyCssSelectorLimitTests`, `EarlyCssDeclarationLimitTests` | cascade order, `!important`; a flood past a limit stops early with bounded memory |
| Text, language and fonts | `TextLayout.cs`, `TextLines.cs`, `TextShaping.cs`, `Fonts/`, `FontRoles.cs`, `UnicodePdfSerializer.cs` | `examples/unicode-document.html`, `examples/tables-report.html` (all four font chains, `--subset-fonts`) | `FontShorthandTests`, `WordBreakTests`, `TextErrorLocationTests`, `ChromePlatformMetricsTests` | Chinese, bold and italic visible in the raster; subsetting, wrapping, decorations; text height with `--chrome-platform` |
| Integration and platform | `Pdf.cs`, `Api.cs`, CLI `CliApplication.cs`, `probes/browser-wasm` | `examples/png-brand-report.html` with `--image` | `OutputCancellationTests`, `ConversionTests`, `SpanCompatibilityTests` | AOT and wasm trimming (CI jobs); `net8.0` to `net11.0` as `docs/development.md` describes |
| Pagination and PDF | `PdfSerializer.cs`, `PdfBuffer.cs`, `PageFurniture*.cs`, `PageMarginLayout.cs`, `HeadingKeep.cs`, `Css/CssPageRules.cs` | `examples/report-section-page-breaks.html`; `examples/report-table-kept-rows.html`; `examples/quick-start.html --page-furniture examples/business-page-furniture.json --font DejaVuSans.ttf` | `CssPageRuleTests`, `TableRowBreakInsideTests`, `TableRowSpanTests`, `OrphansWidowsTests` | page numbers, header and footer text, margins |

## Gate
Before merging, run the steps that cover what the change touches, with the test
classes of its feature-map rows, and parity for any change under `src/`. Hosted CI
runs the rest. Run every step for a risky change and before a release.

**Wait for the pull request's Linux and Windows CI to pass before merging.** macOS jobs may be checked after the
merge when their queue is long. A red check is only acceptable when `main` fails the same way or the job never got a
runner: rerun the second kind (`gh run rerun <run> --failed`), name both in the pull request, and fix the first kind
instead of leaving it for the next pull request.

1. Build every csproj except `examples/first-use` in Release with warnings as errors:
   `for p in $(git ls-files '*.csproj' | grep -v examples/first-use); do dotnet build "$p" -c Release -warnaserror; done`.
2. `dotnet test tests/FactsPDF.Tests -c Release` (includes the CLI tests).
3. Byte parity against `main`: `node scripts/parity.ts` (Node 24; defaults `--base origin/main`).
   Expect `N/N runs identical` (every `examples/*.html` × 3 option sets) unless the PR explains an intended difference; a known kind
   (`expectedKinds` in `scripts/parity.ts`) is declared with `--expect <kind>` locally and a `Parity-Expect: <kind>`
   trailer on the PR head commit for CI.
4. Docs: `node --test scripts/check-docs.test.ts && node scripts/check-docs.ts`.
5. `site/` data changes: `cd site && npm test && npm run validate`.
6. A change to what converts or how it prints moves the three compatibility gates, and they stay red on `main`
   until the same PR syncs them:
   - Run the Can I Render cases in the reference container before pushing (about 15 minutes) and remove from
     `tests/compat/known-gaps.json` every case the merge step reports as `now the same as Chrome`:
     `dotnet publish tools/FactsPDF.CompatHost -c Release -r linux-x64 --self-contained -o artifacts/compat-host`, then inside
     `mcr.microsoft.com/playwright:v1.64.0-noble`:
     `node tools/compat-render/run.ts --host artifacts/compat-host/FactsPDF.CompatHost --store artifacts/cir/store --out artifacts/cir/shard-1 --shard 1/1 && node tools/compat-render/merge.ts artifacts/cir/shard-1`.
   - The grammar and WPT baselines may only come from the CI container. Push, wait for the two baseline workflows of
     the PR, run `node tools/compat-render/sync-baseline.ts`, and push the files it copies. If `main` moved a baseline
     in the meantime, merge `main` and do it again: the gate compares every case exactly.
   - The gate and the sync script list first the cases that got worse. Fix them; a case that has to get worse needs an
     entry in `compat/regressions.json` with the reason, after comparing its page with Chrome's. An entry that
     `main` already has is spent and approves nothing: replace the old entries with the PR's own.

## Traps
- Most examples exit 3 under default options (missing CJK font or image). In parity that is
  expected and compared; a change that turns exit 3 into 0 or the reverse is a behaviour change.
- Parity compares bytes; a comments-only `src/` change is identical by construction, but run it anyway.
- Allocation tests (`AllocationBudgetTests`) only go down; a green run after raising a budget proves nothing.
- By-type allocation profiles: an `EventListener` on `GCAllocationTick` receives no events inside the NUnit test host in this environment (the runtime source is enabled, nothing arrives). Run it in a throwaway console app (outside the repo) that references `src/FactsPDF/FactsPDF.csproj` and converts through the public `Pdf.Write()` API, with `AllocationAmount64` summed per `TypeName` over about 100 warm conversions.
- `dotnet test --no-build` after editing code runs the old build.
- The `.ttc` fonts on the system are rejected; only a static `.ttf` counts as a supplied font.
- Hosted CI may stay queued for long periods. The local gate is no substitute for it: wait before merging.
- WPT `.xht` and `.xhtml` cases reach Chromium as XML. The harness gives the engine the HTML reading of the same file
  (`xhtmlAsHtml`); a difference on such a case can still come from other XML-only syntax, not from layout.
- A real-document mini sample that names a font such as Helvetica is not comparing like with like: only the corpus
  manifests alias named families for Chromium. Use a generic family in hand-written samples.
- Chrome's PDF does not hold an ideal Gaussian for a blurred shadow. Read the image objects of Chrome's own PDF
  (size, filter, placement) before modelling a raster effect.
- A real template without a doctype is laid out by Chrome in quirks mode, and a hand-written sample with a doctype
  will not reproduce its differences. Check the first bytes of the source before bisecting its CSS, and keep the
  sample doctype-less too.
- A layout change that moves content in an existing example fails parity until its kind is declared: add the kind
  to `scripts/parity.ts` (with a test) and a `Parity-Expect: <kind>` trailer to the commit message.
