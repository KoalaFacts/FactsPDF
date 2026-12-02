# Measured Compatibility, Step 1 (Judge and Runner) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Render, judge and cache the existing 1,062 cases in one pinned environment, fast enough and strict enough to carry tens of thousands of generated cases.

**Architecture:** `tools/compat-render/run.ts` becomes small modules around a pure judge. A .NET host renders many cases per process through the public API; a Node pool restarts it on a crash or timeout. Chromium pages and verdicts are stored by content hash, so unchanged pages are neither printed, rasterised nor compared again.

**Tech Stack:** TypeScript on Node 24, Playwright 1.64.0, pdfjs-dist 6.4.299, dejavu-fonts-ttf 2.37.3, .NET 10, GitHub Actions, the Playwright container image.

**Spec:** [2026-12-01-measured-compatibility-design.md](../specs/2026-12-01-measured-compatibility-design.md), sections 2, 3, 7 and step 1 of section 8. Steps 2 (grammar cases and baseline), 3 (WPT) and 4 (report and site) get their own plans after this one lands.

## Global Constraints

- No `.mjs` or `.mts`; TypeScript run by Node 24 with types stripped (no enums, namespaces or parameter properties).
- C# builds with warnings as errors; the host uses only FactsPDF's public API (no `InternalsVisibleTo`).
- No change under `src/` in this step. A crash or timeout the suite finds is fixed in its own PR first.
- FactsPDF runs non-strict (`WithStrict(false)`), untagged.
- No font rule is injected into the markup on either side.
- No network during a run; every version is pinned exactly.
- Page: 300pt by 400pt with 20pt margins, from `@page` in the case document, as today.
- Outcome order: `same` > `refused` > `differs` > `timeout` > `crash`. `crash` and `timeout` always fail.
- Baselines (here: `known-gaps.json`) come only from the reference container.
- No AI attribution, personal paths or names in any file, commit or PR.

## Review Focus

1. A case that overflows the host's stack kills the process: that case alone is `crash`, and the cases after it still run (Task 2).
2. A case that never returns: `timeout` after 20 seconds, not a hung run (Task 2).
3. A cache entry cut short by a cancelled CI job: treated as missing, never as an empty page (Task 3).
4. FactsPDF ignores a declaration so subtly that the tolerant comparison accepts the page: `differs` (Task 5).
5. A control page that FactsPDF refuses: the case is blocked, names the cause, and is not counted as passing (Task 5).

## File Structure

New host files go in a new folder FactsPDF.CompatHost under `tools`; every `.ts` file named below is in `tools/compat-render`.

| File | Responsibility |
|---|---|
| `FactsPDF.CompatHost.csproj`, `Program.cs`, `Renderer.cs` | JSON-lines host: one request, one PDF or failure |
| `cases.ts` | read `tests/compat`, build documents, name and hash cases, pick a shard |
| `host.ts` | pool of host processes: crash and timeout attribution |
| `store.ts` | content-addressed files with atomic writes |
| `environment.ts` | font manifest, fontconfig file, environment hash |
| `chromium.ts` | print and rasterise; uses the store |
| `tools/compat-render/compare.ts` | pixel comparison only |
| `judge.ts` | pure verdict from pages and control pages |
| `gaps.ts` | known-gap and status checks (moved from `compare.ts`) |
| `tools/compat-render/run.ts`, `merge.ts` | one shard; all shards together |
| `.github/workflows/compat-render.yml` | container, caches, shards, merge |

---

### Task 1: Compatibility host

- **Files:**
  - Create: `FactsPDF.CompatHost.csproj`, `Program.cs`, `Renderer.cs`
  - Modify: `FactsPDF.slnx`, `tests/FactsPDF.Tests/FactsPDF.Tests.csproj` (`ProjectReference` only under `TargetFramework == 'net10.0'`, and `Compile Remove="CompatHostTests.cs"` otherwise, matching `FactsPDF.Cli`), `.github/workflows/ci.yml` (only if it enumerates tool projects)
  - Test: `CompatHostTests.cs` in `tests/FactsPDF.Tests`

