# FactsPDF development guide

**Experimental renderer, not a production release or a complete browser-compatible implementation.** The shared core accepts a documented HTML/CSS subset, performs font-aware text layout/pagination and writes PDF objects directly. Public APIs may change. No extra markup language is required.

The initial ASCII-only M0 support matrix has been superseded by [Unicode/fonts](unicode-fonts.md), [native font subsetting](font-subsetting.md), and [embedded CSS stylesheets/selectors](css-stylesheets.md). Their detailed constraints apply alongside this guide. Explicit fixed-column tables with column spans, paragraph/image cells, repeated headers and oversized-row continuation use the [table subset](tables.md). Explicit baseline JPEG and static PNG images use the [image resource API](images.md). The controlled CSS block box model now includes width, four-sided padding, solid borders, background fills and paginated box fragments; see [M8 Box Fragmentation](box-fragmentation.md) for exact limits.

## Run from source

Any .NET 11 SDK (11.0.100 or later) works for development; `global.json` accepts
the whole .NET 11 range. Release and delivery-candidate builds are stricter: they
require the exact SDK and runtime in `eng/delivery-candidate.json` (currently
11.0.100 / 10.0.15) and verify the SDK actually used. The library (`src/FactsPDF`) targets
`net8.0`, `net9.0`, `net10.0` and `net11.0`; the CLI, tools, probes and benchmarks stay on the single
`net10.0` target in `Directory.Build.props`, and `LangVersion` is pinned so every target compiles
the same C#. The test project targets all four library frameworks: except on `net10.0` it
compiles the CLI's `CliApplication.cs` into the test assembly instead of referencing the
`net10.0` CLI project. `dotnet test FactsPDF.slnx` therefore needs the .NET 8, .NET 9
and .NET 10 runtimes as well as the .NET 11 SDK; `-f net10.0` runs one target.

Output is byte-identical for the same input, options and .NET runtime version; different .NET
versions may produce different bytes with the same rendered content. Compressed streams (fonts, images
and page content, written with `ZLibStream`) are where they differ, because each .NET
version ships its own zlib build (zlib on .NET 8, zlib-ng from .NET 9, and .NET 9 and .NET 10
were measured to differ). Byte parity and hash-pinned tests are therefore authoritative on
`net10.0`: tests marked `[CompressedBytesPin]` (category `CompressedBytesPin`) and the
allocation budgets marked `[AllocationBudget]` (category `AllocationBudget`, tuned on the .NET 10
runtime and only ever lowered) are skipped on `net8.0` and `net9.0`. They also run, and pass unchanged, on
`net11.0`, whose zlib currently writes the same bytes as .NET 10's; every other test runs on all four. The bounded-cost checks of the resource limits run everywhere.

The `tests` CI job runs the suite on all four targets on Linux and Windows for every pull request. The
whole suite adds little on macOS, so tests that can depend on the system or processor are marked `[PlatformSensitive]`
and macOS runs those most often. Mark a new test class with it when it covers files, paths, line endings, the CLI, culture
data, `Math.Sin`-style functions or deep nesting:

| When | macOS runs |
| --- | --- |
| Pull request that changes the engine or the examples | platform-sensitive tests on `net10.0`, in the `osx-x64` Native AOT job; the `linux-arm64` job runs them too, for arm64 |
| Push to `main` that changes the engine, its tests or their inputs | everything on `net11.0`, platform-sensitive tests on `net8.0`, `net9.0` and `net10.0` |
| Weekly, or `gh workflow run macos-tests.yml --ref <branch>` | everything on all four targets |

