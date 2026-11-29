# Explicit fonts and Unicode / Chinese output

This is an experimental increment of the shared FactsPDF core, not full Unicode typography, full HTML/CSS or a production release. No new runtime dependency is used. The existing ASCII/Courier mode is preserved when no fonts are supplied.

## Try it

From this development branch with the .NET 10 SDK and your own appropriately licensed static TrueType fonts:

```sh
dotnet run --project src/FactsPDF.Cli -c Release -- input.html output.pdf --font fonts/Latin.ttf --font fonts/Chinese.ttf
```

`--font` retains its normal fallback meaning. The [explicit style guide](font-styles.md) adds independent bold, italic and bold-italic chains; all four chains together may contain at most eight declared entries, in fallback priority order. Add `--subset-fonts` to opt in to the engine's own glyph subsetting where permitted; see [the subsetting guide](font-subsetting.md). Full embedding remains the default. The CLI reads only explicit font paths. It rejects an output path equal to the input HTML or a supplied font, including with `--overwrite`. Existing-file protection, temporary-file replacement, stderr diagnostics and UTF-8 input behavior remain in place. This is not a hostile-filesystem sandbox; filesystem aliases and concurrent replacement require a trusted working directory.

Library example (load trusted font files once, reuse the immutable objects):

```csharp
using FactsPDF;

var latin = PdfFont.FromFile("fonts/Latin.ttf");
var chinese = PdfFont.FromFile("fonts/Chinese.ttf");

var result = Pdf.Write()
    .WithFonts(f => f.Regular(latin, chinese).Subset())
    .ToFile("<p>Hello，中文。</p>", "output.pdf");
```

This illustrates the current .NET binding, not a language-specific product identity. Other bindings still need implementation. `ToFile` replaces an existing file only after the PDF is complete, so a failed conversion leaves it untouched. `PdfFont.FromBytes` snapshots its `ReadOnlySpan<byte>` input. `FromStream` reads from the current position, supports non-seekable short reads and leaves the caller's stream open. `WithFonts` copies each chain, so later changes to your own arrays have no effect; font objects and writers can be reused concurrently.

## Implemented subset

- sfnt fonts with TrueType `glyf` or CFF outlines (a variable TrueType font at its default instance), Unicode cmap 4 or 12, real horizontal advances, and vertical font metrics. A supported full-repertoire cmap 12 is preferred over cmap 4.
- Unicode scalar handling including supplementary-plane Han characters when the supplied font has the glyph. Unpaired UTF-16 surrogates are errors, not replacements.
- Horizontal Han and a documented simple character-range subset, including basic Latin, Greek and Cyrillic. Simple precomposed characters are supported; combining marks, variation sequences, bidi controls and scripts requiring shaping are rejected explicitly. This is not a complete Unicode script-support matrix.
- Ordered explicit fallback per scalar. No automatic system font lookup, network access or silent missing-glyph replacement.
- Chinese wrapping without spaces and a limited opening/closing punctuation rule. NBSP is preserved and keeps its adjacent segment unbroken. This is not full UAX #14 or advanced East Asian line-breaking conformance.
- Type 0/CIDFontType2 output with actual widths, CIDToGIDMap and ToUnicode. Distinct scalars keep distinct PDF character codes even when they share a glyph. Supplementary scalars have UTF-16BE surrogate-pair mappings for extraction.
- Each used font is embedded once per PDF, compressed. Unused fonts are not embedded. Default mode retains the exact supplied font bytes. Opt-in subsetting keeps needed glyphs and composite components, remaps IDs and checksums, and preserves text extraction. A font prohibiting subsetting remains fully embedded.

## Limits, permissions and trust

Default maximums are 32 MiB per font load, eight entries across all four style chains and 64 MiB of unique supplied font objects per conversion. Input/page/output limits and cooperative cancellation still apply. These are byte/operation limits, not measured peak-process-memory guarantees. Full-font copies, layout data and compression buffers add memory overhead. Subsetting does not eliminate initial full-font loading. Reuse loaded fonts rather than loading them on every request.

