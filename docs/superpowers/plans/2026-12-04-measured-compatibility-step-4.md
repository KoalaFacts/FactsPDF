# Measured Compatibility Step 4: Computed Report and Can I Render

> **Design spec:** [Measured compatibility design](../specs/2026-12-01-measured-compatibility-design.md) (§5 Status and score, §6 Can I Render, owner decisions #1–#5).
> **Prerequisites:** Step 1 (`#427`), Step 2 (`#428`, `#429`, `#430`), and Step 3 (`#431`, `#433`, `#432`) are merged in `main`.

## Goals

1. Compute every support status, pass rate, overall score, WPT summary, and failure grouping mechanically from the committed container baselines (`compat/baseline/` and `compat/baseline/wpt/`).
2. Publish rendered page PNGs (`chrome-*.png`, `factspdf-*.png`) for differing grammar cases on `main` runs so Can I Render can display side-by-side visual comparisons `[view]`, while WPT cases link directly to the pinned upstream commit `f86e0e67567fc204f9576937a6be62be508fd87b`.
3. Move the 36 non-renderable records (`runtime.*` and `pdf.*`) to a separate *Product* section backed only by verified repository test/workflow paths (zero hand-written scope/limitation prose). Keep existing `tests/compat/` project cases separate and uncounted.
4. Remove hand-written compatibility data, prose translations, and legacy update scripts (the former compatibility.json snapshot, audit-english.ts, diagnostic-english.ts, update-records.ts, and `checkStatuses` in `tools/compat-render/gaps.ts` / `tools/compat-render/merge.ts`).
5. Update the Purity-based Can I Render static site (`site/`) and `.github/workflows/compatibility-pages.yml` to build from computed `data/report.json`, preserving bilingual UI (`en` default, `zh` option), deep links, theme contrast, accessibility, and strict post-deploy verification.

## Architecture Decisions

### `report.json` (`schemaVersion: 2`)

Computed deterministically by `tools/compat-render/report.ts` using only Node 24 built-in modules (`node:fs`, `node:path`, `node:url`, `node:crypto`) so `site/` builds without needing compat-render's `node_modules`:

- **Feature universe**: All features in `compat/baseline/manifest.json` (`1,362` features) plus any `notGenerated` entries absent from `manifest.features` that have non-inert WPT tests (`3` functions: `function.filter()`, `function.palette-mix()`, `function.shape()` -> `1,365` total).
- **Support and printed effect**: Exact key lookup `${featureId}` and `${featureId}::${altId}` in `compat/baseline/support.json` (preserving pseudo-elements containing `::`, defaulting to `true` for areas without `CSS.supports()` queries). A feature has a printed effect (`inScore: true`) when `supported && (hasNonInertGrammar || hasNonInertWpt)`. Features without a printed effect (`no-effect`) are excluded from the score and listed with their count.
- **Pass rate and score**: For each alternative (including `generic` as one alternative), alternative pass rate = `same(non-inert) / total(non-inert)`. Feature `passRate` = mean across alternatives with at least one non-inert case (`0` for `unverified` features that have non-inert WPT or acceptance without non-inert grammar cases). `summary.score` = mean of `passRate` across all `inScore` features.
- **Status rules**:
  - `full`: every grammar case (both counted and inert) is `same` without `blocked` or `ignored`, `totalCounted > 0`, every Chromium-accepted alternative has at least one case, zero `notGenerated` entries match the feature, and zero attached WPT cases have `outcome !== 'same'`.
  - `partial`: `inScore`, not `full`, and at least one counted grammar case is `same`.
  - `none`: `inScore`, `totalCounted > 0`, and zero counted grammar cases are `same`.
  - `unverified`: `inScore` and `totalCounted === 0`.
  - `no-effect`: not in score (unsupported or all cases inert).
- **WPT attachment**: Matches `wpt/manifest.json` `byFeature` entries case-insensitively against grammar feature keys (handling `function.rotatex()` -> `function.rotateX()` etc.). WPT never enters `summary.score` or feature `passRate`; it only blocks `full`, adds printed-effect evidence, and appears alongside `summary.score` (`wpt.passRate`, `wpt.nonInertSame`, `wpt.shareRun`) plus per-spec breakdowns (`wptSpecs`).

### Differing Grammar Page PNGs

- `tools/compat-render/png.ts` provides a zero-dependency RGBA PNG encoder (`encodePng`).
- On `push` runs (when `--no-differs` is omitted), `tools/compat-render/run.ts` writes `chrome-1.png`..`chrome-N.png`, `factspdf-1.png`..`factspdf-M.png`, and `meta.json` inside each `differs/<caseKey>/` directory.
- `report.ts` accepts an optional `--differs <dir>` flag to attach available `{ chrome, factspdf }` page counts to differing grammar cases.

## Delivery Split

- **PR 1 (`compat/step-4-part-1`, merged as PR `#434` at `1016ff80`):** Step 4 plan, pure-Node PNG encoder (`tools/compat-render/png.ts` + `tools/compat-render/png.test.ts`), differing page PNG export in `tools/compat-render/run.ts`, verified Product catalog (`compat/product.json` covering the 36 `runtime.*` and `pdf.*` items), pure-Node computed report generator (`tools/compat-render/report.ts` + `tools/compat-render/report.test.ts`), and 6 cold-run WPT `no judge` outcome sync (`47189865507`).
- **PR 2 (`compat/step-4-part-2`):** Remove `checkStatuses` and the hand-written compatibility JSON read from `tools/compat-render/gaps.ts` and `tools/compat-render/merge.ts`; delete the legacy snapshot JSON, translation tables, and update script; rewrite `site/` UI, model, validation, and unit/Playwright suites around computed `data/report.json` (`schemaVersion: 2`) and differ PNGs; wire `.github/workflows/compatibility-pages.yml` to build `data/report.json` and fetch `compat-grammar-differs`; update repository docs and skills.
