# Measured compatibility: suite, report and Can I Render

Status: approved by the owner on 2026-12-01, all five decisions as proposed. Nothing here is built yet.

## Intent

Can I Render must show what was measured, not what was written. A test suite whose questions the
author of a change does not choose renders cases with FactsPDF and with Chromium, compares the pages
and produces a report; the site displays that report and nothing else about support.

Why now:

- 19 of 195 sampled claims in a drafted snapshot were wrong while every text check was green.
- Four records were marked full on cases chosen by the author of the change. Cases taken from the
  grammar (715 more) found 80 that are not the same as Chromium, and the records went back to partial (#425).
- Of the 86 records marked full, none has a rendering case; 73 of 418 records have any.

So the present score (57.2%) is a score of the text audit, not of the engine.

## Goals

1. Every support statement on the site is computed from measured outcomes and can be reproduced.
2. Cases come from outside the project: the CSS specifications' grammar and web-platform-tests (WPT).
3. Coverage is a number: what was tested, what was not, and why not.
4. A case that passes proves something: cases that cannot fail are found and not counted.
5. A silent difference (rendered, but not like Chromium) is reported apart from an explicit refusal.
6. A full run fits CI, so the report is current on every merge.

## Non-goals

- Running JavaScript in FactsPDF.
- Judging against a browser other than Chromium, or against the specification where Chromium differs.
- Byte-identical PDF output.
- Adding engine features. Closing gaps is separate work that this suite ranks.

## Anti-goals

- A status, score or limitation anyone types by hand.
- A test excluded because it fails.
- A denominator that shrinks when something is hard.

## What was checked for this design

| Question | Finding (2026-12-01) |
|---|---|
| Is the grammar available? | `@webref/css` 8.8.1 (MIT, extracted from the specifications): 842 properties with `syntax`, `initial`, `inherited` and `appliesTo`, plus types, functions, selectors and at-rules |
| How much of WPT can be rendered? | At `f86e0e67`, in `css/` and the rendering parts of `html/`: 21,066 static screen reftests and 372 static print reftests; 3,575 visual tests without a reference (an upper bound that still contains support files) |
| What cannot be rendered as it is? | 11,069 `testharness.js` tests (assertions about the DOM, not pages), 4,758 reftests that need JavaScript, 1,423 crash tests, about 900 reftests with embedded documents, scrollbars, animation or server substitution, 397 manual tests. The classes come from static text rules and were not reviewed test by test |
| What do they need? | Of the 21,438 static reftests, 3,672 use the Ahem font and 6,819 name an image, font or stylesheet |
| WPT licence | 3-Clause BSD |
| How does the engine do today? | A throwaway sample of 240 static WPT reftests (no Ahem, no resources): 28 the same as Chromium, 11 silently different, 201 refused with an FPDF code, no crash. The sample is too small for a score; it shows that the tests can be run |
| Is the present runner fast enough? | No: 1,062 cases take 9 minutes locally, one CLI process per case |

## Approaches considered

- **Grammar cases, plus every WPT test that can be rendered (chosen).** The grammar gives complete,
  countable coverage of values and contexts; WPT gives interactions nobody here thought of. Cost: a
  generator, a WPT importer and a fast host.
- **WPT alone.** The most authoritative, but uneven (5,902 of the static reftests are in `css/CSS2`), and it cannot
  say which values of a property were never tried.
- **Hand-written cases with a coverage list and a second reviewer.** The smallest change. The author of
  a change still chooses the questions, which is the failure being fixed.

The owner chose grammar cases plus part of WPT, then asked why not all of WPT. Measuring showed no
reason to take part: **every WPT test that can be rendered is taken.** What cannot be is listed by a
mechanical rule, counted in the report, and never chosen by hand.

## Design

### 1. Cases

**Grammar cases.** A generator reads the pinned `@webref/css` and expands each property's `syntax` into
*alternatives* (each keyword, each type, each combination form of the grammar). Values are expanded
in three groups:

- *own values*: every keyword; each type at its boundary and typical values; every unit the type takes;
- *combinations*: pairs of the parts of a long grammar, not the full product;
- *generic values*: the CSS-wide keywords, `var()` and the math functions, which belong to every property.

Every value runs in one home context. Representative values, one per alternative, run in every other
context: those `appliesTo` names, two it does not apply to, inherited and overridden, inside a table
cell, list item, flex item and grid item, and across a page break. Contexts are one fixed list of
templates for all properties, so no property gets an easier set.

A template states the opposite of the value under test first where there is one (`float:none` is tested
over `float:left`), so that a value equal to the initial one can still show an effect.

At-rules, selectors, types and functions come from `@webref/css`; HTML elements and attributes from the
HTML specification's index. Writing systems come from the Unicode script list, each with a fixed sample text
and a pinned Noto font. A grammar the generator cannot expand is *not generated* and is reported.

**WPT cases.** A pinned WPT commit is fetched, not vendored. The importer takes every file in `css/` and
the rendering parts of `html/` that is a static reftest, print reftest or visual test. Chromium is
the judge, so WPT's own reference is not needed. Excluded, each with a counted reason: needs JavaScript,
server substitution, embedded document or media, scrollbars, animation, crash, manual, and
`testharness.js` assertions. Two can be lifted later: a script that only builds static DOM
can be replaced by a DOM snapshot from Chromium, and crash tests can be run for "no crash" alone.

A WPT test belongs to the features its `<link rel=help>` anchors define (`#propdef-row-gap`). A test that
names none counts only for its specification.

**Project cases.** The existing `tests/compat` cases are shown apart and never counted.

**Independence.** Generator, templates, importer rules, comparator and tolerances change only in PRs
that change no engine code.

### 2. Environment

One reference environment: a pinned Linux container with only the pinned fonts (DejaVu, Ahem, the Noto
set) and a fixed generic-family mapping. FactsPDF is given the same families under the same names
and mapping; no font rule is injected into the markup. Images, stylesheets and `@font-face` sources a case names are
read from disk by the host and bound through the public API, since FactsPDF loads nothing itself.
Local runs on other systems are advisory; baselines come only from the reference environment.

Chromium is the version Playwright pins. FactsPDF runs non-strict, as a browser treats invalid CSS.

### 3. Judging

The comparison is the present one (pdf.js rasters, one-point neighbourhood, 4 colour levels, two-by-two
blocks). Its tests gain mutations it must all catch: a missing line, a shifted word, a changed
colour, a lost clip, a lost page.

| Outcome | Meaning |
|---|---|
| `same` | the pages match |
| `differs` | rendered, but not like Chromium: a *silent difference* |
| `refused` | an FPDF code and message |
| `crash`, `timeout` | always fails CI, whatever the baseline says |
| `no judge` | Chromium or pdf.js failed twice; listed, and more than 0.1% fails CI |

**Control page.** Each case has one: the declaration removed; for a selector, one that matches nothing;
for an at-rule, the rule removed; for an element or attribute, an unknown element or no attribute.

- *Inert*: Chromium's page and control page match. No evidence; not in the pass rate. An inert case that is
  not `same` still blocks `full` and counts as a silent difference.
- *Ignored*: FactsPDF's page and control page match although Chromium's do not. Counted as `differs`, even
  if the tolerant comparison would accept the page.
- *Blocked*: the control page itself is refused or differs. Counted as not passing, and listed under the
  cause, so that one missing scaffold feature is not read as hundreds of missing ones.

A WPT page has no control page. It is inert when Chromium paints the same with every author rule removed.

### 4. Baseline

`compat/baseline/` holds the outcome of every case, generated, sorted and sharded by area, with the
versions of Chromium, pdf.js, the comparator, `@webref/css`, the WPT commit, the fonts and a hash of each case
and template. Upgrading any of them is a PR of its own.

CI checks two things on a pull request: the baseline equals what the engine does, and no case is
worse than at the merge base. The order is `same` > `refused` > `differs` > `timeout` > `crash`: an
explicit refusal is better than a wrong page. A worse case needs a reason in a list that the owner approves
in the PR; nothing else lets a regression through. CI attaches the regenerated baseline, so no one needs the container locally.

### 5. Status and score

`report.json` is computed from the baseline alone.

| Status | Rule |
|---|---|
| full | every counted and inert case is `same`; every alternative Chromium accepts has a case; nothing is *not generated*; no WPT test of the feature fails |
| partial | some counted cases are `same`; always shown with the rate |
| none | counted cases exist and none is `same` |
| unverified | Chromium shows a printed effect somewhere, but no counted case |

A feature is one property (a shorthand, a longhand and a legacy alias are each one), selector, at-rule,
function, element, attribute or writing system. Values are part of their property, not features.

The pass rate of a feature is the mean over its alternatives, each the mean over its cases; all generic values
together are one alternative, so `var()` and `inherit` cannot carry a property.

The score is the mean pass rate over all features with a printed effect in Chromium: accepted by
`CSS.supports()` (or parsed, for the other kinds) and at least one case or WPT test whose page is not inert.
Features with no printed effect (`cursor`, `scroll-*`) are out of the score and listed with their count.

Shown beside the score and never mixed into it: features verified, silent differences, the WPT pass rate, and the
share of WPT tests that were run. WPT affects a feature only by blocking `full`.

### 6. Can I Render

```
row-gap                                    partial   91%
  refused FPDF1202   clamp(), round(), abs(), units cap and ic
  refused FPDF1201   flex container inside a table cell
  differs            balanced last page of columns                  [view]
  inert 18    blocked 3 (by display:grid on p)    WPT 31 / 44
```

(An illustration, not a measurement.)

The site reads `report.json`. Both rendered pages are published for grammar cases that differ, as an artifact
of the CI run on main that the Pages build takes; WPT cases link to the test at the pinned commit and are
not republished. Removed: hand-written scope, limitation, evidence and source fields,
`audit-english.ts`, `diagnostic-english.ts`, `update-records.ts` and the per-record commits. The interface stays bilingual;
failing groups are engine messages and markup. Feature links keep working where the feature exists. The
downloadable JSON changes format, and the page says so.

Records a page cannot judge (runtimes, platforms, limits, atomic output, PDF/A, tagging; about 36) move to a
*Product* section with the test that proves each, outside the score. Syntax, cascade and source records are
covered by their WPT specifications and drop as records.

### 7. Speed

- A .NET host in `tools/` renders many cases in one process through `Pdf.Write()`, with a time limit per case;
  a host crash is attributed to its case.
- FactsPDF output is deterministic: a case whose PDF bytes are unchanged since the merge base keeps its
  outcome without being rasterised or compared.
- Chromium pages are cached by everything that determines them (section 4).
- Every run is complete; there are no partial runs. Budget: 60,000 cases and 30 minutes of wall
  clock on sharded hosted runners. If the cases exceed it, combinations are thinned first, by a rule that is
  the same for every property and is stated in the report. Alternatives and contexts are never thinned.

### 8. Order of work

Each step is its own plan and PRs, and leaves main releasable. The site changes once, at step 4.

1. Host, environment, caches, sharding, comparator mutations and control pages, on the existing cases.
2. Grammar generator and its baseline.
3. WPT importer and its baseline.
4. Report and site; the hand-written records are removed.

Crashes and timeouts the suite finds are fixed as they appear. Other engine work (block content in captions and
cells split across pages among it) resumes after step 4, ranked by the report. Until then no record changes by hand
except to withdraw a claim found wrong.

## What the score will do

It will fall well below 57.2%. The 90% goal was set on the old score and needs to be set again on the
first measured report.

## Constraints

TypeScript run by Node 24 and C#; no `.mjs` or `.mts`. Deterministic case order and content. No network
during a run. WPT files are fetched in CI and never redistributed.

## Left to the builder

File layout under `compat/` and `tools/`, shard scheme, pairing algorithm, report JSON, and the page
design within the existing theme.

## Decisions the owner made

1. All of WPT that can be rendered, instead of part of it (the change from the choice made in discussion).
2. WPT blocks `full` but does not enter the score. The alternative is to average it in, which weights the
   score by where WPT has most tests.
3. Features without a printed effect in Chromium are out of the score; every other unverified feature
   counts as zero.
4. The hand-written Chinese and English record text is removed.
5. Engine compatibility work pauses until step 4, except for crashes and timeouts.

Calls made while writing, open to correction: the outcome order, owner approval for any regression, one reference
environment, values not being features, generic values weighing as one alternative, and the case budget.