The loader structurally checks sfnt table ranges, overlap, versions/lengths, metrics, Unicode mappings and loca offsets. **It does not fully validate TrueType outline programs, hinting instructions, every table checksum, every optional table or every font license.** Do not treat it as a sanitizer for arbitrary untrusted uploaded fonts. Use trusted, curated fonts and independent validation before production. Subsetting adds bounded composite-graph checks, not complete font-bytecode security.

Embedding flags are checked conservatively. Installable/editable embedding is supported; no-subsetting flags result in full embedding. Restricted, bitmap-only and preview-only fonts are rejected. Preview-and-print requires read-only document handling that this increment does not implement. Actual copyright/license permission is the caller's responsibility; a flag is not a legal clearance.

Collections (TTC/OTC), CFF/CFF2, WOFF/WOFF2, variable/color fonts, CSS `font-family` matching (a well-formed `font-family` list is accepted and falls back to the supplied chain) / `@font-face`, system font discovery, synthetic bold/italic, kerning, GSUB/GPOS, and RTL are not implemented here; tagged PDF is written for every font path (see [tagged PDF](tagged-pdf.md)). Existing HTML and CSS limitations remain; see [the first-renderer guide](development.md).
TrueType collections, WOFF and WOFF2 load like plain fonts, and CSS `font-family` and `@font-face` select registered faces ([font families](font-styles.md#font-families-and-font-face)). Bold and italic are synthesized where a face is missing ([synthesized styles](font-styles.md#synthesized-bold-and-italic)). OpenType CFF outlines (embedded whole as FontFile3) and variable TrueType fonts at their default instance load too ([CFF and variable fonts](font-styles.md#font-families-and-font-face)); CFF2 outlines, color fonts, other variable instances, system font discovery, kerning, GSUB/GPOS, RTL and tagged PDF are not implemented. Existing HTML and CSS limitations remain; see [the first-renderer guide](development.md).

## Diagnostics

| Code | Meaning |
| --- | --- |
| FPDF1301 | Non-ASCII character without supplied fonts |
| FPDF1304 | Invalid UTF-16 text |
| FPDF1305 | Character/sequence requiring unsupported shaping, bidi or script processing |
| FPDF1501 | Structurally malformed/truncated font or inconsistent font metrics/maps |
| FPDF1502 | Unsupported font representation or missing supported Unicode cmap/name |
| FPDF1503 | Font byte/count/character-code capacity limit |
| FPDF1504 | Missing glyph in the explicit fallback chain |
| FPDF1505 | Embedding permissions unsupported or restricted |
| FPDF1506 | Malformed or unsupported subsetting structure / composite graph |
| FPDF1507 | Requested bold, italic or bold-italic chain is missing |

An invalid font-list argument (null, null entry or more than eight entries) is an argument error rather than FPDF1503. Exceptions before final output copying do not write a partial PDF; final-copy I/O failures on arbitrary streams cannot be rolled back.

## Independent verification

NUnit uses an original synthetic sfnt builder (simple rectangular test glyphs, no bundled font files) to test cmap 4/12, supplementary text, glyph aliases, actual widths, fallback, CJK punctuation, permissions, corruption, resource bounds, concurrency, CLI safety and full embedded-byte recovery. Subsetting adds dense remapping, transitive composite closure, checksums and resource regressions.

The original Unicode CI fixture tests complete and test-prepared DejaVu/Droid inputs; that older test-only preparation is not an engine feature. The separate subsetting workflow uses the SAME COMPLETE original inputs for both modes and never preprocesses them with fontTools. qpdf/Poppler/fontTools independently inspect text, images and fonts; none is an engine runtime dependency. Standalone fonts are not committed, packaged or uploaded. Artifacts contain public sample PDFs/images and measurement data only, never user documents.

See the [Unicode ledger](unicode-development-ledger.md) and [subsetting ledger](subsetting-ledger.md) for exact tested commits. Preliminary small-corpus measurements are not platform-wide AOT support or full Unicode typography guarantees.