Publishing to NuGet requires a successful complete run (the last row) on the exact commit. The `dotnet-11` job
covers what ships around it on the .NET 11 GA SDK (11.0.100): an isolated `net11.0` consumer must get and
run the package's own `net11.0` asset (`verify_first_use.py --consumer-tfm net11.0 --probe-sdk 11.0.100 --probe-runtime 11.0.0`),
and the CLI published for `net11.0` (`-p:TargetFrameworks=net11.0 -f net11.0`, managed and Native AOT) must
render every example to the same bytes on each run. It also compares the `net10.0` and `net11.0` example PDFs
as a report only: differing files are listed in a warning and never fail the job, since determinism is
guaranteed per runtime, not across .NET versions. One known cause of a last-digit difference is
`Math.Round(value, digits)`, which .NET 11 rounds from the exact value
([breaking change](https://learn.microsoft.com/dotnet/core/compatibility/core-libraries/11/math-round-digits)).

From the repository root:

```sh
dotnet test FactsPDF.slnx -c Release
dotnet run --project src/FactsPDF.Cli -c Release -- examples/first-document.html first-document.pdf
```

Every build runs the .NET `latest-recommended` analyzers and the code-style rules
in `.editorconfig`, and treats warnings as errors, so a new warning fails the
build and CI. Fix the cause; where a rule genuinely does not apply, suppress it
in source with `#pragma warning disable <id> // reason`, never project-wide.

For a bilingual stylesheet template, supply your own trusted, appropriately licensed static TrueType files:

```sh
dotnet run --project src/FactsPDF.Cli -c Release -- examples/stylesheet-document.html stylesheet.pdf --font fonts/Latin.ttf --font fonts/Chinese.ttf --subset-fonts
```

Stylesheets need no additional flag. Font paths are placeholders, not included assets. `--font` may repeat up to eight times. `--subset-fonts` is opt-in and respects no-subsetting font permissions; omitting it retains full embedding.

The CLI accepts input/output paths or `-` for stdin/binary stdout. Input bytes are decoded as Chrome decodes them: a UTF-8 or UTF-16 byte order mark, else a `meta` charset found by the HTML prescan, else UTF-8; UTF-8, UTF-16 and windows-1252 are supported, any other declared encoding fails `FPDF1103`, and malformed bytes fail ("Input must be valid UTF-8."). Diagnostics go to stderr, not into PDF bytes; when a diagnostic has a source offset, the CLI adds a `Location: line L, column C.` line. Existing output files require `--overwrite`; a sibling temporary file is replaced into place only after successful conversion. Input HTML and explicit font/image paths cannot be the output path. Use a trusted working directory; filesystem aliases, symlinks and concurrent hostile modifications are not sandboxed.

Exit codes: 0 success; 2 usage/argument error; 3 input/rendering limitation; 4 I/O/access error; 130 cancellation. Cancellation is cooperative and cannot interrupt a blocked synchronous caller-stream read/write until it returns.

## First use from local artifacts

The following Bash recipe uses the installed .NET 11 SDK and the source-declared, not-yet-released `0.1.0-preview.1` package. It builds local artifacts, then uses them from a fresh directory outside the checkout. No NuGet registry publication or credentials are needed. Package restore has one explicit local source and a new package cache; the installed SDK supplies the .NET targeting pack. This is the Linux first-use acceptance path, not a claim about Windows AOT or a published SDK.

From the repository root:

```sh
rm -rf src/FactsPDF/bin src/FactsPDF/obj src/FactsPDF.Cli/bin src/FactsPDF.Cli/obj
dotnet publish src/FactsPDF.Cli/FactsPDF.Cli.csproj -c Release --no-self-contained -o artifacts/first-use-cli
dotnet pack src/FactsPDF/FactsPDF.csproj -c Release -o artifacts/packages
first_use_dir=$(mktemp -d /tmp/factspdf-first-use.XXXXXX)
mkdir -p "$first_use_dir/consumer" "$first_use_dir/feed" "$first_use_dir/packages"
cp examples/first-use/{FirstUse.csproj,Program.cs,NuGet.Config,input.html,unsupported.html,expected-pages.json} "$first_use_dir/consumer/"
cp global.json "$first_use_dir/"
cp artifacts/packages/FactsPDF.0.1.0-preview.1.nupkg "$first_use_dir/feed/"
cp -R artifacts/first-use-cli "$first_use_dir/cli"
export DOTNET_CLI_HOME="$first_use_dir/dotnet-home"
export NUGET_PACKAGES="$first_use_dir/packages"
export NUGET_HTTP_CACHE_PATH="$first_use_dir/http-cache"
export DOTNET_GENERATE_ASPNET_CERTIFICATE=false DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
cd "$first_use_dir/consumer"
dotnet restore FirstUse.csproj --configfile NuGet.Config --packages "$NUGET_PACKAGES" --no-http-cache
dotnet build FirstUse.csproj -c Release --no-restore
dotnet bin/Release/net10.0/FirstUse.dll input.html consumer.pdf
dotnet "$first_use_dir/cli/FactsPDF.Cli.dll" input.html cli.pdf
cmp consumer.pdf cli.pdf
```

Open either two-page PDF. The [complete consumer project](../examples/first-use/FirstUse.csproj) explicitly sets its framework and uses an exact `PackageReference`, with no source `ProjectReference`. Its [NuGet.Config](../examples/first-use/NuGet.Config) clears other feeds/fallback folders and maps FactsPDF to `../feed`. `NuGetAudit=false` avoids remote audit access during this local-only restore; it is not a security audit result. The SDK must already be installed; repository pack/publish may restore build tools from its normal trusted sources before the isolated consumer step.

The [consumer program](../examples/first-use/Program.cs) buffers conversion before opening the target. To see the unsupported-input path in the same directory:

```sh
printf 'keep original bytes' > preserved.pdf
dotnet bin/Release/net10.0/FirstUse.dll unsupported.html preserved.pdf
# Expected exit code 3 and FPDF1102 on stderr; preserved.pdf still contains the sentinel.
cat preserved.pdf
dotnet "$first_use_dir/cli/FactsPDF.Cli.dll" unsupported.html preserved.pdf --overwrite
# The CLI also exits 3 and preserves preserved.pdf.
```

The consumer's JSON records the loaded FactsPDF assembly identity and the actual
runtime version, framework description, OS, RID, process architecture, target
framework and dynamic-code support/compilation flags. The verifier checks these
against this sample's `net10.0` target and retains them separately from the SDK
version. A newer SDK compiling this sample does not establish execution on a
newer runtime. The flags describe managed dynamic-code capability; they are not
a Native AOT, WASM or JIT trace result.

The consumer demonstrates preservation on conversion errors. Its final `File.WriteAllBytes` is not an atomic-replacement policy for arbitrary file I/O failures. The production CLI retains its existing temporary-file/replace behavior. The sample output JSON identifies the loaded FactsPDF assembly as well as the resulting pages and bytes. Fontless ASCII input requires no extra resources. Keep the temporary directory while inspecting outputs; it is a local example, not an installation into your global package cache.

For automated, independent verification, return to the repository root and use a fresh output directory. Install qpdf and Poppler through your normal trusted system tooling; they are verification tools, not renderer dependencies:

```sh
python3 -m unittest discover -s scripts -p 'test_first_use.py' -v
python3 scripts/verify_first_use.py \
  --package artifacts/packages/FactsPDF.0.1.0-preview.1.nupkg \
  --cli-dll artifacts/first-use-cli/FactsPDF.Cli.dll \
  --dotnet "$(command -v dotnet)" --output artifacts/first-use
```

The verifier creates and removes its own separate temporary workspace and copies only the six source/input files. It allowlists the child process environment, uses an empty MSBuild user extension directory, and rejects repository files in the actual preprocessed import graph. It checks evaluated project properties, actual NuGet assets/source/config/cache paths, cached package SHA-512 and bytes, built and loaded assembly bytes/location, authored full text/page order and bounds, qpdf validity, rasterized pages and consumer/CLI byte equality. Unsupported input must preserve existing/absent targets and produce no PDF stdout. Recovery must reproduce the successful bytes. Reordered real PDFs and altered cached assemblies must fail the relevant checks. `report.json`, the import graph, command logs and PDF/page artifacts record actual results; no visual reference is automatically approved. The normal CI runs this check on the just-packed package and freshly published CLI.

Package acceptance requires a clean checkout, including untracked source even
when Git's user configuration normally hides it. Both package checks bind the
`FactsPDF` ID, version from `Directory.Build.props`, repository URL and exact Git
commit to the current source, require exactly a `lib/<tfm>/FactsPDF.dll` assembly and its
`lib/<tfm>/FactsPDF.xml` API documentation for each declared target (`net8.0`, `net9.0`, `net10.0`, `net11.0`) as consumer assets, and one empty group per target directly under `dependencies`, reject additional
framework dependencies, and compare the packed license/README
with source. Additional NuGet build, analyzer, content and tool assets, including
the root `runtime.json` runtime graph, are rejected.
The consumer also reports the loaded library's informational version and inspects
the staged CLI assembly without invoking its entry point. Both must equal the
package version plus `+` and the same commit. A stale package with a matching stale
CLI fails, as does relabeling its nuspec or mixing a stale CLI with a new library.
The report retains package source and loaded binary identity separately from the
verifier's checkout and SDK/runtime. These checks detect accidental stale or mixed
trusted build artifacts; they are not cryptographic source-to-binary attestation.

The library and CLI use the SDK's default source/resource globs, which do not
honor Git ignore rules. Acceptance rejects ignored untracked files in those
project directories (except their top-level `bin`/`obj` build outputs), and ignored
parent `Directory.Build.props`, `Directory.Build.targets`, `Directory.Build.rsp`
and `Directory.Packages.props` inputs. It rejects `assume-unchanged` and
`skip-worktree` index flags that could hide tracked working-tree changes. This covers
global ignores and `.git/info/exclude`; it is tied to the current project layout.
The same build configuration filenames are conservatively rejected in every
ancestor of the checkout, even if a nearer configuration would shadow one.

The recipe and CI remove only the library and CLI's four generated `bin`/`obj`
directories before restore/build, independently of MSBuild's mutable clean
manifest. Stale generated compiler inputs such as `AssemblyInfo.cs` are then
regenerated; PDFs, reports and packages under `artifacts` are retained. This is a
requirement of the trusted build procedure, not a claim that the verifier proves
arbitrary supplied binaries were built cleanly or attests all build inputs.

The automated verifier reads the expected version and repository target framework
from the clean checkout's explicit `Directory.Build.props` declaration, and the
library's target list from the single unconditional, literal `TargetFrameworks` in
`src/FactsPDF/FactsPDF.csproj` (a reviewed set that contains that repository target),
never from the package under test. It specializes only the temporary consumer copy
with the repository framework and an exact package version. Without `--package`, it
requires the sole `artifacts/packages/FactsPDF.<declared-version>.nupkg`; stale
extra packages fail selection. Conditional, computed or multiple declarations
require a reviewed verifier update. This is a literal declaration reader, not a
general MSBuild evaluator. Its `net11.0` fixture tests exercise these paths
without executing .NET 11; the real .NET 11 run is the `dotnet-11` CI job.

CI additionally builds `tools/FactsPDF.PackageInspector` and supplies its DLL to
`verify_package.py --assembly-inspector`. The tool reads PE metadata without
loading or executing the inspected assembly. Binary identity, target-framework
attribute, exact source informational version, and the unique `System.Runtime`
reference must agree with each declared package asset (`System.Runtime` 8.0, 9.0,
10.0 and 11.0 for the four targets). A real negative fixture keeps only the net10 assets and
changes the net10 DLL's target-framework label to net11; the unchanged runtime
reference must still cause rejection. `verify_package_inspector.py` exercises
that case against the freshly packed local artifact.

The validator's explicit `(net10.0, net11.0)` fixture interface requires separate
metadata checks for both assets and exact target-specific compile/runtime asset
selection. This is separate from the product's declared `net8.0`/`net9.0`/`net10.0`/`net11.0` set and does not
claim cross-target API equivalence or a validated NativeAOT consumer. Existing first-use CLI/library byte comparisons remain intact.

The source declares the unreleased `0.1.0-preview.1` identity. This first-use
verification is not a release candidate or a publication: candidates are built
from their committed version/source, and exact-toolchain validation and registry
publication are separate operations.

### Exact toolchain verification for release preparation

`scripts/verify_release_candidate.py` runs the same fresh, isolated package
consumption with two additional required arguments: `--expected-sdk` and
`--expected-runtime`. Both must be explicit three-part stable versions, without
prerelease/build suffixes, wildcards or defaults. The selected SDK and actual
managed consumer runtime must match them exactly, including the patch number.
Both numeric runtime version and full `FrameworkDescription` must match, so an
RC runtime cannot pass by reporting the same numeric `Environment.Version`.
Missing or invalid expectations fail before consumption; a mismatch produces no
successful report. The original `verify_first_use.py` dev behavior is unchanged.

For example, **only to exercise this entrypoint with the pinned
toolchain and local dev package**, after the clean pack/publish recipe above:

```bash
python3 scripts/verify_release_candidate.py \
  --cli-dll artifacts/first-use-cli/FactsPDF.Cli.dll \
  --dotnet "$(command -v dotnet)" --output artifacts/exact-toolchain \
  --expected-sdk 11.0.100 --expected-runtime 10.0.15
```

For an actual release candidate, obtain the expected versions from the confirmed
official GA toolchain requirements; do not infer them from the artifact, current
date or the observed `dotnet --version` output. No .NET 11 versions are defaulted
or guessed here. Existing clean-source, declared package identity, loaded
assembly SHA/version, byte checks and real PDF/error cases still apply. The
report records `toolchainConstraint` alongside the observed SDK/runtime and
package/source identity and retains `published=false`. This additional constraint
does not turn a dev package or synthetic fixture into a formal candidate, prove
official GA availability, cover Native AOT/WASM, or create a publication receipt.

### Explicit consumer target for compatibility preparation

Both first-use entrypoints accept `--consumer-tfm net11.0` to target only the
temporary external consumer at .NET 11. The consumer must then get the package's `net11.0`
asset; a target the package does not declare is checked against the `net10.0` asset.
Omitting the option keeps the consumer on the repository's declared TFM.
The package version, assets, source SHA and cached/loaded DLL bytes still have
to match the trusted repository contract; the option does not retarget the
library or alter the checked-in example.

The verifier checks the evaluated consumer target, preserves its generated
`consumer.runtimeconfig.json`, and checks that its TFM and Microsoft.NETCore.App
request agree with the actual consumer's target, numeric runtime version and
`FrameworkDescription`. The actual runtime must be in the selected target's
family and at least the requested patch; a newer SDK alone is insufficient.
Strict release verification additionally retains its exact stable SDK/runtime
requirements. Reports distinguish `package.targetFramework` from
`consumerTargetFramework` and retain the runtimeconfig bytes/hash and raw process
outputs. Synthetic .NET 11 fixtures are verifier tests, not .NET 11 execution evidence.

The option neither downloads an SDK nor overrides SDK selection or roll-forward
policy: a .NET 11 toolchain must already be installed and selectable (the
repository's `global.json` is copied into the isolated workspace), or chosen with
`--probe-sdk`/`--probe-runtime` below, as the `dotnet-11` CI job does. The staged
CLI stays on its original target and needs its runtime installed. Native AOT and
WASM remain separate acceptance paths.

For an installed compatibility toolchain that must be selected independently of
the repository SDK, the dev `verify_first_use.py` entrypoint additionally accepts
the paired `--probe-sdk` and `--probe-runtime` arguments. They require exact
versions (stable or prerelease), never floating values. Only the temporary
consumer receives a `global.json` with SDK roll-forward disabled and a pinned
`RuntimeFrameworkVersion` with runtime roll-forward disabled. Repository files
and the default selection policy are unchanged. This managed probe executes the
DLL with `dotnet`, so its temporary project disables unused apphost generation
and does not require a matching apphost pack. The actual selected SDK, generated
runtimeconfig, numeric runtime and full `FrameworkDescription` must all match;
an RC suffix cannot be replaced by a stable label or another RC build.

The following exercises this path with **the pinned SDK and the .NET 10 runtime**
and the already packed dev artifact; it is not a .NET 11 RC result:

```bash
python3 scripts/verify_first_use.py \
  --cli-dll artifacts/first-use-cli/FactsPDF.Cli.dll \
  --dotnet "$(command -v dotnet)" --output artifacts/exact-probe \
  --consumer-tfm net10.0 --probe-sdk 11.0.100 --probe-runtime 10.0.15
```

This records `toolchainConstraint.mode=exact-probe`, both generated configuration
files, actual managed execution and the existing package/source identity. It
does not prove that a supplied version is official or GA, perform a download, or
establish Native AOT/WASM compatibility. Dynamic-code capability flags are not a
JIT trace. The strict release entrypoint rejects these probe arguments and keeps
its stable-only expectations. RC-shaped unit fixtures are only verifier tests;
real RC evidence requires the actual installed official toolchain and successful
consumer execution. A missing SDK/runtime fails without a successful report.

## Library API

After restoring the local package as above, start from `Pdf.Write()`:

```csharp
using FactsPDF;

var pdf = Pdf.Write()                                   // immutable, thread-safe, reusable
    .WithFonts(f => f.Regular(PdfFont.FromFile("fonts/Latin.ttf")).Size(11).Subset())
    .WithImage("logo", PdfImage.FromFile("logo.png"))
    .WithPage(p => p.Letter().Landscape().Margin(0.5, PdfUnit.Inch))
    .WithMetadata(m => m.Title("Inspection report").Author("Koala Facts Trading Pty Ltd"))
    .WithPageFurniture(f => f
        .HeaderLeft("Inspection report", t => t.Bold())
        .FooterRight("Page {page} of {pages}", t => t.Size(9).Color(80, 80, 80))
        .FirstPage(p => p.FooterRight("Page {page} of {pages}")))
    .WithLimits(l => l.MaxPages(200));

byte[] bytes = pdf.ToBytes("<h1>Example</h1><p>Hello PDF</p><img src=\"logo\">");
```

| Writer method | Sets |
| --- | --- |
| `WithFonts(f => …)` | `Regular`/`Bold`/`Italic`/`BoldItalic` ordered fallback chains, base `Size` (default 12pt), `Subset()` |
| `WithImage(name, image)` | An image bound to `<img src="name">`; the same name replaces the earlier image |
| `WithPage(p => …)` | `A4()` (default), `Letter()`, `Size(w, h, unit)`, `Landscape()`/`Portrait()`, `Margin(value, unit)` (default 36pt) |
| `WithMetadata(m => …)` | PDF Info `Title`, `Author`, `Subject`, `Keywords` |
| `WithTaggedPdf(bool)` | Tagged PDF (default `true`): structure tree, marked content, language, title and, when the document can meet it, the PDF/UA-1 identification (`PdfWriteResult.PdfUa`); `false` writes the untagged PDF ([contract](tagged-pdf.md)) |
| `WithHeaderText`, `WithFooterText`, `WithPageNumbers` | Simple centred margin text; page numbers follow the footer as `text \| N` |
| `WithPageFurniture(f => …)` | Six styled regions (`HeaderLeft` … `FooterRight`) with `{page}`/`{pages}`, plus `FirstPage(…)`; exclusive with the simple margin text |
| `WithLimits(l => …)` | Every resource limit, such as `MaxPages`, `MaxElements`, `MaxOutputBytes`, `MaxCssWarnings` |
| `WithUnsupportedSkipped(bool)` | Off by default. On: CSS declarations and HTML attributes that are not implemented are left out and each reported as a `PdfWarning` with `Skipped` set, instead of failing; the PDF may then differ from a browser's page ([contract](css-stylesheets.md#skipping-unsupported-css)) |
| `WithStrict(bool)`, `WithWarnings(handler)` | Strict CSS (default `true`) or non-strict CSS, which drops CSS invalid per the specifications as a browser does and accepts unsupported CSS in style rules that select no element; the handler receives the `PdfWarnings` of each successful conversion ([contract](css-stylesheets.md#strict-and-non-strict-css)) |

Each `With` method returns a new writer and leaves the original unchanged; invalid
arguments fail immediately with `ArgumentException` naming the parameter. Outputs:
`ToBytes`, `ToStream`, `ToStreamAsync` (for streams that reject synchronous
writes, such as an ASP.NET Core response body), `ToBufferWriter` (for example a
`PipeWriter`), and `ToFile`/`ToFileAsync`. All render the complete PDF in memory
first, so unsupported input writes nothing; `ToFile` also writes to a temporary
file in the destination directory and replaces the target only when the file is
complete. Streams are left open and need not be seekable. Load fonts and images
with `PdfFont.FromFile/FromBytes/FromStream` and `PdfImage.FromFile/FromBytes/FromStream`;
they are immutable and can be shared across writers and threads.

Every `csharp` block in `README.md` and in the guides under `docs/` is
compiled against the current library by `DocumentationSnippetTests` (the dated
design records under `docs/superpowers/` excepted), so a renamed or removed SDK
member fails the tests until the example is updated.

## Current content and layout scope

The supported HTML, CSS, text, pagination and PDF features are summarised in the README's
[supported table](../README.md#what-is-supported) and listed record by record in
[Can I Render](https://koalafacts.github.io/FactsPDF/); [feature notes](feature-notes.md) explain each one.

CSS property/value and applicability rules are in the stylesheet guide. Unsupported inputs fail explicitly rather than silently rendering wrong output. Headings use larger text by default, not synthetic bold. Normal whitespace is collapsed; font-aware CJK wrapping has a limited punctuation rule, not full UAX #14 support. A segment wider than the line is rejected rather than clipped or arbitrarily split.

Names are ASCII case-insensitive in the supported HTML grammar. Quoted/unquoted attributes and selected omitted p/body/html end tags are supported. A trailing slash on a non-void, non-svg start tag is ignored as the HTML parser ignores it (`<div/>` opens a div that a later end tag closes); unsupported nesting is an error. Class/id attributes participate in selectors; no attribute executes code. Title remains non-rendering metadata. Character references require a supported name/number and semicolon: amp, lt, gt, quot, apos, nbsp, shy and valid numeric scalars. Without explicit fonts, non-ASCII output is rejected rather than replaced with question marks.

The core does not execute scripts, dynamically compile input, fetch network resources or discover fonts/images implicitly. Font loading is structurally checked but not a complete sanitizer for hostile fonts. This parser is not a general HTML sanitization API.

## Resource limits and diagnostics

Base defaults: 1,000,000 UTF-16 input units; 50,000 elements; depth 128; 1,000 pages; PDF output 16,777,216 bytes; 200,000 display commands; A4 595.28 x 841.89 points and a 36pt margin. Font and CSS limits are documented in their respective guides. These constrain data/work/output, not a guaranteed process-memory ceiling. Fonts, paragraph data, pages, CSS token/declaration structures and output buffers allocate memory; minimum allocation/constant-memory behavior is not claimed.

| Codes | Meaning |
| --- | --- |
| FPDF1001-1003 | Input/element/depth limit |
| FPDF1101-1106 | HTML structure/element/attribute error (FPDF1104, the old character reference error, is retired), or a Tagged PDF warning: an img or svg without alt text (FPDF1105), or opacity, a transform or overlapping flex items that make the PDF untagged (FPDF1106) |
| FPDF1201-1206 | CSS property/value/syntax/source/budget error, or a CSS `@page` value that conflicts with an explicit writer page option |
| FPDF1301-1306 | Text/font availability, layout/page limit, invalid UTF-16, unsupported text processing or invalid page furniture template |
| FPDF1401 | Output-byte or display-command limit |
| FPDF1501-1508 | Font format, resource, mapping, embedding-permission, subsetting, styled text with no chain to draw or synthesize it from (1507), or an unbound `@font-face` source (1508) |
| FPDF1601-1604 | Image format/support, resource limits or missing explicit binding |

Not every integer in a displayed range needs a distinct public API guarantee. Refer to exact guide tables and exception messages. Offsets are supplied where available, with inline CSS anchored to its HTML element; glyph and wrapping failures in body text (`FPDF1301`, `FPDF1302` unbreakable segments, `FPDF1304`, `FPDF1305`, `FPDF1504`) point at the element whose text caused them, and so do the layout fit failures `FPDF1302` "Paragraph margin, box padding and first line cannot fit on a page", "Report panel top margin and first line cannot fit on a fresh page" (the paragraph or list item) and "Line height exceeds the usable page height" (the element with the tallest line height on that line), as does `FPDF1401` when the display command limit is reached by a paragraph line, list item, heading, table cell or box paint, and when `MaxOutputBytes` is crossed while a box's background, border, rounded corners or outline is painted (the box) or a disc, circle or square list marker is painted (its list item), or a text decoration is painted (the paragraph whose underlined, struck or overlined text it is). The paint-stage `FPDF1302` failures "Patterned border is too thin to paint" and "Invalid report outline geometry" point at the box, table, table cell or image whose border or outline it is; "Text decoration is too short to paint" and "Linked text must have a visible bounded PDF annotation rectangle" point at the paragraph of that text. `FPDF1303` (page limit exceeded) points at the paragraph, list item, heading, panel, image or table whose content needed the page past `MaxPages`. Text outside any element, and page text such as header, footer, page numbers and furniture, has no HTML offset: -1. `TextErrorLocationTests`, `LayoutErrorLocationTests`, `PaintErrorLocationTests`, `PageLimitLocationTests`, `DisplayLimitLocationTests`, `PaintByteLimitLocationTests` and `ListMarkerByteLimitLocationTests` pin this. These are development contracts, not complete browser error classification. `ErrorCodeCatalogTests` fails when the source uses a code this table does not cover, or a row names a code the source no longer uses.

## Native AOT and verification

Linux x64 (requires native compiler and platform dependencies):

```sh
dotnet publish src/FactsPDF.Cli/FactsPDF.Cli.csproj -c Release -r linux-x64 -p:PublishAot=true -o artifacts/native
artifacts/native/FactsPDF.Cli examples/first-document.html artifacts/first-document.pdf
```

Windows x64 requires the .NET SDK and [Visual Studio 2022 or later with the Desktop development with C++ workload](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/#prerequisites). In PowerShell, from the repository root:

```powershell
dotnet publish src/FactsPDF.Cli/FactsPDF.Cli.csproj -c Release -r win-x64 -p:PublishAot=true -o artifacts/windows-native
& ./artifacts/windows-native/FactsPDF.Cli.exe examples/first-document.html artifacts/windows-sample.pdf
```

The separate `windows-native-aot` CI job builds that executable on `windows-latest`. [Its verifier](../scripts/verify_native_aot.py) checks AMD64 PE32+ metadata, copies only `FactsPDF.Cli.exe` into an otherwise empty temporary directory and executes it directly, without a `dotnet` launcher or adjacent managed assemblies. The actual AOT publish plus successful isolated execution establish the evidence; a PE signature alone does not distinguish Native AOT from a managed apphost.

Independent Windows PDF inspection uses `pdfinfo`, `pdftotext` and `pdftoppm` from the [official MSYS2 UCRT64 Poppler package](https://packages.msys2.org/packages/mingw-w64-ucrt-x86_64-poppler). CI pins the [MSYS2 setup Action](https://github.com/msys2/setup-msys2) to a full commit and installs through normal signed `pacman` repositories. These tools are verification dependencies only. To run the same check locally on Windows, install that package in your existing trusted MSYS2 installation, put its `ucrt64\bin` directory on the current process PATH, and use a fresh output directory:

```powershell
python -m unittest discover -s scripts -p test_native_aot.py -v
python scripts/verify_native_aot.py --executable artifacts/windows-native/FactsPDF.Cli.exe --output artifacts/windows-aot-evidence
```

The check requires a real Windows x64 host. It inspects both pages of the existing ASCII sample through Poppler, verifies repeat bytes, rejects an actual reordered PDF, and tests the exact unsupported-script diagnostic with exit 3, empty stdout and preservation of existing/absent targets. Successful conversion after failure must replace the preserved sentinel with the original successful PDF bytes. The job retains publish/tool versions, command logs, hashes, PDFs and page previews, and emits a small result summary without embedding PDF bytes. A Linux test run is not Windows execution evidence; the corresponding Windows CI job must pass on the commit being evaluated.

The same verifier is RID-aware (`--rid`, default the host): it checks the executable header for the target (PE32+ AMD64/ARM64, ELF64 x86-64/AArch64, thin 64-bit Mach-O x86_64/arm64), refuses to run on a host that is not that OS and architecture, stages only the executable and runs the identical two-page, diagnostic, preservation and recovery checks. The [`native-aot-platform-matrix` workflow](../.github/workflows/native-aot-platform-matrix.yml) publishes `-r <rid> -p:PublishAot=true` and runs that verifier plus `verify_native_feature_paths.py` natively on `osx-arm64` (`macos-15`), `osx-x64` (`macos-15-intel`; `macos-13` is retired), `linux-arm64` (`ubuntu-24.04-arm`) and `win-arm64` (`windows-11-arm`, Poppler/qpdf from the signed MSYS2 CLANGARM64 repository). Pull requests skip `osx-arm64`, because GitHub often has no arm64 macOS runner; it runs on pushes to `main` and by hand (`gh workflow run native-aot-platform-matrix.yml --ref <branch>`). `osx-x64` takes Poppler and qpdf from conda-forge because Homebrew has no Intel binaries. Linux x64 and Windows x64 stay in `ci.yml`. It runs only for changes under `src/`, `shared/`, `examples/`, the verifier scripts or the workflow, uses no secrets or extra permissions and never publishes a release. Locally, on a matching host:

```sh
dotnet publish src/FactsPDF.Cli/FactsPDF.Cli.csproj -c Release -r osx-arm64 -p:PublishAot=true -o artifacts/native
python scripts/verify_native_aot.py --rid osx-arm64 --executable artifacts/native/FactsPDF.Cli --output artifacts/native-aot-evidence
```

A header check cannot tell Native AOT from a managed apphost on ELF or Mach-O either; the evidence is the real `PublishAot` build plus isolated execution on the matching runner. The Chinese/Unicode font check (`verify_unicode.py`) still runs only on Linux x64.

These AOT binaries still use platform libraries. The Windows acceptance covers this ASCII/diagnostic slice, not every font/resource combination or Windows architecture. Windows/Linux/macOS also run managed tests; the AOT matrix above covers the same ASCII/diagnostic and feature-path slice per RID, not every font or resource combination. The separate [browser WASM probe](browser-wasm-probe.md) has protected-browser execution evidence for the shared engine; it is an experimental probe, not a published WASM SDK. The [Node/CLI probe](node-cli-probe.md) similarly validates subprocess integration. Other language bindings remain planned.

CI independently inspects real output using qpdf/Poppler and, for subset inspection, fontTools. Those are verification-only tools, not runtime parser/font/PDF dependencies. The stylesheet workflow compares a bilingual stylesheet template against a hand-authored inline equivalent, including exact bytes/text/pixels. Fonts are not committed or uploaded as standalone files. Local NuGet validation checks exact license/README content and no runtime package dependencies, then actually restores/builds/runs an independent package consumer outside repository build inheritance. The first-use check above records package and runtime provenance. No registry publication occurs and all licensing release gates remain.

Historical execution evidence is retained in the first-renderer, Unicode, subsetting and CSS ledgers. A green run for one commit is not proof for later changes. Performance observations identify their exact source/corpus/environment; no universal throughput, cold-start or peak-memory guarantee is created by these documents.

Explicit font-weight/font-style selection and independent four-role chains are documented in the [font style guide](font-styles.md).

Decimal/disc lists, nesting, marker geometry and list pagination limits are documented in the [list guide](lists.md).

### Byte parity with main

`node scripts/parity.ts` (Node 24, the .NET SDK and Python 3) builds the CLI
from `origin/main` in a temporary git worktree and from your working tree, then
renders every `examples/*.html` with both, in three option sets:

- default options;
- DejaVu Sans with `--subset-fonts --page-numbers --header-text H --title T`
  and `--page-size letter --landscape --margin 20mm`;
- `--page-furniture examples/business-page-furniture.json --page-width 148mm
  --page-height 210mm` with the fully embedded font.

The last two also supply the `scripts/png_fixtures.py` images. The check fails
when any exit code, stderr text or PDF byte differs, when a CLI run crashes, or
when an option set renders no example at all; it writes `parity.json` to its
work folder. Options: `--base <ref>` (default `origin/main`), `--font <path.ttf>` (default
`/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf`), `--work <dir>` (a folder
outside the repository, default the system temp folder; each run uses a new
subfolder of it), `--jobs` (default the CPU count, at most 8), `--dotnet` and
`--python`.

An intended change of a known kind is declared with `--expect <kind>`, or in CI
with a `Parity-Expect: <kind>` trailer in the PR's head commit message (the
`byte-parity` job passes `--expect-from HEAD^2`). A declared kind accepts only
differences of exactly that kind, every other difference still fails, and a
declared kind that is never observed fails the run. Kinds:
`location-added`: a failing run's stderr gains `Location: line L, column C.`
lines and is otherwise identical, with the same exit code and no PDF on either
side. `new-example-rendered`: a newly added example the old CLI rejects and the
new CLI renders. `th-default-centred`: both CLIs render an existing example
that contains a `th`, with different PDF bytes (header text centred as in
Chrome). `inline-replaced-baseline`: both CLIs render an existing example with
an `img` or `svg`, with different PDF bytes (default-inline images on the line
box baseline, with the strut's descent below, as in Chrome).
`orphans-widows-initial-2`: both CLIs render an existing example with the same
stderr apart from the page and byte counts of the `Wrote` line but different
PDF bytes, or one side renders and the other fails only with `FPDF1302:
Decorated box fragment exceeds the usable page area.` (the moved break leaves
a decorated box's bottom padding and border without room, or now gives them
room); declared once by the change that gave every paragraph the CSS initial
`orphans:2;widows:2` (its PR lists every such example and set). Any other PDF
byte or exit-code change has no kind and always fails.

CI runs it on every pull request against the PR's base (the merge commit's
first parent). A PR that changes output on purpose fails this job by design:
its body lists each difference from `parity.json` and why, and the owner
decides whether to merge it.

### User-agent defaults against Chrome

FactsPDF must start from the same element defaults as a browser's user-agent
stylesheet, and does: they are the user-agent stylesheet in
`src/FactsPDF/Css/UserAgentStyleSheet.cs`, the lowest cascade origin
([css-stylesheets](css-stylesheets.md#user-agent-stylesheet)). This is the check
that keeps it equal to Chrome's. `tests/fixtures/ua-defaults/corpus.json` holds one synthetic probe
per supported element plus the contexts that change a default (nested lists,
`section > h1`, `th` and `td`, `caption`, `dt`/`dd`, `q` in `q`, the inline
elements, `img`, `svg`, `hr`, `br`). Each probe is a tiny document with some
text, the element with text and more text; only `font-family` is authored, so
every value is a default. Two layers check it:

- **Computed values, in every `dotnet test`, no browser**
  (`UaDefaultsTests`): `chrome-computed.json` is a committed snapshot of
  Chrome's `getComputedStyle` for each probe element (display, margins,
  paddings, border widths and styles, font size, weight and style, line height,
  text alignment and decoration, vertical alignment, list marker, white space,
  in pt). The test parses each probe with FactsPDF and compares the element's
  resolved defaults from the document model with the snapshot. A property that
  FactsPDF does not model keeps its CSS initial value and differs only where
  Chrome sets another one, recorded as "not modelled". A guard test fails when
  an element that `HtmlDocumentReader` or `TableMarkup` supports has no probe.
- **Rendered geometry, CI only** (`scripts/ua_defaults_browser_differential.py`,
  workflow `ua-defaults-differential.yml`): prints every probe to
  PDF with headless Chrome and with the CLI using the same DejaVu Sans faces,
  and compares the first baseline, the baseline gaps before, at and after the
  element, the x of text that starts a text run, and the font size and face.
  The same run reads the live Chrome's computed values and fails with a diff
  when they differ from the committed snapshot, which is how a Chrome change
  or a stale snapshot is caught.

`tests/fixtures/ua-defaults/known-differences.json` lists every difference that
exists today (six computed entries: the `hr` inset keyword, `tfoot` and `colgroup`;
22 geometry entries, all the 2px table cell spacing), each with a one-line reason (`computed` entries: element,
property, Chrome value, FactsPDF value; `geometry` entries: probe, metric,
Chrome value, FactsPDF value). Both layers fail on a difference that is not
listed and on a listed difference that no longer occurs, so the list can only
shrink; a change that moves FactsPDF closer to Chrome deletes the entries it
fixes. Run:

```sh
dotnet test tests/FactsPDF.Tests -c Release --filter FullyQualifiedName~UaDefaultsTests
dotnet build src/FactsPDF.Cli -c Release
python3 scripts/ua_defaults_browser_differential.py   --cli src/FactsPDF.Cli/bin/Release/net10.0/FactsPDF.Cli --fonts-dir /usr/share/fonts/truetype/dejavu
```

The script needs Chrome or Chromium (found on `PATH`, or `--chrome`, or the
`FACTSPDF_CHROME` environment variable), `pypdf`, and the four DejaVu Sans faces
(`fonts-dejavu-core` and `fonts-dejavu-extra`; `--fonts-dir` or
`FACTSPDF_DEJAVU_DIR`). To regenerate after a deliberate change:

- Chrome snapshot: `--update-snapshot` rewrites `chrome-computed.json` from
  the live Chrome (add `--snapshot-only` to skip the geometry layer); review
  the diff before committing.
- Known differences: `FACTSPDF_UA_UPDATE=1 dotnet test ... --filter
  FullyQualifiedName~ComputedDefaultsMatchChromeExceptKnownDifferences`
  rewrites the `computed` section and `--update-known` the `geometry` section.
  Both keep the reason of a difference that still exists and write
  `unclassified` for a new one, which the checks reject until it has a reason.

### Can I Render cases against Chromium

The `compat-render.yml` workflow renders `tests/compat/*.json` with both the
in-process compatibility host (`tools/FactsPDF.CompatHost`) and pinned Chromium inside
the Playwright Noble container (`mcr.microsoft.com/playwright:v1.64.0-noble`),
judging against control pages and comparing rasters through a content-addressed store
(`tools/compat-render/store.ts`). Baselines in `tests/compat/known-gaps.json` come
only from that container; Chromium on Windows and macOS must match them too. See
[compatibility-site](compatibility-site.md#rendering-cases) for the outcomes, flags,
and shard merge contract.

```sh
npm ci --prefix tools/compat-render
npm test --prefix tools/compat-render
dotnet test tests/FactsPDF.Tests -c Release -f net10.0 --filter CompatHostTests
dotnet build tools/FactsPDF.CompatHost/FactsPDF.CompatHost.csproj -c Release
node tools/compat-render/run.ts --host tools/FactsPDF.CompatHost/bin/Release/net10.0/FactsPDF.CompatHost.dll --store .compat-store --out artifacts/compat-render
node tools/compat-render/merge.ts artifacts/compat-render
```

Pass `--only <text>` to `run.ts` when iterating on one subset locally (omit `merge.ts`, which requires all cases).

#### Grammar compatibility suite and baseline gate

The `compat-render-grammar.yml` workflow runs 37,882 specification-grammar cases across 16 shards inside
`mcr.microsoft.com/playwright:v1.64.0-noble` and gates merges on `compat/baseline/` and
`compat/regressions.json`. Committed files under `compat/baseline/` must come only from that reference
Playwright Linux container. To run the suite or inspect a baseline locally:

```sh
node tools/compat-render/run.ts --suite grammar --host artifacts/compat-host/FactsPDF.CompatHost --store .compat-store --out artifacts/compat-grammar --no-differs
node tools/compat-render/baseline.ts artifacts/compat-grammar --baseline compat/baseline
```

An engine change moves these baselines, and the gate stays red until the same pull request commits the new ones.
Once both baseline workflows of the pushed commit have finished, copy their results in with
`node tools/compat-render/sync-baseline.ts` (needs an authenticated `gh`). It lists the cases that got worse, which
need a fix or a reasoned entry in `compat/regressions.json`. Merge only after the pull request's Linux and Windows CI
passes; macOS may be checked afterwards.

#### WPT compatibility suite and baseline gate

The `compat-render-wpt.yml` workflow fetches the pinned WPT checkout into `.wpt-checkout/`, imports
and runs 23,671 CSS/HTML rendering cases across 16 shards inside
`mcr.microsoft.com/playwright:v1.64.0-noble`, and gates merges on `compat/baseline/wpt/` and
suite-scoped entries in `compat/regressions.json`. Committed files under `compat/baseline/wpt/`
must come only from that reference Playwright Linux container. To fetch WPT, run the suite, or
verify the baseline locally:

```sh
node tools/compat-render/wpt/fetch.ts --out .wpt-checkout
node tools/compat-render/run.ts --suite wpt --wpt .wpt-checkout --host artifacts/compat-host/FactsPDF.CompatHost --store .compat-store --out artifacts/compat-wpt --no-differs
node tools/compat-render/baseline.ts artifacts/compat-wpt --suite wpt --wpt .wpt-checkout --baseline compat/baseline/wpt
```

#### Computed compatibility report and Can I Render site

`tools/compat-render/report.ts` computes `report.json` (`schemaVersion: 2`) deterministically from
`compat/baseline/`, `compat/baseline/wpt/`, `compat/product.json`, `tests/compat/`, and optional
per-page differ PNGs (`tools/compat-render/png.ts`) exported by `tools/compat-render/run.ts` when
`--no-differs` is omitted:

```sh
node tools/compat-render/report.ts --out artifacts/report.json
cd site && npm run verify
```

## Document map

Guides that README and the pages above do not already link. Historical pages
record evidence for one finished milestone; only broken links in them are fixed.

`node scripts/check-docs.ts` (Node 24) fails on a broken relative link or
anchor, a doc under `docs/` that README does not reach, or a named repository
path that does not exist; CI runs it with its tests.

`node scripts/check-workflows.ts` fails when a workflow that runs on
`pull_request` has no top-level `concurrency` group keyed on `github.ref` with
an explicit `cancel-in-progress`, so a new push to a pull request cancels the
runs it supersedes. The browser and CSS evidence workflows key every other run
(pushes to `main`, manual dispatches) on the run id, so none of those is
cancelled. CI runs the check with its tests.

Scripts, site modules and their tests are `.ts` files that Node 24 runs directly
(`.js` for a file a browser loads unbundled). `node scripts/check-module-files.ts`
fails when a `.mjs` or `.mts` file is checked in; CI runs it with its test.

Current guides:

- [CSS Syntax Core](css-syntax-core.md), its [compatibility scope](css-syntax-compatibility.md) and [quality gates](css-syntax-quality-gates.md): the CSS tokenizer and parser contract, for contributors.
- [CSS visual differential](css-visual-differential.md) and [box-model visual oracles](css-box-model-visual-oracles.md): browser comparison checks run in CI.
- [Document acceptance](acceptance/README.md), its [performance protocol](acceptance/performance-baseline.md) and [review notes](acceptance/review-notes.md): the acceptance corpus tools.
- [Operations report sample](operations-report-sample.md): the synthetic reading sample.
- [NuGet publishing](nuget-publishing.md): how the owner-run publish workflow works.
- Packaged readmes, copied into private archives: [examples](private-examples-readme.md), [managed CLI](private-managed-cli-readme.md), [Native AOT CLI](private-native-cli-readme.md).

Historical milestone records:

- Box model: [block box tree](block-box-tree.md) ([ledger](block-box-tree-ledger.md)), [layout geometry](block-layout-geometry.md) ([ledger](block-layout-geometry-ledger.md)), [painting](box-fragmentation.md#box-painting-model) ([ledger](block-painting-ledger.md)), [fragmentation ledger](box-fragmentation-ledger.md), [line-box fix](css-inline-linebox-fix.md).
- Performance milestones: [M9 guards](m9-layout-resource-guards.md) ([ledger](m9-layout-resource-ledger.md)), [M10](m10-glyph-wrapping.md), [M11](m11-line-at-a-time-wrapping.md), [M12](m12-direct-placed-text.md).
- Self-reviews: [first renderer](review-first-renderer.md), [font subsetting](review-font-subsetting.md); [CSS Syntax ledger](css-syntax-development-ledger.md).
- Implementation plans: [CSS stylesheets](superpowers/plans/2026-10-10-css-stylesheets.md), [CSS Syntax Core](superpowers/plans/2026-10-10-css-syntax-core.md), [font subsetting](superpowers/plans/2026-10-10-font-subsetting.md), [Unicode fonts](superpowers/plans/2026-10-10-unicode-fonts.md), [M9 layout resources](superpowers/plans/2026-10-11-m9-layout-resources.md).
- Design records, by date: [first renderer](superpowers/specs/2026-10-10-first-renderer-design.md), [Unicode fonts](superpowers/specs/2026-10-10-unicode-fonts.md), [font subsetting](superpowers/specs/2026-10-10-font-subsetting.md), [CSS stylesheets](superpowers/specs/2026-10-10-css-stylesheets.md), [CSS Syntax Core](superpowers/specs/2026-10-10-css-syntax-core-design.md), [block box model](superpowers/specs/2026-10-10-block-box-model-design.md), [font roles](superpowers/specs/2026-10-17-explicit-bold-font-roles-design.md), [JPEG](superpowers/specs/2026-10-18-bounded-jpeg-design.md), [heading keep](superpowers/specs/2026-10-20-heading-first-paragraph-f1-design.md), [page numbers](superpowers/specs/2026-10-20-page-numbers-f2-design.md), [page headers and footers](superpowers/specs/2026-10-20-static-page-margins-f3-design.md), [combined report](superpowers/specs/2026-10-20-combined-bilingual-report-f4-design.md), [PNG](superpowers/specs/2026-10-24-png-transparency-design.md), [table image cells](superpowers/specs/2026-10-24-table-image-cells-design.md), [spanning cells](superpowers/specs/2026-10-24-rich-spanning-table-cells-design.md), [row fragmentation](superpowers/specs/2026-10-24-table-row-fragmentation-design.md), [site theme](superpowers/specs/2026-10-27-caniuse-theme-design.md).
