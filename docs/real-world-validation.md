# Real-world compatibility validation

FactsPDF's grammar feature score (`site` `npm run validate`) is a development diagnostic. It is not a real-world compatibility rate: it averages per-feature grammar pass rates, weights every feature equally, treats unverified features as zero, and allows documented regressions to be approved.

Real-world validation is document-level and lives in `validation/realworld/` with the runner in `tools/realworld-validate/`. See the [corpus and review guide](../validation/realworld/README.md) for the schema, reproduce commands and evidence layout.

## The rate

```text
real-world compatibility rate = documents drawn like Chrome / all documents
```

- "Drawn like Chrome" means the same page count, text, italics and line breaks, every line within 1pt of its place, and no visible difference on any page.
- A refused document counts as a failure.
- Only `holdout` documents of a `representative-sample` corpus are scored. A document that was used to tune the engine is development data.
- The target population is invoices, statements, contracts and business reports. SEC filings are a stress test.
- People audit a sample of passing documents to measure how often the machine is wrong. They do not decide which documents pass.

## What must be true before claiming 90%

1. The corpus represents the target documents, and its sampling and sources are documented.
2. The lower end of the 95% range of the holdout rate is at least 90%, which takes about 96 of 100 documents.
3. The page comparator passes its calibration, and the audit sample is reviewed without a rejected document.
4. The seed regression documents have not got worse.

Changes to the runner, comparator, calibration or a corpus are separate from feature work and cannot be used inside a feature PR to turn a failure into a pass.

## Public real-document sample

`validation/realworld/public-sources.json` pins the URLs and source hashes of a 10-document
external sample: GNU GPLv3, Creative Commons BY 4.0 legal code, Python documentation, three IETF
RFCs, and four SEC company filings (10-K, 10-Q, 8-K filings). The documents are fetched verbatim with
their published CSS and images; only resource URLs are relocated offline for the CLI. Third-party
content is kept in local artifacts, not committed.

These documents were used to find and fix engine gaps, so they are development data and cannot be scored as holdout. The current result is in the ledger.

See the [real-document compatibility ledger](../validation/realworld/compatibility-ledger.md) for the current per-document status, measured results and ordered next actions.
