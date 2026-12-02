# Measured Compatibility, Step 2 (Grammar Generator and Baseline) Implementation Plan

**Goal:** Generate deterministic, complete specification-grammar cases covering CSS properties, at-rules, selectors, functions, HTML elements/attributes, and Unicode writing systems, run them through the pinned container judge across 16 shards inside the 30-minute cold budget, and gate merges on a sharded `compat/baseline/`.

**Architecture:** `tools/compat-render/grammar/` reads pinned specification packages (`@webref/css`, `@webref/elements`, `html-element-attributes`) and `css-tree`'s definition syntax parser to generate a sorted, content-hashed case suite and `GrammarManifest` (including `notGenerated`). `tools/compat-render/run.ts` gains `--suite project|grammar` while keeping `tests/compat/` intact and unmixed. `tools/compat-render/baseline.ts` writes and checks sharded baselines under `compat/baseline/` using outcome precedence `same > refused > differs > timeout > crash` and explicit `compat/regressions.json`.

**Tech Stack:** TypeScript on Node 24, `@webref/css@8.8.1`, `@webref/elements@2.9.2`, `css-tree@3.2.1`, `html-element-attributes@3.5.0`, Playwright `1.64.0`, `pdfjs-dist` `6.4.299`, DejaVu + pinned OFL-1.1 Noto script fonts, .NET 10, GitHub Actions (`mcr.microsoft.com/playwright:v1.64.0-noble`).

**Spec:** [2026-12-01-measured-compatibility-design.md](../specs/2026-12-01-measured-compatibility-design.md), sections 1, 3, 4, 7 and step 2 of section 8. Step 3 (WPT importer and baseline) and Step 4 (report and Can I Render site) follow after Step 2 lands.

## Global Constraints

- No `.mjs` or `.mts`; TypeScript run by Node 24 with types stripped.
- No changes under `src/` or `site/` in the generator PRs. Any engine `crash` or `timeout` uncovered by the first grammar baseline run is fixed in its own dedicated engine PR first.
- FactsPDF runs untagged (`WithTaggedPdf(false)`) and non-strict (`WithStrict(false)`).
- Existing `tests/compat/` cases remain unchanged and are never mixed into `compat/baseline/`.
- No network during a run; all packages, font files, and workflow actions are pinned to exact versions / digests.
- Uniform thinning rule if total grammar cases exceed budget (~25,000–35,000 cases so ~25,000 remain for Step 3 within the 60,000-case budget): cap pairwise combinations uniformly (`MAX_COMBINATIONS_PER_PROPERTY`) while never dropping alternatives or shared contexts; record the exact rule in `manifest.json`.
- Outcome rank: `same` (4) > `refused` (3) > `differs` (2) > `timeout` (1) > `crash` (0). `crash`, `timeout`, and `> 0.1%` `no judge` always fail CI.
- Baselines come strictly from the reference Playwright Linux container.
- No personal names, personal paths, or AI attribution in any file, commit, or PR.

## Budget Allocation (from Step 1 Hosted CI Measurement)

- Step 1 hosted CI cold throughput: `207.6 cases/min/shard` (`0.289 s/case`; `~3m` fixed workflow overhead).
- Step 2 grammar target: `<= 35,000` cases (leaving `>= 25,000` for Step 3 WPT inside the 60,000-case ceiling), running across **16 shards** (`compat-render-grammar.yml`, `matrix.shard: 1..16`) so both Step 2 (`~10–13 min`) and full 60,000-case Step 2+3 (`~18–25 min`) stay under 30 minutes cold and `~5 min` warm.

## File Structure

| File / Folder | Responsibility |
|---|---|
| `tools/compat-render/grammar/fonts.ts`, `assets/` | Pinned Noto script font registry and deterministic `sample.png` image fixture |
| `tools/compat-render/grammar/expand.ts`, `expand.test.ts` | `@webref/css` loader and `css-tree` value-definition expander into alternatives |
| `tools/compat-render/grammar/contexts.ts`, `css-cases.ts`, `css-cases.test.ts` | Fixed context templates, opposite-value baselines, CSS property case builder |
| `tools/compat-render/grammar/{atrules,selectors,functions,html,scripts,generate}.ts` | Non-property grammar generators, writing-system script cases, manifest & suite entry point |
| `tools/compat-render/grammar/generate.test.ts` | Determinism, uniqueness, budget, and coverage tests across all grammar areas |
| `tools/compat-render/run.ts` | `--suite project\|grammar`, per-case resource binding, `support.json` via Chromium `CSS.supports()` |
| `tools/compat-render/baseline.ts`, `baseline.test.ts` | Sharded `compat/baseline/` read/write and monotonic regression gate |
| `compat/baseline/`, `compat/regressions.json` | Container-generated Step 2 baseline outcomes and manifest + approved regressions list |
| `.github/workflows/compat-render-grammar.yml` | 16-shard pinned-container grammar CI workflow checking baseline & merge-base regressions |