**Interfaces:**
- Produces: a process reading one JSON object per stdin line and writing one per stdout line, UTF-8, in request order.
  - Start: `FactsPDF.CompatHost <environment.json>`; the file is Task 4's `HostEnvironment`.
  - Request: `{"id":string,"html":string,"resources":[{"kind":"image"|"stylesheet"|"font","name":string,"path":string}]}`
  - Response: `{"id":string,"pdf":base64}` or `{"id":string,"code":"FPDF####","message":string}` or `{"id":string,"crash":string}` (exception type and first stack frame).
- Produces: `internal sealed class Renderer { Renderer(HostEnvironment environment); HostResponse Render(HostRequest request); }`, `HostEnvironment(Family[] Families, Dictionary<string,string> Generics, string DefaultFamily)`, `Family(string Name, string Regular, string Bold, string Italic, string BoldItalic)` (paths). `Renderer` loads fonts and constructs an immutable `PdfWriter` once in its constructor and reuses it across requests.

- [ ] **Step 1: Write the failing tests** (`Renderer` in process, DejaVu-free: `HostEnvironment([], [], "")` uses built-in Courier)

```csharp
[Test] public void APageComesBackAsAPdf() =>
    Assert.That(Convert.FromBase64String(Render("<p>a</p>").Pdf!)[..5], Is.EqualTo("%PDF-"u8.ToArray()));
[Test] public void ARefusalKeepsItsCodeAndDropsTheLocation() =>
    Assert.That((Render("<div style='display:contents'>a</div>").Code, Render("<div style='display:contents'>a</div>").Message!.Contains("Location")), Is.EqualTo(("FPDF1202", false)));
[Test] public void InvalidCssIsDroppedAsInABrowser() => Assert.That(Render("<p style='color:banana'>a</p>").Pdf, Is.Not.Null);
[Test] public void TheSameCaseGivesTheSameBytes() => Assert.That(Render("<p>a</p>").Pdf, Is.EqualTo(Render("<p>a</p>").Pdf));
[Test] public void AMissingResourceFileIsAHostErrorNotARefusal() =>
    Assert.That(Render("<p>a</p>", new HostResource("image", "x", "missing.png")).Crash, Does.Contain("FileNotFoundException"));
```

