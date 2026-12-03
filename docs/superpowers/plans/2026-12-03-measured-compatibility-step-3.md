# Measured Compatibility, Step 3 (WPT Importer and Baseline) Implementation Plan

**Goal:** Fetch and import every renderable static Web Platform Test (WPT) from `css/` and the rendering parts of `html/` at pinned commit `f86e0e67567fc204f9576937a6be62be508fd87b`, bind local images, stylesheets, `@font-face` resources, and WPT's `Ahem` font without vendoring WPT or calling the network during rendering, measure Chromium inertness, and gate merges on a sharded container baseline alongside Step 2's grammar suite.

**Architecture:** `tools/compat-render/wpt/` handles pinned sparse shallow checkout (`fetch.ts`), deterministic test discovery and the eight mechanical exclusion rules (`import.ts`), spec `<link rel=help>` feature mapping (`features.ts`), and local stylesheet/image/font resource discovery plus author-CSS stripping for Chromium inert checks (`resources.ts`). `tools/compat-render/run.ts` adds `--suite wpt --wpt <dir>`, serves documents with their natural path and A4 36pt default page geometry matching FactsPDF, mounts WPT's `Ahem.ttf` in Fontconfig and `FactsPDF.CompatHost`, and passes Chromium-only stripped-author-CSS renders into `judge.ts` for inert detection. `tools/compat-render/baseline.ts` extends sharded baseline checks with `--suite wpt` and suite-scoped regression filtering.

**Tech Stack:** TypeScript on Node 24, WPT commit `f86e0e67567fc204f9576937a6be62be508fd87b` (3-Clause BSD, fetched in CI and gitignored locally via `.wpt-checkout/`), `Ahem.ttf`, Playwright `1.64.0`, `pdfjs-dist` `6.4.299`, DejaVu + pinned environment, .NET 10, GitHub Actions (`mcr.microsoft.com/playwright:v1.64.0-noble`).

**Spec:** [2026-12-01-measured-compatibility-design.md](../specs/2026-12-01-measured-compatibility-design.md), sections 1, 2, 3, 4, 7 and step 3 of section 8. Step 4 (computed `report.json` and Can I Render site update) follows after Step 3 lands.

## Global Constraints

- Never vendor WPT files in git; `.wpt-checkout/` is gitignored locally and WPT is fetched by commit hash in CI.
- No `.mjs` or `.mts`; TypeScript run by Node 24 with types stripped.
- No changes under `src/` or `site/` in the WPT importer PRs. Any engine `crash` or `timeout` uncovered by the first full container WPT run is fixed in its own dedicated engine PR first.
- FactsPDF runs untagged (`WithTaggedPdf(false)`) and non-strict (`WithStrict(false)`), without modifying `tools/compat-render/fonts.json` or grammar/project caches.
- No network during rendering; resource resolution reads only local files inside the pinned WPT checkout.
- No personal names, personal paths, or AI attribution in any file, commit, or PR.

## Mechanical Exclusions and Classification

Two-pass discovery across `css/`, `html/rendering/`, `html/semantics/`, `html/syntax/`, `html/obsolete/`, and `html/the-xhtml-syntax/`:
1. Collect every `<link rel=match>` / `<link rel=mismatch>` reference target and skip standalone reference/support files.
2. Exclude deterministically with counted reasons in `WptManifest.excluded`: `crash`, `manual`, `testharness`, `server-substitution`, `javascript`, `embedded-or-media`, `animation`, and `scrollbars`.
3. Classify remaining renderable tests into `reftest`, `print-reftest`, and `visual`, map `<link rel=help>` anchors to feature IDs, strip WPT-only harness links (`match`, `mismatch`, `reviewer`) uniformly for both engines, serve A4 / `0.5in` (`36pt`) default print geometry in Chromium to match FactsPDF, and generate a Chromium-only stripped-author-CSS control markup for inert detection.

## Delivery Split

- **PR 1 (`compat/step-3-part-1`, merged as PR `#431`):** `.gitignore` exclusion, Step 3 plan, `tools/compat-render/wpt/` modules (`pin.ts`, `fetch.ts`, `features.ts`, `resources.ts`, `import.ts`), Ahem isolated Fontconfig loading (`environment.ts`), safe resource binding in `tools/FactsPDF.CompatHost/Renderer.cs`, Chromium WPT page routing & A4 default print options (`chromium.ts`), Chromium-only inert judging (`judge.ts`, `run.ts`), `--suite wpt` baseline sharding & regression filtering (`baseline.ts`), unit tests, real `f86e0e67` dry-run verification, and local smoke run. Zero `src/`, `site/`, or baseline commits.
- **Engine fix PR (`fix/wpt-crashes`, merged as PR `#433`):** Fixed the 6 container crashes surfaced by initial WPT run `47080993920` (explicitly rejecting `::before`/`::after` on list containers with `FPDF1201` and `@page` `var()` declarations with `FPDF1202` before finalizing the WPT baseline).
- **PR 2 (`compat/step-3-part-2`, PR `#432`):** 16-shard container WPT workflow (`.github/workflows/compat-render-wpt.yml`), bounded page-by-page rasterization in `tools/compat-render/chromium.ts`, container-generated WPT sharded baseline (`compat/baseline/wpt/` from run `47093758848`), warm verification (run `47100101137`), throwaway regression gate proof (run `47102159333`, reverted), and updated documentation.