---

## Delivery Split

- **PR 1 (`compat/step-2-part-1`, Tasks 1–5):** Plan, pinned packages/fonts, complete grammar generator, `--suite grammar` runner, `baseline.ts` regression gate, and container smoke tests. Zero `src/` or `compat/baseline/` changes yet.
- **(Engine PRs if needed):** Any `crash` or `timeout` revealed during the first full grammar run in the reference container is fixed in its own small `src/` PR before generating `compat/baseline/`.
- **PR 2 (`compat/step-2-part-2`, Tasks 6–8):** Container-generated `compat/baseline/`, `.github/workflows/compat-render-grammar.yml` (16 shards, cold & warm verification + throwaway regression gate proof), and updated documentation (`docs/compatibility-site.md`, `docs/development.md`, `docs/mvp-roadmap.md`).

---

### Task 1: Plan, Pinned Grammar Packages, and Noto Script Fonts
- Pin `@webref/css@8.8.1`, `@webref/elements@2.9.2`, `css-tree@3.2.1`, `html-element-attributes@3.5.0` and OFL-1.1 `@fontsource/noto-sans*` script font packages in `tools/compat-render/package.json`.
- Verify every selected `.woff2` script font loads cleanly in `FactsPDF.CompatHost` via `WithFontResource` / `@font-face`.

### Task 2: CSS Property Grammar Expander (`grammar/expand.ts`, `expand.test.ts`)
- Expand every `@webref/css` property's `syntax` via `css-tree` `definitionSyntax.parse` into deterministic `Alternative[]` (own values, bounded pairwise combinations, one `generic` alternative) plus explicit `notGenerated` entries for unexpandable properties/tokens.

### Task 3: Fixed Contexts and CSS Property Cases (`grammar/contexts.ts`, `grammar/css-cases.ts`)
- Build shared template contexts (`block`, `inline`, `flex-container`, `flex-item`, `grid-container`, `grid-item`, `table`, `table-cell`, `list-item`, `multicol`, `replaced`, `page`, `inherited`, `overridden`, `page-break`), automatic opposite-baseline rules when testing initial/no-op values, and control pages removing the single declaration under test.

### Task 4: Non-Property Generators, Writing Systems, and Manifest (`grammar/{atrules,selectors,functions,html,scripts,generate}.ts`)
- Generate at-rule, selector, function, HTML element/attribute, and Unicode script cases with control pages, merge into sorted unique `Case[]` + `GrammarManifest`, and verify total count stays within Step 2's budget (`<= 35,000`).

### Task 5: Runner Extension and Sharded Baseline Gate (`run.ts`, `baseline.ts`, `baseline.test.ts`)
- Support `--suite grammar` (including Chromium `CSS.supports()` evaluation on shard 1 for `support.json`) and area-sharded `compat/baseline/` read/write + regression checks (`same > refused > differs > timeout > crash`).

### Task 6: First Container Baseline Run and Crash/Timeout Triage
- Run the full Step 2 grammar suite in `mcr.microsoft.com/playwright:v1.64.0-noble` (`--network=none`). Fix any engine `crash` or `timeout` in separate prerequisite PRs before finalizing the baseline.

### Task 7: Sharded Baseline & Regression Gate Workflow
- Commit container-generated `compat/baseline/` and empty `compat/regressions.json`; add `.github/workflows/compat-render-grammar.yml` with 16 shards and per-shard caches.

### Task 8: Hosted Cold/Warm Run, Throwaway Regression Proof, Codex Review, and Docs
- Verify hosted CI cold & warm runs (under 30 minutes cold), prove the regression gate catches an unapproved `same -> refused/differs` change and rejects unused `compat/regressions.json` entries on a throwaway commit then revert, answer Codex review, and update docs + `docs/mvp-roadmap.md`.
