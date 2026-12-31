# Instructions for coding agents

These rules apply to every automated contributor (Codex, Claude and others)
working in this repository.

## Licensing — do not change or restate

- FactsPDF is licensed by **Koala Facts Trading Pty Ltd** under the Apache
  License 2.0 (`LICENSE.md`), with paid commercial support offered separately
  (`COMMERCIAL.md`). Do not describe engine changes as having to be published.
- Do not change the licence, and do not edit `LICENSE.md`, `LICENSING.md` or
  `COMMERCIAL.md`, unless the owner asks for it in the task.
- Do not add licence, distribution, approval or legal disclaimers to feature
  notes, PR descriptions or docs. One line linking to `LICENSING.md` is enough
  where licensing is relevant.

## Documentation — where a new feature goes

- `README.md` is the front door and the NuGet package page. **Never add a
  per-feature section to it.** Change it only when its summary tables, quick
  start, CLI option table or status become inaccurate. Keep the Can I Render
  link near the top.
- For a new capability:
  1. Add cases for it under `tests/compat/` and update the container baselines
     under `compat/baseline/` / `compat/baseline/wpt/` (Can I Render builds
     `data/report.json` directly from them; runtime/PDF items live in
     `compat/product.json`).
  2. Add a note under the matching area in `docs/feature-notes.md`.
  3. Update the exact contract in the relevant `docs/` page, such as
     `docs/css-stylesheets.md`.

## Merging

- Merge a pull request only after its Linux and Windows CI passes. macOS jobs
  may be checked after the merge when their queue is long.
- A red check may stay only when `main` fails the same way or no runner picked
  the job up; name it in the pull request, and rerun or fix it.
- An engine change moves the grammar and WPT baselines. Commit the new ones in
  the same pull request with `node tools/compat-render/sync-baseline.ts`
  (`verify-factspdf` skill, Gate step 6).

## Code conventions

- Builds treat warnings as errors with the .NET recommended analyzers and
  `.editorconfig` code-style rules. Fix warnings at the cause; suppress a rule
  only in source with `#pragma warning disable <id> // reason`.
- Never check in `.mjs` or `.mts` files. Write `.ts`; Node 24 runs it directly.
- Extension methods for a type `Xxx` go in a static class named
  `ExtensionsToXxx`, declared in the namespace of `Xxx` (for example
  `ExtensionsToString` in `System`) and disabling IDE0130 in that file.

## Other rules

- Never put a person's name in any file, commit, PR or copy; refer to the
  company or "the owner".
- Commit messages, code comments and test names are written in English.