- [ ] **Step 2: Run** `dotnet test tests/FactsPDF.Tests -c Release -f net10.0 --filter CompatHostTests`. Expected: build fails, `Renderer` not found.
- [ ] **Step 3: Implement.** Inherit `<TargetFramework>` from `Directory.Build.props` (do not hardcode `net10.0`, so `ci.yml`'s `.NET 11` retarget works), `OutputType` Exe, `InternalsVisibleTo FactsPDF.Tests` on the host only. Catch `FactsPdfException` → code and message (message without the leading `code: `); any other exception → `crash`. Fonts: `Family(name, 4 faces)` and `Generic(...)`; `Regular/Bold/Italic/BoldItalic` from `DefaultFamily`; `WithTaggedPdf(false)`, `WithStrict(false)`. `System.Text.Json` source generation. Nothing but responses goes to stdout.
- [ ] **Step 4: Run the filter again.** Expected: 5 passed.
- [ ] **Step 5: Check the process.** Run `printf '{"id":"1","html":"<p>a</p>","resources":[]}\n{"id":"2","html":"<b","resources":[]}\n' | dotnet run --project tools/FactsPDF.CompatHost -c Release -- env.json` with an empty environment file. Expected: two lines, ids `1` and `2`.
- [ ] **Step 6: Commit** "Add a host that renders compatibility cases in one process".

### Task 2: Host pool

**Files:** Create `host.ts`; Test `host.test.ts`, `testing/fake-host.ts`

**Interfaces:**
- Produces: `type Rendered = { kind: 'pdf'; pdf: Buffer } | { kind: 'refused'; code: string; message: string } | { kind: 'crash'; message: string } | { kind: 'timeout' }`
- Produces: `class HostPool { constructor(options: { command: string[]; size: number; timeoutMs: number }); render(request: { id: string; html: string; resources: Resource[] }): Promise<Rendered>; close(): Promise<void> }`, `interface Resource { kind: 'image' | 'stylesheet' | 'font'; name: string; path: string }`

`fake-host.ts` answers by the html: `pdf` → `{"pdf":"JVBERi0="}`, `refuse` → code `FPDF1202`, `die` → `process.exit(134)`, `hang` → no answer, `noise` → a non-JSON line and then the pdf.

- [ ] **Step 1: Write the failing tests**

```ts
test('a case that kills its host is a crash and later cases still run', async () => {
  const pool = newPool({ size: 1 });
  const results = await Promise.all(['pdf', 'die', 'pdf'].map((html, i) => pool.render({ id: `${i}`, html, resources: [] })));
  assert.deepEqual(results.map((r) => r.kind), ['pdf', 'crash', 'pdf']);
});
test('a case that hangs is a timeout and later cases still run', async () => {
  const pool = newPool({ size: 1, timeoutMs: 300 });
  const results = await Promise.all(['hang', 'pdf'].map((html, i) => pool.render({ id: `${i}`, html, resources: [] })));
  assert.deepEqual(results.map((r) => r.kind), ['timeout', 'pdf']);
});
test('a line that is not an answer makes the case a crash, never another case\'s page', async () => {
  assert.equal((await newPool({ size: 1 }).render({ id: 'a', html: 'noise', resources: [] })).kind, 'crash');
});
test('a refusal carries its code', async () => { /* kind 'refused', code 'FPDF1202' */ });
test('close ends every process', async () => { /* child exitCode or signalCode set after close() */ });
```

- [ ] **Step 2: Run** `node --test tools/compat-render/host.test.ts`. Expected: FAIL, cannot find `host.ts`.
- [ ] **Step 3: Implement** with one request in flight per process; on exit, timeout, wrong id or unparsable line, kill the process, settle that case and start a new process for the next.
- [ ] **Step 4: Run again.** Expected: 5 pass.
- [ ] **Step 5: Run with the real host** on a page of 100,000 nested `<div>`: the answer is `refused` or `crash`, and the next case renders. Record which in the commit message; a `crash` gets its own engine PR before Task 8.
- [ ] **Step 6: Commit** "Run compatibility hosts in a pool that survives crashes and hangs".

### Task 3: Content store

**Files:** Create `store.ts`; Test `store.test.ts`

**Interfaces:** Produces `class Store { constructor(folder: string); get(key: string): Buffer | undefined; put(key: string, content: Buffer): void }` and `hash(...parts: (string | Uint8Array)[]): string` (SHA-256 over length-prefixed parts, so `('ab','c')` and `('a','bc')` differ).

- [ ] **Step 1: Write the failing tests:** round trip; unknown key is `undefined`; a truncated file is `undefined`; a file whose content does not match its stored digest is `undefined`; two writers of one key leave one valid entry; `hash('ab','c') !== hash('a','bc')`.
- [ ] **Step 2: Run** `node --test tools/compat-render/store.test.ts`. Expected: FAIL.
- [ ] **Step 3: Implement:** `<folder>/<key[0..2]>/<key>`, content prefixed by its SHA-256, written to a temporary name and renamed.
- [ ] **Step 4: Run again.** Expected: 6 pass.
- [ ] **Step 5: Commit** "Store pages and verdicts by content".

### Task 4: Pinned environment

**Files:** Create `environment.ts`, `fonts.json`; Test `environment.test.ts`

**Interfaces:**
- Produces: `loadEnvironment(): Environment` with `{ families: Family[]; generics: Record<string, string>; defaultFamily: string; aliases: Record<string, string>; fontsHash: string }`, `writeHostEnvironment(path)`, `writeFontConfig(path)`.
- `fonts.json`: families `DejaVu Sans`, `DejaVu Serif`, `DejaVu Sans Mono`, four faces each from `dejavu-fonts-ttf`; generics `serif` → `DejaVu Serif`, `sans-serif` and `system-ui` → `DejaVu Sans`, `monospace` → `DejaVu Sans Mono`; `defaultFamily` `DejaVu Serif`; aliases for Chromium's own defaults `Times New Roman` → `DejaVu Serif`, `Arial` and `Helvetica` → `DejaVu Sans`, `Courier New` → `DejaVu Sans Mono`.

- [ ] **Step 1: Write the failing tests:** every face file exists; the fontconfig file names only the pinned folder and no system folder; every alias and generic names a declared family; `fontsHash` changes when a face byte changes.
- [ ] **Step 2: Run**; expected FAIL. **Step 3: Implement.** The fontconfig file has one `<dir>`, a `<cachedir>` in the work folder, one `<match>` per alias and generic with `binding="same"`, and a last rule mapping any other family to `DejaVu Serif`. FactsPDF gets aliases as extra `Family` registrations (at most 32 faces: 3 families and 4 aliases are 28).
- [ ] **Step 4: Run again.** Expected: 4 pass.
- [ ] **Step 5: Prove both sides agree** in the reference container with a page of one line in each of: no family, `serif`, `sans-serif`, `monospace`, `Arial`, `Times New Roman`, `Unknown Family`. Expected: outcome `same`, and `pdfjs` lists only DejaVu fonts in both PDFs. This is an assertion in `environment.integration.ts`, run by the workflow.
- [ ] **Step 6: Commit** "Pin the fonts both engines use".

### Task 5: Judge with control pages

**Files:** Create `judge.ts`, `gaps.ts`; Modify `tools/compat-render/compare.ts`; Test `judge.test.ts`, `gaps.test.ts`, `compare.test.ts`

**Interfaces:**
- Consumes: `Raster`, `comparePages` (`compare.ts`), `Rendered` (Task 2).
- Produces: `type Outcome = 'same' | 'differs' | 'refused' | 'crash' | 'timeout' | 'no judge'`
- Produces: `interface Verdict { outcome: Outcome; code?: string; message?: string; inert?: true; ignored?: true; blocked?: string }`
- Produces: `judge(input: { chromium: Raster[] | undefined; factspdf: Rendered; pages?: Raster[]; control?: { chromium: Raster[] | undefined; factspdf: Rendered; pages?: Raster[] } }): Verdict`
- Produces: `identicalPages(a: Raster[], b: Raster[]): boolean` (every pixel equal; no tolerance), `COMPARATOR_VERSION: string` in `compare.ts`, changed by hand with any change there.
- Moves `checkGaps` and `checkStatuses` to `gaps.ts`; a gap now reads `{ outcome, code?, reason }`. `gaps.ts` treats any verdict with `blocked` set as non-passing (blocking `full` and ineligible for `same`).

Rules, in this order:
1. Host `crash` or `timeout` on either case or control → that outcome (`crash` wins over `timeout`).
2. Missing Chromium raster (`undefined`) on either case or control → `no judge`.
3. Compute `inert = control !== undefined && identicalPages(chromium, control.chromium)`.
4. If `control` is present, check control failure: `control.factspdf.kind === 'refused'` → `blocked = control.factspdf.code`; else if `comparePages(control.chromium, control.pages) !== 'same'` → `blocked = 'differs'`.
5. If `factspdf.kind === 'refused'` → `{ outcome: 'refused', code, message, ...(inert ? { inert: true } : {}), ...(blocked ? { blocked } : {}) }`.
6. If `blocked` is set → `{ outcome: 'differs', ...(inert ? { inert: true } : {}), blocked }` (never `'same'`, so blocked cases are never counted as passing).
7. If `control` is present, `!inert`, and `identicalPages(pages, control.pages)` → `{ outcome: 'differs', ignored: true }`.
8. Otherwise tolerant `comparePages(chromium, pages)` (attaching `inert: true` when true).

- [ ] **Step 1: Write the failing judge tests**

```ts
test('an ignored declaration differs even when the tolerant comparison accepts the page', () => {
  const v = judge({ chromium: [shifted(1)], factspdf: pdf, pages: [base], control: { chromium: [base], factspdf: pdf, pages: [base] } });
  assert.deepEqual([v.outcome, v.ignored], ['differs', true]);
});
test('a declaration without effect in Chromium is inert and still compared', () => {
  const v = judge({ chromium: [base], factspdf: pdf, pages: [moved(40)], control: { chromium: [base], factspdf: pdf, pages: [base] } });
  assert.deepEqual([v.outcome, v.inert], ['differs', true]);
});
test('a refused control blocks the case and names the cause', () => {
  const v = judge({ chromium: [base], factspdf: refused('FPDF1201'), control: { chromium: [base], factspdf: refused('FPDF1202') } });
  assert.deepEqual([v.outcome, v.blocked], ['refused', 'FPDF1202']);
});
test('a case that renders over a wrong control is blocked, not same', () => { /* outcome 'differs', never 'same'; blocked === 'differs' */ });
test('a missing Chromium page on case or control is no judge, never same', () => { /* outcome 'no judge' */ });
test('crash and timeout on case or control win over everything', () => { /* crash > timeout */ });
```

- [ ] **Step 2: Write the failing mutation tests** in `compare.test.ts`: from one page of text lines and boxes, each of these gives `differs`: a removed text line, a word moved 3px, a box colour changed by 8 levels, a removed clip, a removed 1.5px rule, a removed page, two pages swapped. And these give `same`: a 1px shift of everything, a one-pixel antialiasing seam.
- [ ] **Step 3: Run** `npm test --prefix tools/compat-render`. Expected: the new tests FAIL.
- [ ] **Step 4: Implement**; if a mutation passes as `same`, tighten `compare.ts` until it does not.
- [ ] **Step 5: Run again.** Expected: all pass. **Step 6: Commit** "Judge cases against a control page".

### Task 6: Cases and Chromium

**Files:** Create `cases.ts`, `chromium.ts`; Test `cases.test.ts`, `chromium.integration.ts`

**Interfaces:**
- Produces: `interface Case { name: string; html: string; control?: string; resources: Resource[]; hash: string }`, `readCases(folder): Case[]` sorted by name, `inShard(name, index, count): boolean` (by `hash(name)`, so adding a case moves no other).
- A case in `tests/compat/*.json` is a markup string, or `{ "html": string, "control": string }`.
- Produces: `class Chromium { static launch(env, store): Promise<Chromium>; version: string; print(html, resources): Promise<Buffer | undefined>; raster(pdf): Promise<Raster[]>; close() }`. `print` retries once, then returns `undefined`.
- Chromium page key: `hash(version, fontsHash, PRINT_OPTIONS, html, ...resource hashes)`.

- [ ] **Step 1: Write the failing tests:** names sorted and unique; a duplicate name throws; `inShard` over 3 shards covers every case exactly once and is stable when a case is added; the hash changes with html, control and each resource; a string and an object case parse.
- [ ] **Step 2: Run**; expected FAIL. **Step 3: Implement**, removing the injected `*{font-family:F}` and setting `FONTCONFIG_FILE` in the browser's environment; keep `--font-render-hinting=none`; block every request outside the case's resources.
- [ ] **Step 4: Run unit tests** (5 pass) and `node tools/compat-render/chromium.integration.ts` in the container: the same html printed twice is served from the store the second time, and a page that requests `https://example.com/x.png` prints without any request leaving.
- [ ] **Step 5: Commit** "Read cases and print them with Chromium through the store".

### Task 7: Runner, shards and merge

**Files:** Rewrite `tools/compat-render/run.ts`; Create `merge.ts`; Modify `tests/compat/css.json` (controls for the `value-*` cases of `css.gap`, `css.row-gap`, `css.column-gap`: the same markup without the declaration); Test `merge.test.ts`

**Interfaces:**
- `node run.ts --host <path> --store <folder> --out <folder> [--shard 1/4] [--only <text>]` writes `<out>/outcomes-<index>.json`: `{ environment: { chromium, pdfjs, comparator, fonts }, outcomes: Record<name, Verdict> }`, sorted keys, and both PDFs of each case that `differs`.
- `node merge.ts <out> [--update-gaps]` fails on: different environments between shards, a case missing from or in two shards, `crash` or `timeout`, more than 0.1% `no judge`, and the checks of `gaps.ts`. Prints counts by outcome, inert, ignored and blocked.
- Verdict key: `hash(case key, control key, factspdf pdf hash, control pdf hash, Chromium page keys, COMPARATOR_VERSION, pdfjs version)`; a stored verdict skips rasterising and comparing.

- [ ] **Step 1: Write the failing merge tests:** one per failure above, and one clean merge that prints the counts.
- [ ] **Step 2: Run**; expected FAIL. **Step 3: Implement both.** **Step 4: Run** `npm test --prefix tools/compat-render`; expected all pass.
- [ ] **Step 5: Run all cases twice in the container** (`podman run` with the image of Task 8). Expected: identical outcome files; the second run prints `0 compared`; record both durations.
- [ ] **Step 6: Regenerate `known-gaps.json`** with `merge.ts --update-gaps` from the container run. Review every case whose outcome changed against `main`, and write a reason for each new `differs` after looking at both PDFs. List the changes in the PR: the font rule and non-strict mode are expected to move some.
- [ ] **Step 7: Commit** "Run compatibility cases in shards and merge their outcomes".

### Task 8: Workflow and documentation

**Files:** Modify `.github/workflows/compat-render.yml`, `docs/compatibility-site.md`, `docs/development.md`, `docs/mvp-roadmap.md` (row R5fk)

- [ ] **Step 1: Rewrite the workflow:** container `mcr.microsoft.com/playwright:v1.64.0-noble` pinned by digest; a `build` job (publish `FactsPDF.CompatHost` for `linux-x64 --self-contained` so `render` needs neither .NET nor network, and run unit tests; ensure Node 24 is available inside the container), a `render` matrix of 4 shards, and a `merge` job. `actions/cache` (pinned by commit) for the store, keyed per shard (`compat-store-<envHash>-s<shard>of<count>-<casesHash/runId>`) with a per-shard `restore-keys` prefix so parallel shards do not race on one immutable key, storing only Chromium PDFs and Verdict JSON (never raw RGBA rasters); all other actions pinned by commit as in the other workflows; `concurrency` as `check-workflows.ts` requires; the merge job keeps outcomes and differing PDFs for 14 days.
- [ ] **Step 2: Verify** with `node scripts/check-workflows.ts` (no problems) and one PR run from a cold cache and one from a warm cache. Expected: both green with identical outcomes, warm faster; record both durations in the PR.
- [ ] **Step 3: Prove the gate** on a throwaway commit in the PR, then revert it: make `grid-gap` ignored in `CssSyntaxAdapter.CanonicalName`. Expected: the merge job fails and names `css.gap` cases as `differs`.
- [ ] **Step 4: Estimate the budget:** from the cold run, cases per minute per shard; state whether 60,000 cases fit 30 minutes and with how many shards. If not, say so in the PR; step 2 does not start until the owner has seen the number.
- [ ] **Step 5: Update the docs** (how to run locally and in the container, control pages, outcomes, where baselines come from); `node scripts/check-docs.ts` passes.
- [ ] **Step 6: Commit** "Run the compatibility suite in shards in the pinned container".

## Delivery

Two PRs, so each stays reviewable: Tasks 1 to 4 (no behaviour change to the present suite), then Tasks 5 to 8. Codex review is read and answered before a merge, and a PR merges only when every check of its exact head commit has passed.
