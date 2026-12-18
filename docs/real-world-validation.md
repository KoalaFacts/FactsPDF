# Real-world compatibility validation

FactsPDF's grammar feature score (`site` `npm run validate`) is a development diagnostic. It is not a real-world compatibility rate: it averages per-feature grammar pass rates, weights every feature equally, treats unverified features as zero, and allows documented regressions to be approved.

Real-world validation is document-level and lives in `validation/realworld/` with the runner in `tools/realworld-validate/`. See the [corpus and review guide](../validation/realworld/README.md) for the schema, reproduce commands and evidence layout.

## Acceptance rule

For a frozen corpus whose manifest declares `kind: "representative-sample"`:

- a document passes only after all automated checks pass and a matching independent page review exists for the exact source, PDF and Chrome-reference hashes;
- the reported real-world compatibility rate is `passed documents / all documents`;
- text, ordered content, page count and line breaks are hard checks, not averaged into a visual score;
- pixel differences use the calibrated strict comparator as a diagnostic; every page is visually reviewed;
- seed regression corpora, development runs and grammar scores are labelled as such and are never quoted as real-world compatibility.

## What must be true before claiming 90%

1. The corpus is representative of the intended production documents, with its sampling and source documented.
2. A held-out split was not used to tune feature implementations.
3. At least 90% of corpus documents have a matching human pass.
4. Every machine-passing document has been reviewed; failures are listed with their reasons and page images.
5. Existing complete-document regression cases remain green.

Changes to the runner, comparator, calibration or a corpus are separate from feature work and cannot be used inside a feature PR to turn a failure into a pass.