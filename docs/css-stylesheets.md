## Fixed-column table-cell inherited text wrapping (source candidate)

Explicitly bounded `td/th` can declare `white-space`, `word-break` and `overflow-wrap` on the cell itself. Computed winners reach its anonymous text and flat `p` by inheritance; child paragraphs can override or reset them. Measured column content widths and existing `TextLines.Wrap` produce real PDF spaces, glyph positions, wraps, repeat headers and page breaks, rather than silently accepting declarations. This removes the need to insert a styled `p` in every table cell of a commercial report.

Bounded values only: `white-space:normal/nowrap/pre-line/pre-wrap/pre`, `word-break:normal/break-all/break-word` and `overflow-wrap:normal/break-word/anywhere`. No break-spaces/keep-all, structural `table/col/colgroup/tr/thead/tbody/tfoot`, inline spans or list CSS. Invalid values/contexts and unfittable nowrap cells fail without modifying prior PDF bytes or stream position.

A [24-row real report](../examples/report-cell-text-flow.html) and independent [paragraph-style control](../examples/report-cell-text-flow-oracle.html) are covered by [NUnit geometry, multipage, cascade and recovery tests](../tests/FactsPDF.Tests/TableCellTextFlowTests.cs). Engine source [19c6e35eb2987aa84fc7b5ff16b2ccad57630c60](https://github.com/KoalaFacts/FactsPDF/commit/19c6e35eb2987aa84fc7b5ff16b2ccad57630c60); exact CI, independent review, main verification and release are distinct. All three Can I Render records remain partial.

## First-line indentation in fixed-column table cells (source candidate)

`text-indent` can now be declared on explicit fixed-track `td`/`th` cells and their flat `p` descendants. The cell's value is inherited by anonymous text and nested paragraphs. The winning nonnegative physical, `%`, `em` or `rem` length changes the measured first PDF line, wrapping, alignment and page continuations; later broken/wrapped lines do not re-indent and the cell background stays in place. Percentages use the **actual measured cell/paragraph content width**, not page width. Existing cascade, `!important` and `inherit/initial/unset` apply. This extends the existing partial `text-indent` behavior rather than creating a full CSS Text implementation.

Only explicit-column table cells and their flat paragraphs are in scope; `table/col/colgroup/tr/thead/tbody`, lists and inline `span` do not gain text-indent. Negative/hanging, `calc()`, each-line/hanging flags and impossible first-line geometry still fail with preserved previous PDF bytes and stream position.

The [multi-page service register](../examples/report-cell-text-indent.html) has an [independent computed-point control](../examples/report-cell-text-indent-oracle.html). Real PDF byte parity, glyph X positions, inherited/important styles, repeated headers and protected failures are exercised in [TableCellTextIndentTests](../tests/FactsPDF.Tests/TableCellTextIndentTests.cs). Source [7282c0839235443ab49935cb0f2e8092117786a1](https://github.com/KoalaFacts/FactsPDF/commit/7282c0839235443ab49935cb0f2e8092117786a1); exact-head CI, independent review and main merge remain separate gates.

## Fixed-table computed em/rem widths and padding (source implementation)

Within the existing explicit-track table renderer, a `table` may use computed `em`/`rem` for `width` and padding; a `col` may use those units for `width` only. The table's `em` is its own final computed font size, the column's `em` is its inherited `colgroup` font size, and `rem` uses the computed `html` root. Cascade and `!important` choose the winning declarations before converting these units to points. The strict table content-width sum, cell geometry, painting, repeated headers and pagination operate on the resolved lengths.

This does not allow `font-size` on a void `col`, missing/auto columns, cell `width`, relative row/group box properties, `calc()`, negative values, or automatic track sizing. Unsupported inputs remain explicit errors with protected prior PDF output. The same-source [multi-page invoice](../examples/report-table-relative-tracks.html) and its independent [point-based oracle](../examples/report-table-relative-tracks-oracle.html) exercise actual HTML-to-PDF layout.

## Bounded attribute selectors for report templates (source implementation)

The renderer matches accepted HTML attributes with `[name]`,
`[name=value]`, `[name^=value]` (prefix), `[name$=value]` (suffix),
`[name*=value]` (substring), `[name~=value]` (complete whitespace-separated
word), and `[name|=value]` (exact or followed by a hyphen). Values may be CSS
identifiers or quoted strings, with optional `i` (ASCII-case-insensitive) or
`s` (case-sensitive) flags on comparisons. The default is case-sensitive.
HTML attributes are decoded before matching. `~=` uses ASCII whitespace only;
`|=` is useful for `lang` such as `en` or `en-AU`. Empty non-equality
operands deliberately reject. Empty equality strings are valid.

Supported attribute names are `href`, `src`, `alt`, `hidden`, nonempty
`data-*` names and the other global attributes that print nothing (`id`,
`class`, `title`, `lang`, `role`, `aria-*`, `tabindex`, ...; see
[HTML tree construction](#html-tree-construction)). Attribute names are
ASCII-insensitive; attribute values with the `i` flag fold **ASCII letters
only**, not arbitrary Unicode. All operators compose with supported type,
class, ID, comma, descendant and direct-child selectors and contribute
class-level specificity. Existing `!important`, cascade, inheritance and
match-operation budgets remain effective. Real PDF text, borders, padding,
images, and continued report boxes consume the winning styles.

Unsupported HTML attributes, other operators (`!=`), multiple/unknown flags,
malformed/whitespace-split operators, empty non-equality operands, unsupported
pseudo-classes, sibling combinators and nested selectors fail explicitly with FPDF1203;
no network access or full CSS Selectors claim. This remains a **partial**
selector capability. [The 44-entry operator invoice example](../examples/report-attribute-operators.html)
and [independent inline control](../examples/report-attribute-operators-oracle.html)
are compared in [real PDF, cascade, image, TrueType and fail-safe tests](../tests/FactsPDF.Tests/AttributeOperatorReportTests.cs).
Initial presence/equality implementation: `d7fee5d311f9abebccf37a58c3c9198de78750e8`;
operator-family engine source: `845ab1799149e8b833306f2e49b3f8b240d699c8`. CI, independent review
and the actual merged main are separate evidence.

## Bounded PDF last-line alignment (source implementation)
 
A controlled report paragraph/heading or flat fixed-column table cell may set
`text-align-last:center`, `right`, `left`, `start`, `end`, or `justify`.
The winning inherited value applies to the *last and explicit-break lines*
in the actual PDF: X coordinates use measured glyph widths; `justify` uses
the same U+0020 word-space glyph advances as the existing auto-wrap path.
`auto` is the default and preserves the previous final-line positioning and
PDF bytes. Wrapped interior lines keep ordinary `text-align`. CSS specificity,
`!important`, and `inherit/initial/unset` remain supported.

This is horizontal LTR only; no CSS Text Level 3/general browser alignment,
RTL/bidi, CJK inter-character justification, inline-span declarations,
unsupported values or new table layout. Invalid input fails without
replacing the existing destination. The
[44-record multi-page input](../examples/report-last-line-alignment.html),
[independent manually broken control](../examples/report-last-line-alignment-oracle.html),
and [NUnit PDF, cascade, table, geometry and recovery checks](../tests/FactsPDF.Tests/LastLineAlignmentReportTests.cs)
exercise actual content and fail-safe behavior. Initial implementation
[61da678f](https://github.com/KoalaFacts/FactsPDF/commit/09a186b4e6f33355db3014ef0b0fcd61df224bc3).
 
## Bounded physical outlines for report panels

### Report-panel outline paint (source-only)

Use `outline:2pt dotted #285d91;outline-offset:3pt` on an ordinary
`div/section/article/blockquote` outside list/table ancestry. The
`outline-width/style/color` longhands are independent cascade winners;
shorthand omission resets width/style/ink to medium/none/currentColor.
`!important` and CSS-wide `inherit/initial/unset` are supported.
The visible PDF stroke is outside the border box (painted after all box
backgrounds and borders so later sibling backgrounds do not cover it): it
does not consume layout width, shift searchable text or change page count. Side outlines
continue on page fragments, with top/bottom strokes only on first/last
fragments. Default/none preserves existing PDF bytes.

Paragraphs, headings and `pre` outside lists and tables take outlines too. Widths and offsets
use physical pt/px/mm/cm/in/pc/q and are snapped to whole CSS pixels as Chrome computes them (see
[border width snapping](#border-and-outline-width-snapping)); a width has no upper bound. A negative
offset draws the outline inside the border box and stops at the box's centre on each axis (Chrome
158: `-15px` on a 150x20px box insets it 15px and 10px); a negative offset that is not a whole number
of pixels fails `FPDF1202`. `solid`, `dashed`, `dotted`, `double`, `groove`, `ridge`, `inset`, `outset` and
`auto` are accepted, with any supported colour including [translucent colours](#translucent-colours):
Chrome paints the dashed and the banded styles as those borders of the outline box (the border box
grown by the offset and the width), and so does FactsPDF, with the same
[dashes and bands](#double-groove-ridge-inset-and-outset-borders). A banded outline in `currentcolor`
uses Blink's dark and light shades of the text colour (for example `#222222` becomes `#000000` and
`#767676`). `outline-style:auto` paints Chrome's focus ring independently of `outline-width`: an
opaque white two-CSS-pixel rounded stroke on the border box, and a two-CSS-pixel stroke in the
outline colour one CSS pixel inside it, with a three-CSS-pixel corner radius. Outlines paint on
ordinary report boxes, inline boxes, list items, tables, images and the `@page` area; one that
reaches past the sheet is cut off by the page, as in Chrome. Still failing: `hidden` (`FPDF1202`),
em/rem/percentage widths and offsets (`FPDF1202`) and outlines on boxes with rounded corners
(`FPDF1201`). Resets that remove an outline (`a{outline:none}`, `img{outline:0}`,
`outline-style:none|initial|unset`, any width, colour or offset) leave the PDF bytes unchanged
(`OutlineNoneResetTests.cs`).

An outline on an inline element (`<span style="outline:1px solid red">`) surrounds the element's own
border box on its line, takes no room and paints above the text, as in Chrome. Still failing
(`FPDF1201`): an element on more than one line, rounded corners, a taller image or inline-block inside, a block inside, and an empty element (`InlineOutlineTests.cs`).

[44-record report](../examples/report-outlines.html),
[independent longhand oracle](../examples/report-outlines-oracle.html),
[NUnit/CLI/TrueType/negative tests](../tests/FactsPDF.Tests/ReportOutlineTests.cs),
and native AOT/qpdf/Poppler verification exercise the actual PDFs.
Core source `bc30878b275c6dc3f6fdf0fe2b33366277a4c30c`.


## Bounded combined PDF text-decoration lines (source only)

Controlled business report paragraphs, headings, inline text and flat table
cell text accept `text-decoration-line` with standalone `none` or **1–3
distinct** `underline`/`line-through`/`overline` values in any order.
The `text-decoration` shorthand accepts the same line set, optionally one
colour ([translucent colours](#translucent-colours) included), one solid/dashed/dotted stroke and one bounded 0.2–12pt
computed thickness. Omitted shorthand terms reset as before, and
`inherit`/`initial`/`unset`, specificity and `!important` apply to
the line set as one CSS property. Underline offset changes only the underline.

Each selected line paints an independent, page-local, measured-width PDF
path on searchable text and consumes one `MaxDisplayCommands` slot;
legacy single-line and none PDF bytes remain unchanged. Duplicate lines,
`none` mixed with a line, extra width/colour/style terms, unknown lines,
unsupported CSS values and unmatched invalid rules reject `FPDF1202`.
Standalone images reject `FPDF1201`. Failures preserve existing output.

The [44-entry quote](../examples/report-combined-text-decorations.html) matches the
[independently written longhand control](../examples/report-combined-text-decorations-oracle.html) byte-for-byte in
[NUnit PDF/TrueType/CLI/negative tests](../tests/FactsPDF.Tests/CombinedTextDecorationReportTests.cs).
Engine source [`2d18399e`](https://github.com/KoalaFacts/FactsPDF/commit/2d18399e25c65267431f0decc7fe716dde82688a);
not full CSS Text Decoration.

### Bounded PDF underline offset

The independent CSS property `text-underline-offset` moves the **actual
measured PDF underline** below the text baseline, without moving glyphs,
overlines or strike-throughs. `auto` (the default) preserves the legacy
font-relative underline position and byte-identical output. A nonnegative
`pt/px/mm/cm/in/pc/q` value or computed `em` (final element font size) /
`rem` (final HTML root font size) must resolve to **0–24pt**. For example,
`text-decoration:underline dotted #285d91;text-underline-offset:2pt`
draws the dotted underline 2pt below the baseline.

This bounded, inherited CSS longhand uses ordinary source order,
specificity, `!important`, `inherit`/`unset` and `initial` reset.
It applies to already-supported underline-bearing paragraph, heading, inline
text and flat table-cell text; line wrapping and page-local decoration
fragments continue through existing layout and paint. It does not add CSS underline-position or browser propagation.
Negative offsets, percentages, `calc()`, `from-font`, computed values above
24pt and standalone-image use fail explicitly; conversion errors preserve the
previous destination PDF.

The [44-row, multipage quotation](../examples/report-underline-offset.html)
uses computed `em`/`rem` and has an
[independent absolute-point PDF control](../examples/report-underline-offset-oracle.html).
[Actual PDF geometry, font, CSS, CLI and recovery tests](../tests/FactsPDF.Tests/UnderlineOffsetReportTests.cs)
are tied to engine source
[`b8f9b938`](https://github.com/KoalaFacts/FactsPDF/commit/b8f9b938ec42b108fb6f325715a4dd9b692e027d).


## Bounded printable text-decoration thickness (source only)

For business quotations and approval corrections, `text-decoration-thickness`
now controls the **actual measured PDF stroke width** of one existing
underline, overline or strike-through. The value is `auto` (legacy
font-relative width), or a positive physical `pt/px/mm/cm/in/pc/q`,
computed element `em` or root `rem` length, bounded **0.2–12pt**.
For example, `text-decoration:underline dashed #285d91 1pt` includes the
optional fourth shorthand component, and
`text-decoration-thickness:0.1em` computes from the final element font.
A shorthand without an authored width resets it to `auto`.
Specificity, source order, independent `!important` and
`inherit/initial/unset` work across the existing supported text targets.

The renderer paints the computed width as a PDF solid rectangle or
page-local clipped dashed/dotted stroke, with searchable real glyphs and
true line/page wrapping. Default `auto` retains exact legacy PDF bytes.
No CSS `from-font`, percentages, `calc()`, arbitrary offsets, unbounded
widths or general browser propagation.
Out-of-range/unsupported declarations, including unmatched selector rules,
reject explicitly and preserve any pre-existing PDF.

The [44-record register](../examples/report-decoration-thickness.html)
matches a separately authored
[explicit-point oracle](../examples/report-decoration-thickness-oracle.html).
[NUnit PDF/CLI/TrueType/negative tests](../tests/FactsPDF.Tests/DecorationThicknessReportTests.cs)
and [Native AOT qpdf/Poppler verification](../scripts/verify_stylesheets.py)
exercise the complete source path. Engine source
[1e9c86ea](https://github.com/KoalaFacts/FactsPDF/commit/1e9c86ea98ed3233b49e552b734823ef9bf158f9)
plus [shorthand/report follow-up](https://github.com/KoalaFacts/FactsPDF/commit/34ffb2cbbd8d555b8167ec8ced71b3609ac981e6).
No public package, updated private candidate, human approval or commercial grant.

## Scoped inline hyperlink styling (source-only)

The bounded `a[href]` element uses normal text and CSS declaration handling:
its initial text ink is opaque blue (`#0000cc`) and it draws the existing
solid underline. Authored `color`, `text-decoration`, font size/weight,
`!important`, inheritance and `initial`/`unset` can override those defaults;
none changes its validated destination. It creates actual per-page PDF URI
annotation rectangles after glyph measurement, including across line/page
breaks and in permitted flat table-cell text. This does not add CSS properties
or element applicability. `text-align:justify/start/end` on an inline anchor
is rejected rather than silently applied. The supported destinations are HTTPS
(ASCII, no credentials) or plain single mailto as written, absolute `http`/`https`
URLs (fragments included) written exactly as Chrome serializes them, and relative
references resolved against an absolute `http(s)` `<base href>`, max 2048
characters, and in-document links (see below); unsupported URLs and extra anchor attributes fail explicitly (an unsupported
`href` only warns in non-strict mode: the text is drawn as a link with no annotation, see
[feature notes](feature-notes.md#clickable-https-and-mailto-report-references-source-only)), except
`target` and hyperlink `rel` types, which are validated and ignored
(`AnchorTargetRelTests.cs`).

In-document links work as in Chrome's print output. An `href` of `#name`, and
any reference that resolves to the `<base href>` URL with a fragment, links to
the first element whose `id` is `name`: the annotation carries `/Dest /name`
and the catalog's `/Dests` places that named destination at the top-left
corner of the element's border box (`[page /XYZ left top 0]`, keep the zoom),
on the page where the box starts; links to one target share one destination.
A name no element has writes no annotation and no error (Chrome's anchor lookup
finds nothing either), and an empty `#` names nothing. The target must be a
block box in normal flow: an inline element, a table part, a flex or grid item
or an element without a box (`display:none`, metadata, `script`) fails
`FPDF1103` (non-strict mode warns and writes no annotation). Fragments are ASCII
letters, digits and `- . _ ~ : / ? @ ! $ & ( ) * + , ; =`; percent escapes,
spaces, non-ASCII characters and a second `#` fail `FPDF1103`. Delimiters in the
name are written as `#xx` in the PDF name (`FragmentLinkTests.cs`).

See [report link example](../examples/report-clickable-orders.html),
`ReportHyperlinksTests.cs` and `verify_stylesheets.py`. Implementation source
`9a19096a69f323bda3c7678c590a96b19ad98864` (unreleased source).

## User-agent stylesheet

Every supported element starts from Chrome's default style. The defaults are a real
user-agent stylesheet, the subset of Chrome's `html.css` (the HTML Standard's rendering
section) for the supported elements, written as CSS in `src/FactsPDF/Css/UserAgentStyleSheet.cs`,
parsed and compiled once with the engine's own parser and applied as the lowest cascade
origin: every author rule, style attribute, `!important` and presentational hint (the list `type`
attribute) wins over it, and a winning `revert` computes the property as the sheet declares it.
Nothing about an element's default look lives anywhere else.

| Element | Default (Chrome's value, at a 12pt font) |
| --- | --- |
| `body` | margin 8px (6pt) on every side; it collapses with the first and last child's margin like any block margin. The writer's page margin is separate. |
| `p`, `pre`, `dl` | margin 1em above and below; `pre` also `white-space:pre` |
| `h1` to `h6` | bold; font size 2, 1.5, 1.17, 1, .83 and .67em; margins .67, .83, 1, 1.33, 1.67 and 2.33em above and below |
| `blockquote`, `figure` | margin 1em above and below, 40px (30pt) left and right |
| `dd` | margin-left 40px |
| `ul`, `ol`, `menu` | margin 1em above and below (none when nested in a list), padding-left 40px (30pt); markers `disc` for `ul`/`menu`, `decimal` for `ol`, `circle` for a `ul`/`menu` nested in a list and `square` one level deeper. The marker box hangs outside the item and ends at its border-box left edge ([Chrome's marker geometry](lists.md#markers-counter-styles-and-marker-as-chrome-prints-them-c13)); there is no extra gutter, so `ul{padding:0}` puts the text at the list's edge and the marker left of it |
| `hr` | margin .5em above and below and `auto` left and right (a rule with a width is centred); a 1px border on all four sides painted as Chrome's inset shades (top and left `#9a9a9a`, bottom and right `#eee`), 1.5pt tall in all; `color:gray` |
| `table` | `box-sizing:border-box`, `border-collapse:separate`, `border-spacing:2px`, `text-indent:initial` |
| `td`, `th` | padding 1px; `vertical-align:inherit`; `th` is also bold and centred |
| `tr` | `vertical-align:inherit` |
| `thead`, `tbody`, `tfoot` | `vertical-align:middle` |
| `address`, `i`, `em`, `cite`, `var`, `dfn` | italic |
| `b`, `strong` | bold |
| `small`, `big` | `font-size:smaller` and `larger` (1/1.2 and 1.2 times the parent) |
| `u`, `ins`; `s`, `del` | underline; line-through |
| `a` | colour `#0000ee`, underline |
| `abbr[title]` | dotted underline |

The line height of every element is `line-height:normal`, as in Chrome: a line is as tall as the first
font's ascent, descent and line gap (hhea, or the OS/2 typographic values when the font sets
USE_TYPO_METRICS; [other platforms' Chrome](font-styles.md#text-height-per-platform) on request), each rounded to whole CSS pixels at the font size, with half the gap above
the rounded ascent. At 12pt DejaVu Sans that is 15 + 4 pixels, 14.25pt. A unitless, length or
percentage `line-height` overrides it, and the built-in font (no font supplied) keeps 1.2.

With a supplied font, text sits where Chrome paints it. The font's ascent and descent round to whole CSS
pixels, a specified `line-height` is held in whole 1/64 pixels (a number multiplies the font size rounded to 1/64 pixel), and the ascent takes the whole pixels of half the
leading. Each line's text is then painted from the line's top rounded to a whole pixel on the page; layout keeps
the fraction, so rounding does not add up over a page. On a page shrunk to fit, the pixels count from the page area. Lines in the built-in font are not rounded.

Boxes paint on whole CSS pixels too. Every edge of a background, border, outline box, shadow box, image, list
marker and `overflow` clip rounds to the nearest pixel, so boxes that touch in layout still touch on paper, and a
box longer than 4/64px paints at least one pixel. An inline `svg` keeps its size and only its origin rounds; so does
an image placed by `object-fit` or `object-position`. A `clip-path` is not rounded.

What the sheet leaves to the document model, because every element has it by construction: the
`display` of each element, the centring of `th` and `caption` (the user-agent `-internal-center`,
which gives way to an inherited alignment), the quotation marks of `q`, and the metadata elements
that render nothing. Headings and `th` are bold by default and behave exactly like `b` and `strong`: without a bold font chain
they are synthesized bold from the regular chain as Chrome fakes bold ([synthesized styles](font-styles.md#synthesized-bold-and-italic)); with only the built-in font, which has no bold, they fail `FPDF1507`; and
`font-weight:normal` keeps the regular face.

An unmodified `ul{padding:0}` or `*{margin:0;padding:0}` reset now behaves as in Chrome: the list text sits at the
container's edge and the markers hang to its left, where earlier versions kept a marker gutter inside the list.

Known differences from Chrome, each with its reason in
`tests/fixtures/ua-defaults/known-differences.json` ([development](development.md#user-agent-defaults-against-chrome)):
`hr` paints its inset border as flat edges of the two shades (an author `border-style:inset`
draws [mitred bands](#double-groove-ridge-inset-and-outset-borders)), `monospace` has no face of its own unless the caller maps it
(`code`, `kbd`, `samp` and `pre` carry the user-agent `font-family:monospace`, which falls back to the supplied default chain; mapped, it needs an absolute font size, see the font-family row), and `mark`, `sub` and `sup` are not supported.

## Bounded semantic inline marks for business reports

Exactly `small`, `big`, `u`, `s`, `del` and `ins` join the existing text-only
inline tag scope. Small uses five-sixths of the computed parent font size and big six-fifths;
u/ins use the current single underline; s/del use the current
strike-through. These are real layout and painting defaults, the user-agent
stylesheet above, **below** the supported CSS cascade. CSS `font-size`, `text-decoration`, colour
and decoration style can override them, including stylesheet
specificity, `!important`, `inherit`/`initial`/`unset`.

Existing explicit font chains, glyph measurement, searchable PDF content,
line breaking, pagination, element budgets, paint budgets and failure
protection continue to apply. Out-of-range computed font sizes fail with
`FPDF1202`, unsupported attributes including del/ins `datetime`/`cite`
fail with `FPDF1103`, and block nesting fails with `FPDF1101`.
Deleted text remains selectable and searchable, and is never a redaction.
This is not change-tracking annotation, auto-font support or PDF
semantic history metadata.

`code`, `kbd`, `samp`, `var`, `cite` and `dfn` are inline text too, so
documentation, runbook and citation pages render. `code`, `kbd` and `samp`
take the user-agent `font-family:monospace`: unless the caller maps the generic
`monospace` to a registered family (`Generic`), it falls back to the regular chain, so they look like the surrounding text unless CSS styles them.
`var`, `cite` and `dfn` are italic, as the HTML rendering section's
user-agent sheet makes them, and need an italic font chain like `em`
(`FPDF1507` otherwise). Everything else above applies: the cascade can
override the defaults, unsupported attributes fail `FPDF1103`, block
children `FPDF1101`, and they are accepted in `pre`, headings, lists and
table cells (`PhrasingElementTests.cs`). `time` and `data` are inline text
with no default style; `time` accepts `datetime` and `data` accepts `value`
as machine-readable metadata that is never drawn (any other element with
those attributes fails `FPDF1103`; `TimeDataElementTests.cs`). `abbr` is
inline text with the user-agent sheet's `abbr[title]` dotted underline (CSS can
override it; an `abbr` without `title` has no default style, and the title is
never drawn; `AbbrElementTests.cs`). `q` is inline text wrapped in the marks of
its `quotes` value: for `auto`, the English pairs (curly double quotes, curly single
quotes when nested; `auto` in another language fails `FPDF1103`), else the given
pairs (the last repeats when nesting goes deeper) or none; the depth is shared with
`open-quote`/`close-quote` content, the marks are drawn in the `q`'s own text style,
normal text with no supplied font uses the ASCII `"` and `'` for `auto`, and `cite` is metadata only
(`QuoteElementTests.cs`). `bdi` renders like `span`: every run is laid out left
to right, so it isolates nothing (`BdiElementTests.cs`). `label`, `output`, `map`,
`picture`, `bdo` (with `dir=ltr`) and valid custom element names (`x-card`) are
inline text the same way; `form`, `details`, `summary` and `fieldset` are blocks, and
`slot` is `display:contents` (see "More HTML elements" in
[feature notes](feature-notes.md#more-html-elements-printed-as-chrome-prints-them-source-only)).
`mark`, `sub` and `sup` are inline boxes with the user-agent sheet's styles (see Inline
boxes below); `big` is inline text with `font-size:larger`.

### Inline boxes

An inline element with padding, a border, a horizontal margin, a background, a
vertical-align other than `baseline` or a font size or line height of its own is an inline
box (`InlineBoxModelTests.cs`). Its left edge (margin, border, padding) takes room before its
first glyph and its right edge after its last, so an edge stays with the text it touches at a
line break: a start edge begins the next line, an end edge finishes the line before. When the
box wraps, each line paints its own fragment around the font box (the first font's ascent and
descent, each rounded to whole CSS pixels as Chrome does) plus the vertical padding and
borders, which never change the line's height. A fragment that continues from an earlier line
has no left border and padding, one that continues onto a later line no right ones
(`box-decoration-break:slice`). Percentage padding and margins resolve against the containing
block's width. Width, height, min and max sizes and vertical margins do not apply to an inline
box and are accepted and ignored, as in a browser. `border-radius` rounds the box's own start and
end. `outline` on an inline box, and any of these on a child of a flex or grid container, still fail `FPDF1201`.

`vertical-align` on inline text takes `baseline`, `sub`, `super`, `text-top`, `text-bottom`,
`middle`, `top`, `bottom`, lengths and percentages (of the element's own line height). The
shifts of nested boxes add up. `super` raises and `sub` lowers the box by a third and a fifth of
the parent's font size in CSS pixels (kept in 1/64 pixel units, as Chrome's layout does) plus one
pixel. A shifted box makes the line box taller above or below, like Chrome's line height
computation. `sub` and `sup` get `vertical-align` and a `smaller` font size, and `mark` a yellow
background with black text, from the user-agent sheet, so author CSS overrides them.

### Inline boxes made of blocks

`display:inline` on a report panel (`div`, `section`, `article`, `header`, `footer`, `main`, `nav`,
`aside`, `hgroup`, `search`, `blockquote`, `figure`, `figcaption`, `address`), a `dt` or a `dd` makes
an inline box of it: it is laid out as a `span` with the same style, and keeps the user-agent style of
its own name (an `address` stays italic, a `dd` keeps its left margin). On an inline element the
value changes nothing, and on a `hidden` one it shows the element, as in Chrome. The display has to be
declared by a style rule or attribute directly, not through `var()`, `all` or cascade layers. On a
paragraph, heading, list, list item or table part, on a form control in a line that carries a text
decoration (which then reaches into the control), and on the child of a flex or grid
container (which Chrome makes a block again), it fails with `FPDF1202`; with a visible `outline`,
which is not painted around the lines of an inline box, it fails with `FPDF1201`.

An empty `display:block` `::before` or `::after` box (`content:""`) in an inline element splits the
element as in Chrome: it ends the line before it when that line has content and takes no height. It is
accepted outside tables without margins, padding, borders, background, height, float or position of
its own, in an element without padding, margins, borders or background and without `text-indent`;
with content or any of those it fails with `FPDF1201`.

### Inline-block, inline-flex and inline-grid

`display:inline-block`, `inline-flex` and `inline-grid` on an inline element (`span`, `a`, `b`,
`label`, ...), a custom element or a report panel (`div`, `section`, `article`, `header`,
`footer`, `main`, `nav`, `aside`, `hgroup`, `search`, `blockquote`, `figure`, `figcaption`,
`address`) make an atomic inline box (`InlineBlockTests.cs`). Its content is one block formatting
context laid out by the ordinary block, flex or grid layout, and the whole box sits in its line like
an inline image:

- An automatic width is shrink-to-fit: the max-content width, but no wider than the containing
  block less the box's margins, borders and padding, and never narrower than the min-content
  width. `width`, `min-width`, `max-width`, `height`, `box-sizing`, padding, borders and all four
  margins apply; vertical margins grow the line box.
- An inline-block's baseline is its last line box's; without one (an empty box) its bottom margin
  edge stands on the baseline. An inline-grid box takes its first row's baseline. An inline-flex
  box takes the baseline of the first item that is baseline aligned (`align-self: baseline`, or
  `align-items: baseline` on the box) on the line at its cross start, else of that line's first
  item: the first line, or the last one under `wrap-reverse`. An item whose text is hidden with
  `visibility` keeps its baseline, and one without text gives the bottom of its border box. `vertical-align` takes every value it takes on an image, and `sub`/`super` shift the
  box as they shift text.
- The box breaks lines like one character: the text around it wraps before or after it, and a box
  wider than the line stands on a line of its own and overflows.
- Margins inside the box never collapse through its edges, the decorations of the text around it
  do not reach its content (one declared inside it does), and its backgrounds and borders paint in
  line order, above the backgrounds of the inline boxes that hold it.
- As the child of a flex or grid container the element is a blockified item instead.
- `opacity` below 1 and transforms (including the individual `translate`/`scale` properties) on the
  atomic box itself are applied by the outer line's paint-effect layer around the box and everything
  it paints, with the box's border box as transform origin.

Still failing: `overflow` other than `visible` on the box (Chrome clips its content and moves the
baseline to the bottom margin edge), relative positioning on or inside it, and opacity/transforms on
descendants inside it (`FPDF1201`); percentage heights and vertical margins (`FPDF1201`); percentage widths, padding or
margins where the line is measured for its content size, as in automatic table layout (`FPDF1302`);
a box taller than the page (`FPDF1302`); a list inside a box in a table cell, and a box in a table
caption or a page margin box (`FPDF1201`); `inline-flex` and `inline-grid` on table parts
(`FPDF1201`); these values on paragraphs, headings, lists, list items and table parts, or reached
through `var()` (`FPDF1202`). The display is read before the element's content, so a value that
only `all` or cascade layers would give fails `FPDF1201`.

### Blocks inside inline elements

A block (a panel, a paragraph, a heading, a list, a rule, a table, an image with `display:block`, or
an inline element with `display:block`, `flex` or `grid`) inside an inline element splits it
(CSS 2.1 section 9.2.1.1; `BlockInInlineTests.cs`). The lines before the block end with the inline
box open, so its last fragment there has no right edge; the lines after it carry the box on with no
left edge, as at a line wrap. The block itself is outside the inline box: the inline's background
and borders never paint behind it, but its text inherits the inline's style, link and decorations.

A part before or after the block that holds nothing makes a line box only when its edge takes room
(a left or right margin, border or padding), as in Chrome; otherwise it adds no line, and the
block's vertical margins collapse through it with the margins around the inline element.

A block in a `p` or a heading (an `img` or a `span` with `display:block`, a `div` in an `h1`) splits it the same way
(`BlockDisplayHostTests.cs`): the text before and after the block stands on lines of its own, and the background, borders,
padding, margins, position and page breaks of the paragraph stay on one box around them. `text-indent` moves only the first
line of a block, not the text after a block inside it.

Still failing (`FPDF1101`): a block in a `pre`, in a `p` directly in a table cell, in a multi-column paragraph, in a paragraph or heading with
a `::first-line` or `::first-letter` style, and one whose start tag would end the `p` around it (`<p><b>A<div>`); a block inside an inline child other than a `span` of a
flex or grid container (`FPDF1101`) and inside a relatively positioned inline element (`FPDF1201`).
Link annotations cover the linked text runs; Chrome also adds the block's border box.

The [44-change source](../examples/report-inline-changes.html)
and [independent explicit CSS control](../examples/report-inline-changes-oracle.html)
are checked by `SemanticInlineReportTests.cs` and the real Native AOT
qpdf/Poppler report parity and original-output recovery verifier.
Engine source [a1300f39](https://github.com/KoalaFacts/FactsPDF/commit/a1300f3943efcf92426836b963e72d28b078e192).
No binary release, manual page signoff or
independent review is inferred from the implementation source.

## Media queries, `@supports` and `@container`

`@media` rules, and the `media` attribute of a `style` element or a stylesheet
`link`, are evaluated as Chrome evaluates them when it prints (Media Queries 4):
the medium is `print` and the viewport is the page area, the page size less the
margins (the same area `vw` and `vh` resolve against), as the `@page` size and
margins leave it. A block whose query list
does not match is ignored whole, as Chrome ignores it, so its declarations are
never checked; a matching block applies its rules at their actual **document
order** with exactly the existing selectors, properties, values, cascade, paint,
page breaks and budgets.

| Part | Behaviour |
| --- | --- |
| Media types | `print` and `all` match; `screen`, `speech`, `tv` and every other type do not. `not` and `only` modifiers; comma lists match when any query does; an empty list matches |
| Conditions | `and`, `or`, `not` and nested parentheses, with the Media Queries 4 grammar (no mixing of `and` and `or` without parentheses, no `or` after a media type) |
| `width`, `height` | The page area in CSS pixels (1px = 0.75pt): plain, `min-`/`max-` and range syntax (`(400px <= width < 700px)`); lengths in `px pt pc in cm mm q em rem` (`em` and `rem` are the initial 16px) and unitless `0` |
| `aspect-ratio`, `orientation` | Page-area width over height (`16/9`, `1.5`), with `min-`/`max-` and range syntax; `portrait` when the height is at least the width |
| `color`, `monochrome`, `color-index`, `grid` | The fixed print values of a colour page: `(color)` matches; `monochrome`, `color-index` and `grid` are 0 (all forms; `grid` takes 0 or 1) |
| `scripting`, `update`, `prefers-color-scheme`, `prefers-reduced-motion`, `prefers-contrast`, `prefers-reduced-transparency`, `forced-colors` | The constants Chrome reports when it prints with no user preference: `scripting: enabled` (Chrome prints with scripting on; FactsPDF runs no script but treats `noscript` as a scripting browser does), `update: none`, `prefers-color-scheme: light`, `no-preference` for the three `prefers-*` features and `forced-colors: none`. Plain and boolean forms (boolean is true unless the value is `none` or `no-preference`); another keyword fails `FPDF1204` |

When an `@page` rule sets the size or a margin and a query reads the page area,
the stylesheets are read twice: the first pass finds the `@page` rules (wherever
they are written, before or after the query), the second evaluates every query
against the page area they leave. If the second pass's `@page` rules leave a
different area (a page size inside a query that reads the page area), the page
size depends on itself and the document fails `FPDF1204`; so does an `@page`
margin in `em`/`rem` when the root font size is not the initial one (the
queries read the area before the root style is known).

A malformed query (`screen or print`, `only (color)`, `print and`) is `not all`, as
in Chrome: strict mode fails `FPDF1204`, non-strict mode reports it as a warning
and lets the other queries of the list decide. The conditions below have no value
here, so they are unknown, and they combine as Media Queries 4 combines its own
unknown: `and` with a false operand is false, `or` and a query list with a true
member are true, and `not` keeps unknown. A query list that is decided without
them is evaluated as Chrome evaluates it (`screen and (hover)` and
`screen and (-webkit-min-device-pixel-ratio:0)` never apply when printing;
`print, (hover)` and `not screen and (hover)` apply). A list that depends on
one fails `FPDF1204`, because guessing could apply a stylesheet Chrome does not
(`(hover)`, `print and (hover)`, `not (hover)`):
media features whose print value FactsPDF does not model (`hover`, `pointer`,
`any-hover`, `any-pointer`, `resolution`, `color-gamut`, `dynamic-range`,
`inverted-colors`, `prefers-reduced-data`, `overflow-block`, `overflow-inline`,
`display-mode`, `device-*`, `-webkit-device-pixel-ratio`, a value form of
`color`), unknown feature names, general-enclosed conditions (`foo(bar)`,
`(foo bar)`), negative or non-finite lengths, viewport units and `calc()` in a
query, and degenerate ratios. Features that read the page area (`width`,
`height`, `aspect-ratio`, `orientation`) also fail `FPDF1204` when content wider
than the page prints scaled down.

In non-strict mode an `@media` or `@supports` block outside a style rule whose
condition stays unknown is carried as if it held, and each style rule in it fails
with the block's `FPDF1204` only on an element it selects, like
[unsupported declarations in unused rules](#strict-and-non-strict-css): rules that
select no element print the same whether the condition holds or not. Anything
else in such a block (`@page`, `@font-face`, `@keyframes`, `@layer`,
`@container`) fails with the same error.

`@supports` answers as Chrome's grammar answers: a declaration test the CSS
specifications prove invalid (an unknown property, a value its grammar cannot
match) is false; a declaration FactsPDF compiles is valid CSS and is true; a
custom property and a value holding `var()` are true; `not`, `and`, `or`,
nested parentheses and `selector()` (one complex selector; a selector list is
false) combine them. A declaration or selector FactsPDF can neither prove
invalid nor compile (`(display:ruby)`, `selector(p:hover)`) may be valid in
Chrome, so the rule fails `FPDF1204` in both modes, as do general-enclosed
conditions, `font-tech()` and `font-format()`. A malformed condition
(`@supports display:grid`, mixed `and` and `or`) fails `FPDF1204`, or is dropped
with a warning when non-strict. Each declaration test counts against the
declaration budget.

`@media` and `@supports` nest in one another, in style rules and in `@layer`;
inside a matching block `@keyframes`, `@page`, `@media`, `@supports`,
`@container` and `@layer` are allowed, other at-rules and loose declarations
fail `FPDF1204`.

`@container` is evaluated as Chrome evaluates it on this page: `container-type`
is always `normal` (the only accepted value), so no element is a size container
and a size query (`width`, `height`, `inline-size`, `block-size`,
`aspect-ratio`, `orientation`, the range syntax, with or without a container
name, negated with `not` or joined with `and`/`or`) finds no query container and
never holds for any element. The block is validated and dropped, at the top
level, inside `@media`/`@supports`/`@layer` and nested in style rules, and the
page is byte-identical to the page without it. A `style()` or `scroll-state()`
query, and a block holding `@layer`, `@keyframes` or any at-rule other than
`@media`, `@supports` and `@container`, fail `FPDF1204` (`FPDF1203` nested in a
style rule); a malformed prelude (no condition, the name `none`, `and` mixed
with `or`) fails `FPDF1204`, or is dropped with a warning when non-strict.
NUnit: `MediaQueryTests.cs`, `SupportsRuleTests.cs`, `ContainerQueryTests.cs`,
`PrintMediaReportTests.cs`.

## External stylesheets and `@import`

FactsPDF never downloads anything. A `<link rel="stylesheet" href="...">` and an
`@import` render when the caller supplies the stylesheet's text under the exact
href the page writes: `Pdf.Write().WithStylesheet("css/site.css", css)` in C#,
`--stylesheet css/site.css=path/to/site.css` on the CLI. The href is matched
case-sensitively as written; it is not resolved against `<base>` or the
document. A supplied stylesheet goes through the same parser, cascade and
budgets as an embedded `style` element and applies at its position in document
order (a link between two `style` elements cascades between them).

- `link`: `rel="stylesheet"` alone, a non-empty `href`, optional `media`
  (evaluated as above; a link whose media does not match is not applied and its
  stylesheet need not be supplied), `type` absent, empty or `text/css`, and the
  no-op attributes `crossorigin`, `referrerpolicy`, `hreflang`, `id`, `class`,
  `lang`, `dir="ltr"`, `data-*` and `on*`. `title` (preferred and alternate
  stylesheet sets), `integrity`, `disabled` and other attributes fail `FPDF1103`;
  `alternate stylesheet` and other link types combined with `stylesheet` fail
  `FPDF1204`, as does another `type`.
- `@import url(x)`, `@import url("x")` or `@import "x"`, then optionally `layer`
  or `layer(name)`, `supports(condition)` or `supports(declaration)`, and a
  media query list, before every rule other than `@charset` and `@layer`
  statements. A condition that does not hold skips the sheet (it need not be
  supplied); an `@import` into a layer whose condition does not hold fails
  `FPDF1204`. A misplaced or malformed `@import` fails `FPDF1204` (non-strict:
  warned and ignored, as Chrome ignores it). Imports nest inside supplied sheets.

A stylesheet that is not supplied fails `FPDF1204` in both modes (Chrome would
apply whatever the URL serves). A sheet that imports itself fails `FPDF1204`;
imports nested deeper than 16 fail `FPDF1205`. Every time a sheet is linked or
imported its characters count against `MaxCssCharacters`; at most
`MaxStylesheetResources` (default 16) sheets may be supplied. An error inside a
supplied sheet is reported at the `link` or `@import` that applied it, with the
sheet's href in the message. NUnit: `ExternalStylesheetTests.cs`.

The [44-entry printable register](../examples/report-print-media.html) and
[independently authored inline control](../examples/report-print-media-oracle.html)
exercise actual PDF ink/boxes/text, TrueType, CLI, pagination, qpdf/Poppler,
negative input and output recovery. NUnit: `PrintMediaReportTests.cs`.
Source implementation [`70f37e7e`](https://github.com/KoalaFacts/FactsPDF/commit/70f37e7e881bade30851ecaa06528a27813f0403).
Exact-head CI and independent review, private software, licensing,
human reference approval and publication are separate gates.

## CSS `@page`: paper, margins and margin boxes

An embedded `<style>` may hold `@page { ... }` at top level or inside
`@media print`/`@media all`. Every `@page` rule applies to every page; its
declarations cascade by `!important` and then source order, like element
rules, and count toward the CSS declaration budget.

```css
@media print {
  @page {
    size: A4 portrait;
    margin: 1cm;
    @bottom-center { content: counter(page) ' / ' counter(pages); font-size: 0.8em; }
  }
}
@page { @bottom-center { content: none; } } /* a later rule removes the footer */
```

| Declaration | Accepted values |
| --- | --- |
| `size` | `auto`; a page-size keyword `A5`, `A4`, `A3`, `B5`, `B4`, `JIS-B5`, `JIS-B4`, `letter`, `legal`, `ledger` (ASCII case-insensitive), with or without `portrait`/`landscape` in either order; `portrait` or `landscape` alone, which turns the writer's paper; one length (square) or two lengths (width height) in `pt`, `px`, `mm`, `cm`, `in`, `pc` or `q`, each side 72–14400pt |
| `margin`, `margin-top`, `margin-right`, `margin-bottom`, `margin-left` | A nonnegative length in `pt`, `px`, `mm`, `cm`, `in`, `pc`, `q`, `em` or `rem` (both relative to the page's own font size, which is the html element's unless `@page` sets one); `initial`, `unset`, `inherit` or `revert` keep the writer's margin on that side |
| `@top-left`, `@top-center`, `@top-right`, `@bottom-left`, `@bottom-center`, `@bottom-right` | Page-margin boxes holding only declarations |
| `content` (in a margin box) | `none` or `normal` (no box); otherwise a sequence of strings, `counter(page)` and `counter(pages)` (optionally `, decimal`). `element()` (a running element) is not implemented by Chrome: non-strict mode drops the declaration with a warning, as Chrome does, and strict mode fails `FPDF1202` |
| `color`, `font`, `font-size`, `font-weight`, `font-style`, `font-family`, `line-height` (in `@page`, also with a page selector, or in a margin box) | The values and errors the body accepts, `var()` included. On the page they set what its margin boxes inherit and draw nothing themselves |

`A4` and `letter` are exactly the writer's `A4()` (595.28 × 841.89pt) and
`Letter()` (612 × 792pt); the other keywords are their exact millimetre or inch
sizes. Unset margin sides start from the writer's margin (36pt by default).
On each axis with authored CSS margins, the page area starts at the nearest
whole CSS pixel and its span rounds up to the next whole CSS pixel, after each
margin is rounded down to 1/64 pixel, as in Chromium. With margins near zero the area
reaches past the PDF page by less than a pixel: A4 without margins is 794 by 1123 pixels. The body wraps
and paginates in that area. Media queries and viewport-unit resolution use the
authored dimensions. When the writer supplies the top and bottom margins, the page
area starts at their point values and only its height rounds up, so a line that ends in that last
fraction of a pixel stays on the page; page furniture stays in the margins as given.

Margin boxes fill the regions of the [structured page furniture](page-furniture-cli.md):
`@top-left`/`center`/`right` are `HeaderLeft`/`Center`/`Right`
and the bottom boxes the footer regions, with the same single-line, glyph
and collision rules (`FPDF1302`, `FPDF1305`). As in
Chrome, the page context inherits from the `html` element and a margin box from
the page context: font family, size, weight and style, colour, line height, letter and word spacing.
`em`, `%` and `larger`/`smaller` font sizes are relative to the page context. `var()` reads the custom
properties of the html element. A box that would inherit `text-transform`, `font-variant-caps`,
`text-shadow`, a text stroke, `text-emphasis` or `visibility:hidden` from the html element fails
`FPDF1201`; set these on the body. Left boxes start at the
left margin, right boxes end at the right margin and centre boxes centre between
them. Each box is centred vertically in its margin by itself, on its own line height, with its baseline on
a whole CSS pixel, so boxes of different sizes in one margin have different baselines. The
authored left and top margins bound the boxes, not the whole pixel the page area starts at. Strings keep `{` and `}` literally; spaces collapse like normal white
space. A box whose content is longer than 1024 UTF-16 units fails `FPDF1001`.

Writer options never lose silently to `@page`, and `@page` never overrides
them silently:

- An explicit writer page size (`WithPage(p => p.Size/A4/Letter/Landscape/Portrait)`,
  or the CLI's `--page-size`, `--landscape`, `--page-width`/`--page-height`)
  together with a non-`auto` `@page` size must give the same paper, or the
  conversion fails `FPDF1206`. The same holds for an explicit writer margin
  (`p.Margin(...)`, `--margin`) and each margin side `@page` sets. A writer
  option the page rule does not set still applies.
- Margin boxes with content cannot be combined with writer page furniture,
  page numbers or header/footer text (`WithPageFurniture`, `WithPageNumbers`,
  `WithHeaderText`, `WithFooterText`, `--page-furniture`, `--page-numbers`,
  `--header-text`, `--footer-text`): `FPDF1206`. When the cascade leaves every
  box at `content:none`, writer page text applies normally.
- Without page options the CLI sets none, so a template's `@page` decides; the
  writer's defaults (A4, 36pt) apply to whatever `@page` leaves unset.

Page selectors choose the margin boxes of a page, as in Chrome. Page 1 is a right page
(left-to-right progression) and the pages then alternate, so page 1 takes `@page`, `:right`
and `:first`, even-numbered pages `@page` and `:left`, and the other odd pages `@page` and
`:right`. Each box cascades over the rules that match the page by `!important`, then
specificity (`:first` above `:left` and `:right` above no selector, CSS Paged Media 3
section 4.2), then source order, so `@page :first{@top-center{content:none}}` removes the
header from the first page only. Chrome 158 prints no blank page for a `left`, `right`,
`recto` or `verso` break (they break like `page`), so a `:blank` rule never matches a
printed page: it is validated and ignored. A page selector rule may hold only margin
boxes and the text properties they inherit: `size`, a margin or padding in `:first`, `:left` or `:right` would give pages different
geometries and fails `FPDF1204`; `background-color` there also fails `FPDF1204`. A counter other than `page` and `pages` in a margin box
prints `0`, as in Chrome (the page context has no element counters).

Named page rules (`@page name`), other page selectors (`:nth()`, a
selector list, two pseudo-classes) fail `FPDF1204`, as do other at-rules or nested rules inside `@page`
and an `@page` size or margin together with media features that read the page area. All 16 CSS Paged Media 3 page-margin boxes (`@top-left`, `@top-center`, `@top-right`, `@bottom-left`, `@bottom-center`, `@bottom-right`, `@top-left-corner`, `@top-right-corner`, `@bottom-left-corner`, `@bottom-right-corner`, `@left-top`, `@left-middle`, `@left-bottom`, `@right-top`, `@right-middle`, `@right-bottom`) are supported. A base `@page` rule also accepts `background-color` and `padding`/`padding-top`/`padding-right`/`padding-bottom`/`padding-left` plus the logical padding shorthands and longhands. Page background colour paints the full sheet behind the root background; `inherit` resolves to the html element's background. Nonnegative padding lengths add inside the page margins and shift the content area, but cannot be combined with margin boxes or writer furniture (`FPDF1201`). `inherit` on page margin/padding descriptors is ignored so an earlier rule keeps winning, matching Chrome. A base `@page` rule also accepts `outline-style:auto|none` plus CSS-wide keywords: `auto` paints the same rounded two-tone focus ring around the page content area, `inherit`/`initial`/`unset`/`revert` compute to no outline, and other line styles fail `FPDF1202`; a page selector rule with `outline-style` fails `FPDF1204`. An `@page` inside a non-matching `@media` (`@media screen`) is ignored with its block. Other properties in `@page` (`bleed`, `marks`, borders) or in a margin box (`text-align`,
`vertical-align`, `width`, borders) fail `FPDF1201`. Other `size` forms,
percentage or `auto` margins, margins that leave no page area, `counter()` in
another style than decimal, `counters()`, `attr()`, `string()` and other
content values fail `FPDF1202`. `CssPageRuleTests.cs` pins the
equivalent writer options and furniture, cascade, inheritance, geometry,
precedence and every failure.

Measured against Chrome 156 printing the same synthetic pages through
Playwright `page.pdf({ preferCSSPageSize: true })`: Chrome rounds the page box
to 1/300 inch, so its A4 is 594.96 × 841.92pt (FactsPDF 595.28 × 841.89), its
A5 landscape 594.96 × 420pt (595.276 × 419.528) and 150mm × 100mm 425.04 ×
282.96pt (425.197 × 283.465). Body and margin-box edges sit within 0.35pt of
Chrome (Chrome snaps them to whole CSS pixels: a 1cm left margin starts text at
28.50pt, FactsPDF 28.35pt). Beside Chrome 159, with Arial and Georgia, 19 pages with margin boxes of
different fonts, sizes, line heights, colours and variables, some repeated with other margins, have every
margin-box baseline equal and every left edge within 0.05pt.
Without a `font-family` Chrome uses Times; FactsPDF uses the writer's font chains.
Without an `@page` margin Chrome uses the print call's margins (Playwright's
default 0, which also leaves margin boxes no room); FactsPDF uses the writer's
margin.

## LTR logical border component longhands (source-only)

On ordinary horizontal left-to-right report elements that already accept
physical borders, the 18 bounded names `border-inline-width/style/color`,
`border-block-width/style/color`, and `border-inline-start/end-{width,style,color}`
or `border-block-start/end-{width,style,color}` lower to physical left/right
or top/bottom independent cascade slots. The two paired forms on each axis
accept **one or two** widths, line styles or colours; a named single
side accepts **one**. A lone CSS-wide keyword `inherit`, `initial` or
`unset` applies to all targeted physical sides. Per-side widths actually
change report content geometry, solid/dashed/dotted strokes paint PDF bytes,
and authored colours including opaque rgb/hsl/currentColor reach PDF paint.
Existing font layout, stylesheet specificity, `!important`, source order,
fragmented boxes and explicit error/output preservation are unchanged.

No RTL/vertical text, unlisted border properties, double
styles, `calc()`, mixed CSS-wide components or new inline/table contexts.
Unmatched invalid declarations still fail `FPDF1202`; inapplicable
elements fail `FPDF1201`. See [44-entry logical HTML](../examples/report-logical-border-components.html),
[physical longhand oracle](../examples/report-logical-border-components-oracle.html),
`LogicalBorderComponentTests.cs` and the real Native AOT verifier.
Introduced at [`99328f07`](https://github.com/KoalaFacts/FactsPDF/commit/99328f071395d5d7cc1eedad9138f05ee118fb0f);
source changes are not independent review, final CI, a private/public
binary, human PDF approval or customer licence.

## Bounded LTR logical border shorthands for report boxes (source-only)

On the same report boxes that already accept physical `border-*`, the
shorthands `border-inline` (left and right), `border-block` (top and
bottom), `border-inline-start` (left), `border-inline-end` (right),
`border-block-start` (top), and `border-block-end` (bottom) reuse the
existing border widths, colours, and solid/none/dashed/dotted strokes.
Up to one of each width/style/colour is accepted in any order, with physical
defaults for omitted terms; a single CSS-wide keyword applies to all three
components of each affected side. Shorthands lower to independent longhand
cascade slots (including source order, specificity and `!important`),
then feed actual painted PDF edges, content geometry and page fragments.

This scope assumes **LTR horizontal** writing. The renderer rejects unknown
logical border forms, direction/RTL/vertical writing, double styles,
calc and mixed CSS-wide terms rather than pretending
to implement them. Existing unsupported inline/table/list/image contexts
and strict output-preserving failure behaviour remain. The
[44-entry source HTML](../examples/report-logical-borders.html) and
[explicit physical-edge oracle](../examples/report-logical-borders-oracle.html)
are checked by `LogicalBorderReportTests.cs` and native qpdf/Poppler
PDF-byte, multi-page text/position and protected retry probes.
Implementation [`6916ef5d`](https://github.com/KoalaFacts/FactsPDF/commit/6916ef5da96068c167690ef3a0b5f1c94d41f255);
exact-head CI, independent review and publication are separate.

## Standard opaque CSS named colours for printable reports (source-only)

## Scoped currentColor report ink (source-only; 2026-11-04)

`color:currentColor` selects the inherited parent computed opaque text
colour. On existing supported report blocks, `background-color:currentColor`
and single-colour `background:currentColor` paint the element's **final**
computed text ink, after stylesheet/inline cascade and `!important`.
The pre-existing border/text-decoration currentColor behaviour is preserved.
CSS-wide resets, inheritance, actual PDF background fragments, font metrics
and page continuation use the ordinary renderer paths. A translucent text
colour keeps its alpha ([translucent colours](#translucent-colours)). No
system colours, gradients, URLs, additional elements, arbitrary CSS Color or
new layout model is accepted.

Source `3dbcded4f5d39b16b79bbff7aac4132305659d4a` with [48-entry HTML](../examples/report-current-colour.html)
and [separately authored fixed-HEX PDF control](../examples/report-current-colour-oracle.html).
Positive and negative regression scope: true multi-page text order and
geometry, background colour and nested inheritance, TrueType, managed CLI,
source-bound native AOT, Poppler/qpdf PDF parsing/coordinates and protection of
prior PDF on invalid input. CI, independent review, human PDF approval,
private candidate and customer distribution are distinct milestones.


Controlled templates may now use all **148 standard opaque CSS named colours** in
the existing supported colour slots. Examples: `color:rebeccapurple`,
`background:aliceblue`, `border:2pt solid slategray` and
`text-decoration:underline dotted teal`. Aliases such as
`gray/grey`, `aqua/cyan` and `fuchsia/magenta` resolve to the same
fixed RGB values. They affect real PDF text, background fills, borders and
decorations, not only CSS parsing. Existing inheritance, specificity,
font metrics, page geometry, resource limits and fragmentation still apply.

The [64-record report](../examples/report-named-colours.html) and
[independently authored HEX oracle](../examples/report-named-colours-oracle.html)
must render identical PDF bytes. Source NUnit tests every name against explicit
hex values, including supplied TrueType font roles, cascading, managed CLI
and protected failures. Linux/Windows Native AOT checks additionally use
qpdf/Poppler for searchability, positions, pages and recovery.

This is a bounded colour *value* extension, not 148 new CSS properties or full
CSS Color: `background:transparent` retains its previous limited meaning;
system/theme colours, arbitrary `currentColor`, `opacity`,
gradients and unsupported selectors/elements still reject.
Implementation source [`c9138808`](https://github.com/KoalaFacts/FactsPDF/commit/c9138808d785986712f17e977fa2371854cb6aed).
Exact-head CI, independent review, private software, human reference approval
and customer permission remain separate; no public release is implied.

## Bounded percentage RGB colours for business reports (source-only)

Report templates may now use `rgb(20%,40%,60%)`, `rgb(10% 25% 50%)`
and `rgba(0%,50%,0%,1)` in the existing colour, background, border and
text-decoration paint slots. Exactly **three percentage channels** (0–100%,
fractional values allowed) are converted to 8-bit opaque PDF RGB; midpoint
conversion rounds to the nearest byte with ties up. The existing three
integer-channel forms still work. CSS specificity, `!important`, inheritance,
real PDF text/paint, pagination, resources and previous-output protection
use the same established engine paths.

Mixed percentage/integer channels, decimal *numeric* channels, nesting, `calc()` and general
CSS Color remain unsupported;
unrecognized syntax rejects with `FPDF1202`, including unmatched rules.
This is not a general CSS Colors implementation; alpha is covered by
[translucent colours](#translucent-colours).

[48-entry real paginated report](../examples/report-rgb-percent-colours.html) and
[independently authored HEX control](../examples/report-rgb-percent-colours-oracle.html)
target exact PDF byte, searchable body, page/position, managed API/CLI,
Linux/Windows Native AOT qpdf/Poppler and failure/recovery equivalence.
Implementation source [`6a79f3f6`](https://github.com/KoalaFacts/FactsPDF/commit/6a79f3f69f381f39a2cfb83bc2aa505e34c0af0d).
Actual CI, independent review, retained preview binary, human approval
and customer distribution are separate checks; no release is implied.

## Bounded opaque HSL report colours (source-only)

Business-report templates can use `hsl(210,60%,40%)`,
`hsl(210deg 60% 40%)` or `hsla(120,100%,25%,1)` as scoped
`color`, `background`/`background-color`, border colours and
text-decoration colour. Hue is a finite number or an angle in `deg`,
`grad`, `rad` or `turn` from -3600 through 3600 degrees (wrapped by 360); saturation/lightness accept
0–100% including fractions. HSL is converted to opaque 8-bit RGB
before the existing PDF ink/background/border paths, retaining CSS
cascade, font/layout geometry, pagination and resource protection.

The [48-entry colour report](../examples/report-hsl-colours.html)
and [independent fixed-hex oracle](../examples/report-hsl-colours-oracle.html)
must produce identical actual PDF bytes. Source NUnit, managed CLI
and Linux/Windows Native AOT qpdf/Poppler check searchability, multi-page
geometry and original-output recovery. Alpha paints as [translucent colours](#translucent-colours); no
nesting, gradients or general CSS Color: unsupported values
fail `FPDF1202`. Implemented in source `ee5af1a67d8aa88fa23da281ea6ab23414f9ef22`; exact-head CI,
independent review, private software, human approval and customer
distribution remain separate.

## Bounded bolder/lighter font roles for report typography (source-only)

`font-weight:bolder` and `font-weight:lighter` are accepted on styled report text, including headings, paragraphs and spans. They compute from the inherited weight by the CSS Fonts 4 table (bolder: under 350 gives 400, under 550 gives 700, under 900 gives 900; lighter: from 100 to 550 gives 100, under 750 gives 400, otherwise 700), and the computed weight then selects a face by font matching: with the explicit default chains, bold above 500 and normal otherwise, so lighter than 900 stays bold. Nested inheritance, source-order cascade, selectors, `!important` and CSS-wide `inherit/initial/unset` retain their existing rules.

```html
<section style="font-weight:bold">
  <p style="font-weight:lighter">Service item <span style="font-weight:bolder">APPROVED</span></p>
</section>
```

The font choices affect embedded TrueType glyph widths, actual PDF text, wrapping and pagination. A missing requested bold chain still raises `FPDF1507`; unsupported values, unmatched invalid declarations and weights outside 1–1000 fail `FPDF1202`, without replacing an existing PDF. Registered and `@font-face` families use the full nine-step matching order ([font families](font-styles.md#font-families-and-font-face)); variable font axes and synthetic bold are not implemented.

A 48-entry paginated report and an independently specified explicit normal/bold role oracle are in `examples/report-relative-font-weights.html` and `examples/report-relative-font-weights-oracle.html`. `RelativeFontWeightTests.cs` and Native AOT/qpdf/Poppler report/role-byte, pagination, real-font and protected-output checks target source `e94987af9b07c2d7502c25b41625b85aa393f63f`. CI and independent review must be checked on the final head; this does not create a new preview binary, public release, human PDF approval or customer licence.

## Bounded font-size keywords for printable business reports (source-only)

For existing report text and inline spans, `font-size` accepts the absolute
keywords of Chrome's size table for a 16px medium: `xx-small` = 6.75pt, `x-small` = 7.5pt,
`small` = 9.75pt, `medium` = 12pt, `large` = 13.5pt, `x-large` = 18pt,
`xx-large` = 24pt and `xxx-large` = 36pt. `smaller` and `larger` divide and multiply the **computed
parent** size by 1.2, after normal CSS specificity and
`!important`. This deliberate 12pt reference is not complete browser
font sizing.

```html
<section style="font-size:15pt">
  <h2 style="font-size:large">Inspection summary</h2>
  <p style="font-size:smaller">Work order <span style="font-size:larger">Complete</span></p>
</section>
```

The values change actual PDF text metrics, wrapping, line placement and
page breaks. Existing `inherit/initial/unset`, supported element scopes and
source-order cascade remain intact. Unsupported keywords and zero reject with `FPDF1202` (see the `font-size` row of the
property table for the full range), preserving
existing PDF bytes and output position. This is neither font family
matching, an arbitrary `font` shorthand nor general CSS Fonts support.

The [40-entry report](../examples/report-font-size-keywords.html) and
[independently authored absolute-point oracle](../examples/report-font-size-keywords-oracle.html)
feed NUnit, fontless/TrueType PDF-byte comparisons and a Linux Native AOT
qpdf/Poppler PDF and protected-recovery gate.
Implemented in source [`b95f1bd3`](https://github.com/KoalaFacts/FactsPDF/commit/b95f1bd3c5d8275bff21f399c9cf59a2d413c024).
Actual CI, independent review, private software build, human page approval
and customer distribution permission remain separate.

## Physical pica and quarter-millimetre CSS print units (source-only)

Controlled business reports now accept `pc` and `q` alongside `pt`, `px`, `mm`, `cm` and `in` in **existing, applicable physical CSS length slots**. One pica is **12 PDF points** and one `q` is **0.25mm** (so `4q` matches `1mm`). Example:

```html
<style>
  .report { width:14pc; padding:4q 1pc; border:4q solid #23456a; margin:1pc 0 2pc }
  .report h2 { font-size:1pc; line-height:1pc; margin:0 }
</style>
<article class="report"><h2>Service register</h2><p>Equipment checked.</p></article>
```

These units feed the same real PDF text/font-size, line-height, text-indent,
letter/word spacing, existing report-panel and text margin/padding
shorthands/longhands (including LTR logical sides), width/height constraints
and painted border/corner geometry as equivalent physical lengths. Existing
per-property applicability, box sizing, cascade, `!important`, inheritance,
fragmentation, resource limits and error codes are unchanged. For example,
`font-size:-1pc` and `padding:-1q` reject `FPDF1202`,
preserving any existing PDF output.

This does **not** support unknown CSS properties/elements, `calc()`,
negative box distances, general Paged Media or CLI page-geometry flags
such as `--margin 1pc`. The 40-row
[pc/q source report](../examples/report-print-pica-q.html) and
[independently authored point/mm oracle](../examples/report-print-pica-q-oracle.html)
are verified by `ReportPrintSpacingTests.cs` and the real Linux/Windows
Native AOT stylesheet validator with qpdf/Poppler, text, page and
PDF-byte equality plus failure/recovery.

Implementation commit: `ca3aef91e20792782edb49004369dfbf1e9712b3`. This source-only addition is not a
relabelled retained private candidate, public package, human PDF approval
or customer distribution grant.

## Current-source font-relative report image sizing (candidate, PR #196)

Bound JPEG/PNG `img` elements can use computed `em/rem` image dimensions
(`width`, `min/max-width`, `height`, `min/max-height`) and
`padding`. These values affect the real PDF image matrix, including
direct fixed-track table-cell image items. `em` uses the final computed
element font and `rem` the root font. Existing `!important`, CSS-wide
winners, box-sizing, aspect ratio, page geometry and protected output remain
enforced. Height percentages, `calc`, image URL loading, table structural
`em/rem` and general CSS Sizing remain explicitly unsupported.

The physical-only image notes below record earlier milestones; their
historical prohibition on image `em/rem` does not apply to this newer,
still unmerged source candidate. Refer to
[the bounded image contract](images.md#font-relative-image-boxes-for-reports-candidate-source-pr-196)
and [real PDF oracle tests](../tests/FactsPDF.Tests/FontRelativeImageSizingTests.cs).
Source `145b1bd5dc7ceb4d6b90fbe6c6c32259b0c2f430`; CI and independent
review are distinct from implementation.

## Current-source physical CSS height for bound report images

The existing `height` name now affects actual PDF image matrices on
explicitly supplied JPEG/PNG `img`, standalone or as direct fixed-column
cell items: `auto` or bounded `pt/px/mm/cm/in`. Image percentages, em/rem,
calc and object-fit remain rejected. Height alone derives width using the
resource pixel ratio; explicit width and height set the PDF axes separately.
Min/max-width affect width only; border-box deducts vertical edges once.
Real text/image placement, page movement, PNG reuse, strict diagnostics and
protected output are tested with the [36-record report](../examples/report-image-heights.html)
and its [independent point-width control](../examples/report-image-heights-oracle.html)
through NUnit and Linux/Windows Native AOT/qpdf/Poppler. This is bounded
source `7afae6b56ba8ddbaad2f434cfb4a9d35f8b7a2dd`, not a new private candidate, human approval or release.
[Full image scope](images.md#explicit-physical-image-heights).

## Current-source bounded responsive report image widths

The existing `min-width`, `max-width` and `box-sizing` CSS subset now
also applies to explicitly supplied standalone images and direct fixed-column
cell images, and `min-width`/`max-width` to a table's used width
([table width constraints](tables.md#table-width-constraints)). `max-width:100%` caps the **actual PDF content/image matrix**
to available parent/cell content width, and `box-sizing:border-box`
includes the image's padding/borders in the used width. `min-width`
can enlarge the used image width and wins above `max-width` when both
conflict. Image height always preserves resource aspect ratio. CSS-wide
keywords, selector specificity, source order and `!important` use the
existing block property pipeline. No implicit shrink, image height,
intrinsic keywords, `calc()`, `em/rem` image dimensions, automatic resource
fetch, table/column sizing or image splitting. Explicit errors preserve
the existing destination. [Image contract](images.md#responsive-standalone-and-cell-image-widths)
and the [36-record actual PDF comparison](../examples/report-responsive-images.html)
are at source `b6bebe8e3b97f13190148c6f53bed49ec2678ede`.
This is not a private package rebuild, publication or full CSS Sizing.

## Current-source word-break for invoice identifiers

**Bounded supported values:** `word-break:normal | break-all | break-word` on explicit
paragraphs/headings, including flat `p` in fixed-width cells. Normal preserves
existing wrapping and PDF bytes. Break-all offers a potential soft line break
between **each supported simple glyph** rather than only after the whole word;
it fills available width even when the word would fit on a fresh line. PDF text
positions, page counts and font-measured advances really change; the same
pagination, font, display-command and output-byte limits continue to apply.
`white-space:nowrap` and `pre` still disallow automatic breaking. The legacy
`break-word` value (Bootstrap's `.text-break`) is, per CSS Text 3, `normal` plus
`overflow-wrap:anywhere` whatever `overflow-wrap` computes to; with no
min-content sizing here it wraps byte-for-byte like `overflow-wrap:break-word`,
even next to `overflow-wrap:normal`, and a later `normal`/`break-all` replaces it.

Every recognized declaration is validated even in an unmatched stylesheet or
when losing the cascade. Existing selector specificity, `!important`,
source order, CSS-wide `inherit/initial/unset`, per-paragraph applicability
and inherited text style are used; there is no silent fallback to a browser.
Unlike `overflow-wrap:break-word`, `break-all` is not an emergency-only
wrap. Combining characters, shaping, bidi, grapheme clusters and hyphenation
are **not** implemented. `word-break:keep-all` and the rest of the line breaking and
overflow rules are described under [Overflow, clipping and line breaking](#overflow-clipping-and-line-breaking);
a glyph wider than its box now overflows it instead of failing `FPDF1302`; unsupported values/contexts
fail `FPDF1202/1201`; missing font glyphs and unsupported Unicode retain their existing explicit errors.
All pre-output failures preserve the caller's destination bytes/position.

The [48-record source report](../examples/report-word-break-identifiers.html)
and [manual-line-break oracle](../examples/report-word-break-identifiers-oracle.html)
are compared byte-for-byte by `WordBreakTests.cs` and the actual Linux/Windows
Native AOT CLI/qpdf/Poppler gate; source ac6cec7000b308b403dd95abcd14441240b1f791.
No new private installable binary, reference-page approval, release, licence
or customer access is implied. This is not full CSS Text conformance.

## Block box sizing and overflow (wave C11)

Measured against Chrome 158 print output (the c11 reference pack: 126 probe pages with DejaVu Sans) and
pinned by `BlockBoxModelCloseOutTests.cs`. This section supersedes the narrower scopes of the fixed-height
and minimum-height panel sections below where they disagree.

- **Sizing keywords.** `width`, `min-width` and `max-width` take `min-content`, `max-content`,
  `fit-content` and `stretch` (also `-webkit-min-content`, `-webkit-max-content`, `-webkit-fit-content` and
  `-webkit-fill-available`) on block boxes: paragraphs, headings, `pre`, report panels, lists, list items,
  `body` and rules. A keyword names the content-box width whatever `box-sizing` says: `min-content` is the
  widest unbreakable piece, `max-content` the content on unbroken lines, `fit-content` max-content clamped to
  the available width but never below min-content, and `stretch` fills the containing block less the
  margins. Content is measured with the glyph widths the line wrapper uses, through nested blocks (their
  margins, borders and padding), lists (with their marker padding), tables and flex and grid containers.
  A keyword on a flex or grid item, an image, a table or a table part fails `FPDF1202`.
- **Percentage heights.** `height`, `min-height` and `max-height` take percentages on block boxes. A
  percentage refers to the containing block's content height when that height is definite (a length
  height, or a percentage of a definite one, constrained by min-height and max-height); otherwise it
  computes to `auto`, `0` or `none`, as in Chrome (`min-height` alone never makes a height definite). The
  root's containing block is the page area, so `html,body{height:100%}` makes `height:50%` half the page
  content height. A `height` on `body` or `html` (the `height: 297mm` of an A4 template) does not hold
  back content that fills more pages: without a border, a bottom padding or a clip it is laid out as a
  minimum height. `calc()` mixing a percentage and a length resolves the same way. Percentages on flex
  and grid containers and items, inside a flex item or table cell without a definite ancestor height,
  on images and on tables, table cells and rows fail (`FPDF1201`/`FPDF1202`).
- **max-height everywhere and `min-height:auto`.** `max-height` caps every block box (panels, paragraphs,
  headings, lists, list items, `body`): content taller than the cap overflows it (or is clipped by
  `overflow:hidden`/`clip`, adding no page) and what follows starts below the cap; `min-height` wins over
  `max-height`, and both constrain `height`. `min-height:auto` is accepted (no minimum for a block). A
  capped box whose content runs onto another page fails `FPDF1302`: Chrome ends the box at the cap and
  continues the overflow on the next page while the following content stays on the earlier page.
  `max-height` on flex and grid containers and items fails `FPDF1201`.
- **Table cells and rows.** `height` on a `td`/`th` is a minimum height for its row (its content box plus
  padding and borders, or its border box with `box-sizing:border-box`), and `height` on a `tr` is the
  row's minimum height; the cell content keeps its vertical alignment. Chrome ignores `min-height` and
  `max-height` on rows and cells, `width`, `min-width` and `max-width` on rows and row groups, and
  `overflow` (and `overflow-clip-margin`) on rows, row groups and columns: those declarations are
  validated and change nothing. `overflow` other than `visible` on a `td` or `th` clips the cell's content to its
  padding box on every fragment of the cell; a cell never scrolls, so `auto` and `scroll` print like `hidden`, as in
  Chrome, and `overflow-clip-margin` on a clipping cell fails `FPDF1201`. Percentage cell and row heights fail `FPDF1202`; heights on tables and
  row groups and min/max widths on cells, columns and captions still fail `FPDF1201`, except their initial values
  (see [resets for every element](#resets-for-every-element)).
- **Rounded clips and `overflow-clip-margin`.** A box with `border-radius` that clips both axes clips to
  its inner rounded edge (each corner radius less the adjacent border widths, elliptical when they differ);
  one clipping axis clips to straight edges, as in Chrome. `overflow-clip-margin` takes `content-box`,
  `padding-box` or `border-box` and a non-negative length in either order: on an axis that computes to
  `clip` it moves the clip edge to that box and outsets it by the length (rounded corners grow by the
  length too); `hidden` ignores it. Percentages and other boxes fail `FPDF1202`.
- **Still failing.** `overflow:scroll` and an overflowing `auto` axis outside table cells fail `FPDF1201` (Chrome
  prints platform-specific scrollbars). Content that overflows a fixed-height box inside a balanced multi-column
  container fails `FPDF1302`. A fixed-height or minimum-height box is still moved whole to the next
  page where Chrome would split it at the page end, and a fixed-height box whose content overflows across
  a page fails `FPDF1302`. A `width` on html that equals the width of the page area (`100%`, or
  `210mm` on an A4 page without margins, as print style sheets write it) changes nothing and is accepted;
  any other fails `FPDF1201`, as it would narrow the root box or overflow the page. html padding and
  border, and table, row group and caption heights are not implemented.

## Current-source fixed-height report panels

**Exact scope:** Controlled `div`, `section`, `article`, `blockquote` report
cards outside lists and tables accept `height:auto` (initial), unitless
exact zero or bounded nonnegative `pt/px/mm/cm/in`, own-final-font `em`
and root `rem`. Winning declarations use the established selector
specificity, source order, `!important` and `inherit/initial/unset`
pipeline. The default is `auto`; it is not inherited implicitly. All
declarations, including losing and unmatched ones, are validated. Unsupported
`height` contexts are never ignored as a best-effort browser fallback.

**Real PDF geometry:** A `height:85pt` short inspection card reserves 85pt
of **content** height with `box-sizing:content-box`, plus its actual
top/bottom padding and border. `box-sizing:border-box` includes those
decorations in 85pt (but never lets them shrink below their thickness).
The existing `min-height` takes the larger lower bound when both are
declared. Backgrounds and borders paint the reserved box, and following
text moves by its physical height; an empty unpainted panel still reserves
space. A card that fits a fresh PDF page is moved whole when it cannot fit
in the remaining space. No silent overflow or clipping is allowed.

**Fail-closed boundaries:** If natural content would exceed that
chosen fixed/minimum outer height, including authored line and paragraph
spacing, or would need a second page, conversion fails `FPDF1302`,
preserving the existing PDF bytes and output position. `height:auto`
retains the previous natural, fragmentable layout. Percentages,
negative numbers, `calc()`, `max-height`, `vh/lh`, height on paragraphs/
headings/body/inline, images, tables, lists or nested list/table panels
fail explicitly with `FPDF1201`/`FPDF1202`. This is not general CSS
Sizing, overflow, flex/grid or arbitrary HTML-to-PDF support.

The [40-card facilities report](../examples/report-fixed-height-cards.html)
has a [separate minimum-height physical layout
control](../examples/report-fixed-height-cards-oracle.html), checked in
real Linux/Windows Native AOT CLI PDF bytes, qpdf integrity, Poppler text
positions and protected failure/recovery paths. Source NUnit
`ReportPanelFixedHeightTests.cs` checks cascade, computed font units,
paint, page movement, overflow and managed CLI/API parity.
Source implementation at `9f141fbc33bb2c4a3764b12c6c8c52b8c2bd00bc`
does not update an old private binary, satisfy human page review or grant
customer distribution rights.

## Current-source minimum-height report panels

**Supported:** Ordinary `div`, `section`, `article` and `blockquote` outside
lists and tables can set `min-height` to a bounded nonnegative `pt`, `px`,
`mm`, `cm` or `in` length, unitless exactly zero, a root-computed `rem`
or own-final-font `em`. All lengths resolve to PDF points before layout.
Only actual CSS winners resolve against computed font sizes; unmatched and
losing declarations still undergo syntax/value/applicability validation.
The default initial `min-height` imposes no minimum. It does not inherit by
default. Explicit `inherit` takes the direct parent's computed minimum;
`initial` and `unset` reset to no minimum. Ordinary selector specificity,
source order and `!important` apply without a separate cascade.

**Visible PDF behavior:** The chosen minimum reserves actual vertical page
space for the panel, including empty unpainted panels. For
`box-sizing:content-box` (the default), the specified minimum is inside
vertical padding and borders; with `box-sizing:border-box`, the minimum
includes those decorations (never less than their combined thickness).
Normal content that naturally occupies more height remains the winner:
text lines, fonts, backgrounds, borders and page continuations keep existing
behavior. A short minimum-height panel moves whole to a fresh page when it
cannot fit at the current cursor. A minimum too tall for a fresh page and
its required leading spacing fails `FPDF1302` rather than silently
overflowing. Naturally long boxes can still fragment across pages, with
no extra phantom minimum-height pages. Existing `MaxPages`,
`MaxDisplayCommands`, CSS work and destination protection remain active.

**Excluded:** Unrestricted `height` and `max-height` remain unsupported;
a separate one-page fixed-`height` report card mode exists above, not
a general CSS sizing engine. Percentages (indefinite paged content height),
`auto`, negative values, `calc()`, viewport/`lh` lengths, implicit
table/list/image/inline sizing, and `min-height` on `p`/headings/body,
tables or any list/table descendant explicitly fail
`FPDF1201`/`FPDF1202`. Overlarge or unplaceable minimum geometry rejects
`FPDF1302`; the previous caller PDF bytes/position are preserved.
A scoped [inspection example](../examples/report-min-height-cards.html),
`ReportPanelMinHeightTests.cs`, and
[a 40-card Native AOT comparison](../examples/report-min-height-cards-native.html)
against an independently specified `padding-top` PDF oracle verify true
text/paint geometry, font-unit parity, page movement, native output,
failures and recovery. This source addition does not rebuild the retained
preview, approve unseen reference pages or grant customer rights.


## Current-source rounded business-report cards (2026-11-01)

`border-radius` and the four corner longhands (`border-top-left-radius`, `border-top-right-radius`,
`border-bottom-right-radius`, `border-bottom-left-radius`, and the logical `border-start-start-radius`
family) round report panels, paragraphs, headings, tables, `td`, `th`, captions, lists, list items,
inline boxes, and `img` and `svg`, whose picture is cut along the inner curve. Each radius is any non-negative length (font-relative units and `calc()` included) or a
percentage: a horizontal one is of the border box's width, a vertical one of its height. The shorthand
takes one to four values, and one to four vertical ones after `/`; a longhand takes one or two. As in
Chrome, `-webkit-border-radius: a b` means `a / b`. Radii that overlap shrink together until they fit the
box, and a corner with a zero radius on either axis is square.

The background and the border follow the curve, printed as Chrome prints them:

- painted sides that share a style and colour are one ring between the outer and the inner edge, whatever
  their widths; the inner radius is the outer one less the side's width, and square once that reaches zero;
- otherwise each side paints the part of the ring inside its own polygon. Two sides meet on the line from
  the outer corner through the inner corner, up to the chord of the inner curve;
- `double`, `groove`, `ridge`, `inset` and `outset` split the ring into the same bands as a square box;
- `dashed` and `dotted` stroke the middle of the ring as one closed path, clipped to the ring, with the
  gap fitted to the whole path (dots up to 3px wide keep their gap);
- `background-clip` shrinks each corner by the border and padding beside it, so unequal ones are elliptical.

On a box that continues across pages only the first fragment's top and the final fragment's bottom are
curved, and a wrapped inline box curves only its own first and last ends. As in Chrome, a radius on `tr`,
row groups, `col` and `colgroup` does nothing, and the borders of a `border-collapse:collapse` table stay
square while its backgrounds are rounded.

The shorthand is expanded into four separate cascade candidates **before** matching, so a later or more
specific longhand overrides its single corner and `!important` competes per corner. `inherit` takes the
corresponding corner from the direct parent; `initial` and `unset` reset it.

Still failing: a percentage radius on a box that spans pages (`FPDF1302`, it depends on the height of the
whole box); a radius on images, rules, `html` and `body`, and an `outline`
on a box with rounded corners (`FPDF1201`). Malformed and negative radii fail `FPDF1202`.
Pinned by `RoundedBorderTests.cs`, `RoundedCornerLonghandTests.cs` and `RoundedReportPanelTests.cs`.
This is source capability, not part of the previously retained private
preview binary, human PDF approval or an evaluation grant. The
[54-card authored sample](../examples/report-rounded-panels.html) and
[separate 16px/12pt projection](../examples/report-rounded-panels-oracle.html),
plus the [50-card four-corner report](../examples/report-asymmetric-rounded-panels.html)
and [separately authored physical-length oracle](../examples/report-asymmetric-rounded-panels-oracle.html),
plus the [50-card corner-longhand report](../examples/report-corner-longhands.html),
exercise actual PDF bytes and pagination; NUnit and Linux/Windows
Native AOT/Poppler/qpdf tests verify painted curves, byte-for-byte
shorthand/longhand equivalence and protected-error recovery.

## Current-source font-relative padding on fixed-column table cells (candidate)

Invoice templates with fixed column tracks may use nonnegative, bounded
`em` and `rem` in `padding`, its four physical side longhands,
and LTR `padding-inline` / `padding-block` (including their longhands)
on actual `td` and `th` cells. `em` uses the cell's final computed
font size after the cascade; `rem` uses the computed HTML root size
(or configured initial font when the root is absent). The result is a
physical cell inset before row measurement. It changes real PDF glyph
positions, wrapping, backgrounds, fixed-track content widths and
page continuation/repeated headings, rather than accepting CSS syntax alone.
Supported percentages still use the track width as before.

Example: with a 16pt root and a 10pt cell, `padding:0.2em 0.25rem`
is `padding:2pt 4pt`. Cascade, source order, `!important` and
CSS-wide keywords continue to use the existing computed side values.
The [24-row invoice](../examples/report-cell-relative-padding.html)
has an [independently authored point-value oracle](../examples/report-cell-relative-padding-oracle.html);
[actual HTML-to-PDF equality, page/header, geometry, font and protected-error
tests](../tests/FactsPDF.Tests/TableCellRelativePaddingTests.cs)
exercise the same fixed table layout and paint path.

This does not add font-relative sizing to `table`, `col`, rows,
table groups or table cell widths, or give nested cell paragraphs their own
box insets. Negative/oversized values, `calc()`, impossible track geometry
and unsupported elements still fail, preserving any existing PDF output.
It is not generic CSS Tables, Grid, or Flex; candidate only until
review, exact-head CI and normal integration.

## Current-source bounded vertical alignment for fixed-column table cells

Fixed-column `td` and `th` accept the real PDF-rendered values
`vertical-align:top`, `middle` and `bottom` for an intact table row.
The shorter cell's text and direct image placements move by half/all
the available vertical gap, while backgrounds, borders and column
dimensions remain unchanged. Whole rows and repeated headers work in
multi-page reports, with the existing selector cascade and `!important`.

`inherit` reads the computed parent; `initial`/`unset` return to
non-inherited `top`. No alignment is silently ignored: split-body-row
middle/bottom fails `FPDF1302`, baseline/sub/super/length/percentage
values on a cell, row or row group (whose value the cells inherit) fail `FPDF1202`, and other targets fail `FPDF1201` —
except the initial value `baseline`, which changes nothing outside tables and
is validated and dropped there, even on void elements such as `br` (resets such as `*{vertical-align:baseline}`
render while no table cell matches). On a block box (paragraphs, headings, panels, lists, list items, `table`, `caption`, `hr`) every valid keyword, length or percentage is dropped too, because vertical-align applies only to inline-level and table-cell boxes (Chrome 158 prints the page unchanged); on inline text a non-baseline value still fails `FPDF1201`.
This does not implement general CSS inline vertical alignment or
CSS Tables. See [the table contract](tables.md#vertical-alignment-in-whole-table-rows),
[the source tests](../tests/FactsPDF.Tests/TableVerticalAlignmentTests.cs)
and [the 40-row report](../examples/report-table-vertical-align.html).
This is source-only, not a rebuilt private candidate or authorised distribution.

# Embedded CSS stylesheets and selectors


## Current-source colored and patterned report text decorations

Controlled invoice corrections, inspections and approval notes support one text
decoration line: `none`, `underline`, `line-through` or `overline`.
`text-decoration-line` chooses the line; `text-decoration-style` supports
`solid`, `dashed` or `dotted`, and `text-decoration-color` accepts `currentcolor`
or opaque `#rgb`, `#rrggbb`, named/RGB colours from the existing palette.
The `text-decoration` shorthand takes exactly one line keyword plus optionally
one supported stroke, one colour and optionally one bounded length for the
decoration thickness, in any order. `none` stands alone.
Shorthand omission resets stroke to `solid`, ink to `currentcolor` and
thickness to `auto`.
Normal declaration order, specificity, `!important` and CSS-wide
`inherit`/`initial`/`unset` work through the existing cascade.

```html
<style>
  .old { text-decoration: line-through dashed #c02020; }
  .new { text-decoration: underline dotted #008000; }
</style>
<p class='old'>Original estimate AUD 3,450.00</p>
<p class='new'>Reviewed estimate AUD 3,200.00</p>
<p style='color:blue;text-decoration:overline dashed currentcolor'>Signed off</p>
```

On supported paragraph/heading and inline text runs, the selected ink and
pattern paint an actual PDF path at a font-proportional height, as wide as the
**real measured glyph width**. Dashed and dotted lines run between whole pixels
with the dashes and dots of a [border side](#double-groove-ridge-inset-and-outset-borders)
of the same thickness, except that dots up to 3px are plain squares one width
apart. Wrapped lines and subsequent pages paint
their own runs, including explicit TrueType faces. Existing solid
underline/strike-through output remains byte-identical by default.

This is a deliberately **bounded** CSS Text Decoration subset: no simultaneous
lines, `double`, `wavy`, unbounded thickness/offset,
general HTML edit semantics (though u/s now render actual lines),
browser-style descendant decoration propagation, bidi,
or complex shaping. Invalid values and targets raise `FPDF1202`/`FPDF1201`,
unpaintable geometry `FPDF1302`, and insufficient paint/byte budget `FPDF1401`.
Failures preserve the original PDF destination. Tests cover API/CLI, actual
PDF paint streams, TrueType glyph widths, inline overrides and multipage flow.
See [printable 60-entry report](../examples/report-text-decoration-paint.html)
and [regressions](../tests/FactsPDF.Tests/TextDecorationPaintTests.cs).
Exact-head CI, independent review, retained binary and human PDF approval
remain separate from this source implementation.
## Current-source computed font-relative border widths (candidate)

The existing bordered-report path accepts `em` (own final computed
`font-size`) and `rem` (computed HTML root) on all supported physical and
LTR logical border-width declarations, including `border` and `border-width`
shorthands. The winning length is converted once to a fixed point width before
box measurement, PDF paint and pagination. CSS selector specificity, inline
styles, `!important`, `inherit/initial/unset` and independently resolved
side values are preserved. Unmatched invalid declarations still fail closed.

Scoped to previously painted ordinary blocks/paragraphs/headings, bound
images, and explicit fixed-column tables / cells. The element's computed font
must be known; col/row/inline structural border declarations remain
inapplicable. Percentage/negative/`calc()` border widths, `em/rem` outline
widths and font-relative corner radii remain unsupported. Physical border
widths and the default unstyled output retain their existing behavior.

## Current-source bounded patterned report borders

The existing CSS box targets (ordinary report boxes, images and fixed-layout
tables/cells where borders were already implemented) now accept
`solid`, `none`, `dashed` and `dotted` for `border-style`,
`border-top/right/bottom/left-style`, and the corresponding `border` and
individual side shorthands. The 1–4-value `border-style` expansion and CSS
importance, specificity, source order and per-side CSS-wide keywords continue
to use the existing cascade. A style is non-inherited unless `inherit` wins.
Border widths remain the existing nonnegative, bounded absolute values and
thin/medium/thick; colours use the existing RGB (with alpha) and `currentcolor`
rules. There is no new element applicability, font synthesis or layout mode.

A nonzero dashed or dotted edge paints Chrome's dashes or dots
([dashed and dotted sides](#double-groove-ridge-inset-and-outset-borders)). Each side is contained in the
existing border rectangle, charged as one display command, and enclosed
in PDF `q/Q` graphics state. Fill backgrounds and legacy solid rectangles
are unchanged. Patterned edges consume the *same* measured geometry as solid
ones: padding, text X/line wrapping, nested boxes and table/image positioning
are not estimates. At page boundaries vertical strokes restart their pattern;
top/bottom strokes appear only on first/last decorated fragments. There is
no global dash continuity across pages or CSS background clipping.

Only the supported patterns are painted. `hidden` is `none`; `double`,
`groove`, `ridge`, `inset` and `outset` are
[painted as mitred bands](#double-groove-ridge-inset-and-outset-borders). Arbitrary `border-image`,
invalid mixed shorthand terms and out-of-scope elements
fail with existing `FPDF1201/1202`; impossible widths with `FPDF1302`,
display-command limits with `FPDF1401`. Border widths are snapped to whole
CSS pixels first (a width below 1px is 1px), so no patterned stroke is thinner
than 0.75pt. Invalid input never overwrites a
previous PDF file; subsequent valid conversions recover normally.

The [76-record multipage report](../examples/report-patterned-borders.html)
is verified through the real Native AOT CLI, uncompressed PDF stroke
commands, Poppler item positions, page bounds and failure/recovery checks
in `scripts/verify_native_feature_paths.py`; source NUnit cases separately
check cascade, all sides, exact solid byte preservation, cross-page borders,
resource limits and invalid values. That is scoped engineering evidence,
**not** human page approval, release, or full CSS Borders conformance.

## Border and outline width snapping

Chrome computes every border width and outline width in whole CSS pixels: a width between 0 and 1px
becomes 1px and any other width is floored (measured in Chrome 158's print output, C10 reference
pack `width-snap-*`). FactsPDF computes them the same way, in layout and in paint: `1pt` (1.33px)
is 1px (0.75pt), `2pt` is 2px (1.5pt), `3pt` is exactly 4px, `0.5px` is 1px, `2.5px` is 2px, and
`thin`/`medium`/`thick` stay 1px/3px/5px. A positive `outline-offset` is floored the same way. Text
and boxes after a snapped border move accordingly (`ChromeBorderGeometryTests.cs`).

## Double, groove, ridge, inset and outset borders

`border-style`, its side longhands, the LTR logical style longhands and every `border` shorthand
accept `double`, `groove`, `ridge`, `inset` and `outset` on every element whose borders are already
painted: report panels, paragraphs and headings, inline boxes, list items, images and table cells
in the separated border model. They print as Chrome prints them (Blink's box border painter,
`BorderBands.cs`):

- A box with such a side, with a `dashed` side, or with solid sides of different colours (a
  transparent side counts as its own colour) paints **every side** as a filled polygon between the
  outer and the inner border edge, **mitred** along the diagonals from the outer to the inner corners,
  so adjacent sides of different colours or shades meet on a diagonal as in Chrome. Each band meets
  the adjacent side at the same fraction of that side's width, so the bands of all four sides join
  into rings. A box whose painted sides share one colour and style keeps the plain rectangles.
- `double` is two stripes of the border colour, each round(width / 3) whole CSS pixels, at the
  outer and at the inner edge (3px: 1px stripes and a 1px gap; 4px: 1px stripes, a 2px gap; 5px:
  2px stripes, a 1px gap). Narrower than 3px it is solid, as in Blink.
- `groove` and `ridge` are two halves, the outer one (width + 1) / 2 whole pixels: a groove paints
  its outer half as `inset` and its inner half as `outset`, a ridge the reverse.
- `inset` paints the top and left sides in the dark shade and the bottom and right sides in the
  lit shade; `outset` the reverse.
- The shades, measured in Chrome 158 for 26 colours (`shade-*`): a colour no further from black
  than `#202020` (squared RGB distance) is first lightened with Blink's `Color::Light()` and is its
  own dark shade; any other colour's dark shade is `Color::Dark()` (every channel scaled by
  (v - 0.33) / v, v the largest channel). The lit shade is `Color::Light()` (channels scaled by
  min(1, v + 0.33) / v; black becomes `#545454`) of that colour when it is further from white than
  `#ececec`, else the colour itself. So black prints `#545454`/`#a8a8a8`, red `#ab0000`/`#ff0000`
  and `#336699` `#172e45`/`#4f9eee`. A translucent colour keeps its alpha. A side whose colour is
  `currentcolor` uses `#eeeeee` whatever the text colour (WebKit's legacy rule: `#9a9a9a`/`#eeeeee`).
- A page fragment that continues a box has no top or bottom side and an inline box fragment that
  continues on another line no left or right side; the sides beside them end square there.
- The bands are artifacts in Tagged PDF, like every border, and each band is one display command.

A `dashed` side is dashes along its whole outer length, clipped to its mitred polygon: each dash is
three widths long with a gap of two widths below 3px, two widths with a gap of one width from 3px,
and the gap is stretched or shrunk to the nearer of the two dash counts that start and end the side
with a dash (Blink's `SelectBestDashGap`; Chrome 158 prints a 3px dashed 206px side as 23 dashes with
3.09px gaps). A side shorter than two dashes and a gap shrinks all three to fit, and one no longer than
two dashes is solid. Each dashed side is one display
command; a dashed border never fails for being thin or short.

A `dotted` side also runs along its whole outer length, clipped to its mitred polygon, and may share a
box with any other style. Up to 3px it is square dots two widths apart with a dot at each end; the first
gap depends on the length in whole pixels, and an end dot can be a pixel longer (measured for every
length from 1px to 49px). Wider sides have round dots, the gap fitted like a dash's. A dotted `outline`
prints the same way.

Still failing:

- in a `border-collapse:collapse` table they fail `FPDF1201`.

Pinned by `BorderBandTests.cs`, `ChromeBorderGeometryTests.cs` and `ReportPatternedBorderTests.cs`;
the fieldset's groove is drawn by the same code (`DetailsSummaryFieldsetTests.cs`).

## Current-source inherited report text flow

Existing bounded `overflow-wrap:normal|break-word|anywhere`,
`word-break:normal|break-all` and nonnegative `text-indent` may now be
declared on `html`, `body` and ordinary `div`/`section`/`article`/`blockquote`
report containers outside list/table structures. The computed values inherit
to descendant `p`/headings; they affect the measured glyphs, wrapping,
first-line placement and page flow, rather than merely parsing CSS. A child
declaration, `!important` cascade or CSS-wide keyword continues to win
according to the existing scoped CSS rules. Percent indentation resolves
against the final paragraph content width; `em` uses the declaring host font.

A flat paragraph inside a fixed-column table cell may inherit these text
behaviours from an outer report container. The first line's `text-indent`
is included in the actual cell glyph X position and remaining width for
left/centre/right alignment, while later wrapped or explicit-break lines do
not indent again. Direct `text-indent` on the cell paragraph and CSS
declarations on table/list structural elements or inline spans still reject
with `FPDF1201`. Unsupported words/units and unfit glyph geometry keep the
existing `FPDF1202/1302` protection. This does not implement general
CSS Text, `word-break:keep-all`, RTL or complex
Unicode shaping. The independent HTML-to-PDF coordinate, byte and
failure-recovery tests are in
[`InheritedReportTextFlowTests.cs`](../tests/FactsPDF.Tests/InheritedReportTextFlowTests.cs).

## Current-source inherited white-space in business report containers

A declaration of `white-space:normal`, `nowrap`, `pre-line`, `pre-wrap`
or `pre` on `html`, `body`, or an ordinary
`div`/`section`/`article`/`blockquote` now sets inherited
whitespace behavior for nested paragraphs and headings. The final paragraph
uses the same measured glyph geometry, wrapping and PDF page breaks as if
that paragraph declared the computed value itself. Thus a whole report section
can opt into multiline preserved text without repeating CSS on every `p`.
The existing CSS cascade and `!important` select the container's winner;
children may override it or reset with `initial`. Both style attributes and
stylesheets take the same path. This does not authorize declarations on
inline elements, list/table structural elements or image boxes, nor new
whitespace keywords, tabs, shaping or general browser layout.

```html
<style>.customer-note { white-space: pre-line }</style>
<section class="customer-note"><p>Work completed
Follow up Friday</p><p style="white-space:normal">Invoice settled</p></section>
```

The [inherited-mode PDF tests](../tests/FactsPDF.Tests/InheritedWhiteSpaceReportTests.cs)
use explicit-child style oracles, a 48-entry paginated report and protected
invalid-input recovery. Existing paragraph/table-cell limits remain unchanged.

## Current-source multiline report notes

Explicit `p` / `h1`–`h6` report text, including an explicit paragraph in
a fixed-width table cell, accepts `white-space:pre-line`. This **changes actual
PDF glyph baselines and pagination**, not only the CSS parser. ASCII space and
tab runs collapse like `normal`; LF, CRLF (one break), CR, and form feed retain
logical line breaks. Spaces adjacent to those breaks disappear; a final authored
segment break is ignored, but consecutive interior breaks create empty lines.
HTML `<br>` remains an explicit break, including after a source break.
Soft wrapping, word measurement, font fallback, `overflow-wrap:break-word`,
`text-align`, first-line indent and all existing box resource limits still apply.

```html
<p style="white-space:pre-line">Asset 018
  Inspection complete
  Follow-up next week</p>
```

Stylesheet selectors, inline declarations, `!important`, `inherit`,
`initial`, `unset`, and element computed inheritance follow the same
whole-paragraph cascade as `normal`/`nowrap`. `pre-line` does **not** retain
runs of spaces or tabs, allow arbitrary preformatted text, or enable RTL,
vertical writing, bidi, complex shaping, negative length or new font sources.
Explicit declarations on spans, images and table structural elements
still fail `FPDF1201`; ordinary document/report containers can now set inherited white-space. `break-spaces`, functions and mixed
keyword values still fail `FPDF1202`, including unmatched selector declarations.
Overwide unbreakable tokens fail `FPDF1302`; missing fonts retain their
existing resource errors. Failed CLI/API output preserves a previous PDF.

The [72-record authored note report](../examples/report-pre-line-notes.html)
and [separate HTML-br oracle](../examples/report-pre-line-notes-oracle.html)
exercise actual output bytes and paginated glyph placement, including
Linux/Windows Native AOT and Poppler checks via
`scripts/verify_native_feature_paths.py`. Initial source implementation
commit: `6ab5d2c8ff3c10c76e928b6ad192d9ac46965c89`. This source scope
does not imply current package publication or human page approval.

## Current-source preformatted audit blocks

The explicitly closed `<pre>` element is a bounded **standalone report
paragraph**. It has the same default 1em margins as a
plain `p`, but its default whitespace flags are equivalent to
`white-space:pre`: authored U+0020 spaces (including leading, consecutive
and trailing), CRLF/CR/LF/form-feed line breaks and explicit `<br>` become
measured PDF advances/lines. A line never automatically wraps at words,
spaces or CJK opportunities. Each line must fit the computed content width
and first-line indent, otherwise `FPDF1302` leaves the previous PDF intact.
Only glyphs supplied by the caller's font roles or built-in Courier can paint;
there is no default browser font family or inferred mono-style substitution.

```html
<pre>REF001   OK
REF002   NEEDS REVIEW
TOTAL    002</pre>
```

`white-space:pre` also applies on `p`/headings including explicitly styled
`p` inside a fixed-column table cell; author CSS on `pre` may choose other
supported whole-paragraph modes. Selector/inline cascade, `!important`,
CSS-wide `inherit`/`initial`/`unset`, real font metrics, page continuation,
text colours and output recovery use the existing paragraph engine.
No `pre` within a table/list, no nested block elements within `pre`, no
unclosed `pre`, tab stops, complex shaping, RTL or `break-spaces`.
In preserving modes, unsupported control whitespace (including tab)
raises `FPDF1305`. Inline `white-space` declarations remain unsupported
(`FPDF1201`); invalid values raise `FPDF1202`.

The [72-row source example](../examples/report-preformatted-audit.html)
and [separately authored pre-wrap equivalent](../examples/report-preformatted-audit-oracle.html)
must produce byte-identical PDFs while every authored line fits. Native
AOT/Poppler geometry checks measure the extra two-space x advance and
confirm page text, overflow failure and output restoration. Source commit
`d8d1a9e083bfc83829275ec08f6038261b4e1663`; this is not full HTML
`pre` support, a released CLI or a human-approved reference PDF.

## Current-source preserved-space report notes

For authored notes with meaningful horizontal spacing, explicit paragraphs
and headings can opt into `white-space:pre-wrap`. Unlike `pre-line`, each
literal U+0020 space is measured and painted as a glyph, including spaces at
the start/end of a line and repeated spaces between labels. CRLF (including
across styled spans), CR, LF and form feed create real line boxes. `br`
continues to force a break. Ordinary soft word wrapping still happens at
spaces and existing CJK opportunities, with actual page continuation and
full destination-file protection on failed conversion. Leading spaces count
towards the available line width; when necessary they wrap onto another
line instead of disappearing. CSS `text-align`, inline font metrics,
font fallback, `overflow-wrap:break-word`, and existing resource budgets
operate on the measured output.

```html
<p style="white-space:pre-wrap">REF001  ASSET   CHECK
  OWNER:  AB</p>
```

Boundaries: only whole explicit `p`/`h1`–`h6` (including explicit
paragraphs in fixed-width table cells). Container/span/structural-table
declarations remain `FPDF1201`. Tab characters and other unimplemented
control whitespace need tab-stop/text processing and fail `FPDF1305` rather
than collapsing silently. `pre`, `break-spaces`, CSS Text shorthand
combinations, RTL and complex shaping are unsupported (`FPDF1202` for
unsupported values). Extremely long words, or a single space wider than
the measured line, fail `FPDF1302`. This is a documented bounded PDF
report behavior, not general browser CSS `pre-wrap` conformance or a
released preview binary.

The [72-entry preserved-space report](../examples/report-preserved-space-notes.html)
has a [separately authored collapsed-space control](../examples/report-preserved-space-notes-oracle.html);
`WhiteSpacePreWrapTests.cs` checks exact glyph runs, TrueType metrics,
CSS cascade, page continuation, table cells and negative recovery.
`verify_native_feature_paths.py` checks actual Native AOT Poppler word
offsets against that control, unique references, equal line baselines,
pagination and preserved output across failed-then-successful conversion.
Source SHA of the implementation remains distinct from published binaries.

## Aligned lines wider than their box

`text-align: right`, `center` and `end` move a line only within the room its box has (CSS Text 3
section 6.1). A line that is wider than the box, such as a word that cannot break in a narrow table
cell or flex column, starts at the start edge and overflows the end edge, as it does with
`text-align: left`; it never moves out past the start edge. Compared with Chrome on a paragraph, a
`div`, a fixed-layout table cell and flex items; pinned by `AlignedOverflowTests`.

## Current-source LTR text-align start/end

The engine renders `text-align:start` and `text-align:end` on the same
supported paragraphs, headings and inherited text containers as physical
`text-align:left/right`. In the **existing left-to-right horizontal-only**
report model, `start` resolves to `Left` and `end` to `Right` as computed
text styles. Embedded selectors, inline styles, specificity, `!important`,
inheritance and `inherit/initial/unset` continue to select the resulting
physical side. No declaration is accepted then ignored: the measured
per-line PDF glyph start X, font advances, padding/width/indent and
pagination use the same renderer as explicit left/right. Default/no-CSS
output bytes remain unchanged.

Vertical writing is out of scope. `direction` takes `ltr` and `rtl` and `start`/`end` follow it; see
[Right-to-left paragraphs, blocks and tables](feature-notes.md#right-to-left-paragraphs-blocks-and-tables). Inline spans cannot specify start/end or justify;
unknown/multi-token values such as `match-parent`, `justify-all` and
`start end` fail `FPDF1202`, inline alignment
fails `FPDF1201`, and geometric failures retain `FPDF1302`. The prior
destination PDF and stream position remain protected. Existing
`text-align:justify` behavior and its final-line/space limitations are
unchanged; this is **not** full CSS Text support.

The [46-entry paginated LTR example](../examples/report-logical-text-align.html)
and separately authored [left/right oracle](../examples/report-logical-text-align-oracle.html)
are compared as real equal PDF bytes by Native AOT with qpdf, searchable
first/last markers and protected-error recovery. Source
`LogicalTextAlignmentTests.cs` also covers glyph coordinates, cascade,
inheritance, explicit TrueType metrics, page continuation and negatives.
Exact-head CI, independent review, private candidate distribution and
human page approval remain separate gates.

## Current-source bounded quoted-report panels

`blockquote` is a **real block container** at report root or inside ordinary
body/div/section/article/blockquote contexts. It accepts direct text,
explicit paragraphs/headings and their existing permitted inline children,
with the same block CSS properties and positional painting as a `div`.
Its default outside margins (which collapse like any block margin) are **1em top/bottom and 40px (30pt)
left/right**, Chrome's. Those values are actual PDF layout insets, not ornamental
metadata; an unstyled quote is byte-equivalent to a `div` using
`margin:1em 40px`. The normal per-property cascade can override the
defaults with physical or LTR logical margin/padding declarations; explicit
`initial`/ `unset` reset to zero and `inherit` reads the computed parent
side. Inherited text colour/fonts, backgrounds, solid per-side borders,
width/min/max-width, `box-sizing:border-box`, alignment and multiline
pagination reuse their already bounded element contracts.

Unsupported: quote-in-list, quote-in-table/cell, quote-in-inline; `cite`
and browser citation metadata; CSS generated quote marks; `q`/`cite`
elements; RTL/vertical writing; negative margins; vertical
margin percentages/auto; height, arbitrary display and floating. Existing unsupported CSS and unplaceable geometry reject
with `FPDF1101/1103/1201/1202/1302`, preserving the original PDF output
on conversion failure. Quoted content is a `BlockQuote` structure element in the [tagged PDF](tagged-pdf.md).
No separate font download or asset is involved.

[44-item paginated quoted service report](../examples/report-blockquotes.html)
and its [physical div oracle](../examples/report-blockquotes-oracle.html)
prove real PDF-byte equivalence, searchable text, page fragments and protected
failure recovery via `BlockquoteReportTests.cs` and
`scripts/verify_stylesheets.py` on supported actual CI platforms. New
source evidence is not a human PDF approval or private candidate rebuild.

## Current-source LTR logical report spacing

Four logical shorthands are supported for **normal left-to-right horizontal
writing only**: `margin-inline` maps inline-start/inline-end to
`margin-left`/`margin-right`; `margin-block` maps block-start/end to
`margin-top`/`margin-bottom`; `padding-inline` and `padding-block`
map to their analogous physical sides. One value supplies both sides; two
values supply start and end in that order. A CSS-wide `inherit`, `initial`
or `unset` must be alone; `!important` and the existing stylesheet/
inline per-longhand cascade apply normally. Expansion counts both emitted
declarations against `MaxCssDeclarations`, including unmatched rules.

This is a **rendered geometry feature**, not an accepted-but-ignored alias:
on `p`/`h1`–`h6`, `margin-block` uses nonnegative
`pt/px/mm/cm/in/rem/em` (or zero), and `margin-inline` uses the existing
bounded nonnegative physical lengths plus percentage/auto outside table cells.
On normal `div`/`section`/`article` panels and standalone `hr`, the
same physical outside-box margins are applied: horizontal `auto` can centre
an explicit width; vertical percentages/auto are rejected. Padding maps to
the existing box model on permitted painted boxes, using nonnegative
`pt/px/mm/cm/in/%/rem/em`, with vertical percentages resolved from the
containing **width**. Relative `em` uses the element's final computed font,
and `rem` the computed root font. Zero values retain original geometry.
Logical sizing (`inline-size`, `block-size`, `min-inline-size`, `max-inline-size`,
`min-block-size`, `max-block-size`), logical corner radii
(`border-start-start-radius`, `border-start-end-radius`, `border-end-start-radius`,
`border-end-end-radius`), and logical overflow (`overflow-inline`, `overflow-block`)
map directly to `width`/`height`/`min-*`/`max-*`, physical `border-*-radius`, and
`overflow-x`/`overflow-y` under the horizontal left-to-right writing mode (`writing-mode:horizontal-tb`, `direction:ltr`).
All limits, table-cell restrictions and prohibited elements remain those of
the equivalent physical side. `inherit` reads the appropriate computed
parent side; neither margins nor padding become implicitly inherited.

The box widths, painted PDF backgrounds/borders, text starting X positions
and pagination all use the existing longhand layout. Unsupported values
(negative lengths, mixed wide keywords, three-plus terms, `calc()`,
vertical `auto`/`%` margins or impossible geometry) fail with
`FPDF1201/1202/1205/1302` as appropriate and preserve any existing
output. This feature does **not** implement vertical
writing, logical properties beyond the eight scoped side longhands, general
`gap`, Flex/Grid or Paged Media. Vertical margins collapse as in
[block margin collapsing](#current-source-block-margin-collapsing-and-list-and-table-margins).

[Logical 36-entry report](../examples/report-logical-spacing.html) and
[separately specified physical-longhand oracle](../examples/report-logical-spacing-oracle.html)
exercise equivalent actual PDF bytes; `LogicalReportSpacingTests.cs`
covers full conversion, geometry, cascade, computed lengths, CLI parity,
fragmentation, invalid input and output recovery. Existing SDK/native CI
remains the authoritative platform gate for the exact source commit.

### Individual LTR logical margin/padding sides (eight names)

Current source additionally renders all eight **one-value** logical side
longhands: `margin-inline-start/end`, `margin-block-start/end`,
`padding-inline-start/end`, and `padding-block-start/end`. The parser lowers
**each** to exactly one existing physical side in LTR horizontal writing:
left/right for inline-start/end and top/bottom for block-start/end. They may
appear in embedded stylesheets or inline CSS alongside physical longhands and
one/two-value logical shorthands. Normal property-by-property specificity,
source order, `!important` and `inherit/initial/unset` apply; no shorthand
silently overwrites an unrelated side. A single emitted declaration consumes
one `MaxCssDeclarations` slot. All other supported element/value restrictions
are **exactly** those of the equivalent physical side, including the bounded
font-relative `rem/em` and percentage geometry.

Numeric exact-zero spellings (`-0`, `0.0`, `0e999`) normalize to zero.
Unitless nonzero or underflowing numeric forms, negative physical lengths,
multiple values, `calc()`, unsupported elements, vertical `auto/%` margins,
RTL and vertical writing reject with the existing `FPDF1201/1202/1205` or
unfit geometry `FPDF1302`, preserving any previous destination bytes. The
existing physical length parser also rejects nonzero unit values that would
round to zero in a floating-point conversion, rather than accepting them as
accidental zero box lengths. No new CSS layout model, browser
logical properties or private software candidate is introduced.

The [40-reference source report](../examples/report-logical-longhands.html)
and independently written [physical longhand oracle](../examples/report-logical-longhands-oracle.html)
are compared as **real multipage PDF bytes** by Linux Native AOT, with
qpdf, searchable text markers and protected invalid-target recovery;
`LogicalReportLonghandTests.cs` also asserts actual run X, painted boxes,
per-side cascade, root/element fonts, page continuation, CLI parity and
strict declaration budgets. Exact-head CI and truly independent code review
remain separate merge gates; this is source, not a public binary release.

## Current-source HTML horizontal report rules

A void `<hr>` or `<hr />` in any block context (ordinary flow, a report
panel, a list item, a `dd`, a table cell) produces a **visible PDF
separator**: a 1px border on all four sides in Chrome's
inset shades (1.5pt tall in all) over the containing content width, with .5em outside margins
above and below and, as in Chrome's user-agent sheet, `auto` inline margins,
so a rule with a `width` is centred. Its box is really painted and affects following text
positioning. The rule creates no text runs, new font resource or remote load.
An `hr` start tag closes an open `p`, as the HTML parser does.

A controlled rule accepts the existing scoped box `width`, `min-width`,
`max-width`, `box-sizing`, `padding`, `background` and solid
`border` properties, `color` and four-sided `margin` with nonnegative
`pt/px/mm/cm/in/rem/em` top/bottom and nonnegative horizontal
`pt/px/mm/cm/in/%/rem/em` or `auto`. Only `font-size` is accepted
from typography, as a scale for rule-local `em` values. The existing
selector/inline cascade, importance and `inherit/initial/unset` apply.
The rule's actual height is its `height` or `min-height` (its content box;
the box is empty, as Chrome's `overflow:hidden` rule is) plus vertical
padding and effective top/bottom solid border widths. `border-top:none`
removes the top edge of the default ink and `border:0` all of it; without a
height no synthetic content height is added. `display:none` and the `hidden`
attribute remove the rule; `display:block` changes nothing.

A separator moves as one box to a fresh page if it cannot fit after prior
report content. A rule too tall for a fresh page fails `FPDF1302`
without altering any existing target PDF. Its painting is charged against
display command limits and preserves containing panel fragments.

`hr` is rejected inside headings, `pre`, a `p` of a flat table cell and a
`caption` (it would split that box; `FPDF1101`); inside an inline element it
splits the element ([blocks inside inline elements](#blocks-inside-inline-elements)).
Explicit `</hr>` closing tags are rejected too; unrecognised
attributes fail `FPDF1103`. A marked list item whose only content is a rule
fails `FPDF1201` (Chrome sets the marker beside the rule). Text-only
declarations such as `text-align`, `font-weight` or `line-height` reject with
`FPDF1201`, as does `max-height`. Negative/percentage vertical margins,
unsupported functions and `border-radius` fail
`FPDF1201/1202`. This does not implement pseudo-elements, complex rules or
general CSS conformance.

The [44-entry report](../examples/report-horizontal-rules.html) and
[independent painted-div oracle](../examples/report-horizontal-rules-oracle.html)
are compared via native CLI PDF bytes, qpdf, extracted text, pagination and
protected-output failure in `scripts/verify_stylesheets.py`.
`HorizontalRuleTests.cs` covers managed PDF equality, exact geometry,
selector precedence, computed lengths, page edges and budgets. New source,
CI and review evidence do not relabel old private candidates or provide
human page approval.

## break-inside: avoid

`break-inside:avoid` and the legacy `page-break-inside:avoid` keep a block
box on one page the way Chrome prints it. They apply to panels (`div`,
`section`, `article`, `header`, `footer`, `main`, `nav`, `aside`, `hgroup`,
`search`, `blockquote`, `figure`, `figcaption`, `address`, `dl`, `dt`, `dd`),
paragraphs (`p`, `pre`), headings, lists (`ul`, `ol`, `menu`), list items and
`table`, with any block content inside: paragraphs, headings, lists, tables,
nested panels, images, flex and grid rows, and boxes with padding, borders, a
background, a `min-height` or their own margins. `auto` is the default; the
aliases share one cascade slot, and `inherit`, `initial`, `unset` and
`!important` behave as for any box property.

```html
<div style="break-inside:avoid">
  <h3>Findings</h3>
  <table>...</table>
</div>
```

The rules, each checked against Chrome (headless, `--print-to-pdf`) on
synthetic pages:

- A box that is not the first thing on its page and does not fit the rest of
  it moves whole to the next page. The box is laid out where it stands; when
  the first break inside it is one the browser may avoid (a line, a block or a
  table row that does not fit, the bottom padding or border, a flex or grid
  row that cannot be split), the layout is rolled back and the box starts the
  next page. The margin above it is truncated at that unforced break and its
  closing margin is kept, like any block at a page break.
- A box that fits stays: no page is added and the page is byte-identical to
  the page without the declaration. A box that fits exactly stays.
- A box taller than a page still moves to the next page when it does not start
  one, and then breaks normally there (lines honour orphans and widows, tables
  repeat their header). Avoid is ignored only for the part that cannot fit.
- A box that already starts its page never moves, so no empty page appears.
- A forced break (`break-before`/`break-after` on the box or on a child)
  is honoured where it falls. Only the first break inside the box decides: when
  it is forced the box stays, when it is an unforced break the box moves; a
  later unforced break after a forced one is an ordinary break.
- Nested boxes each decide for themselves; an outer box that moves takes its
  inner boxes along, and an inner box that does not fit its own page moves
  alone inside a plain parent.
- A table with `break-inside:avoid` moves whole (caption, header and rows),
  and when taller than a page continues with its repeated header. A kept row
  keeps the behaviour in [Table rows](#table-rows).

A flex or grid container with `break-inside:avoid` moves whole like a panel
(Chrome C15 pack `break-inside-flex`, `break-inside-grid`). On a `td` or `th` it
keeps the whole row, exactly like the same declaration on the `tr` (Chrome moves
the row: `break-inside-td`). `avoid-page` is `avoid` on paged media;
`avoid-column` keeps nothing, because a report never has a multi-column
container (`break-inside-avoid-page`, `break-inside-avoid-column`). On an `img`
or an inline `svg` it changes nothing: an image is never split between pages
(print resets write `img { page-break-inside: avoid }`).

**Not supported:** `break-inside:avoid` on inline elements, `tbody`, `tfoot`
and anywhere inside a table cell, which break by cell lines (`FPDF1201`);
`avoid-region` and other values (`FPDF1202`; Chrome rejects `avoid-region`). A kept box that cannot be placed even on a fresh
page (a fixed `height` taller than the page, a row taller than the page that
FactsPDF keeps whole) fails `FPDF1302`. A `break-after:avoid` heading before a
kept box does not travel with it (Chrome moves the heading too); put the
heading inside the box. Failures leave the existing output unchanged.
Tests: `tests/FactsPDF.Tests/BreakInsideAvoidTests.cs`; the printable
[kept-card template](../examples/report-keep-together.html) and its
[forced-page control](../examples/report-keep-together-oracle.html) still render
as before.

### Table rows

`tr` and `thead` also accept `break-inside:auto|avoid` and the legacy
`page-break-inside`, as report stylesheets write
`.report-table tr{break-inside:avoid;page-break-inside:avoid}`. A table row
that fits a fresh page fragment with the repeated header already moves whole,
and the header never splits, so the page renders byte-identical to the page
without the declaration. A kept row that FactsPDF must split (taller than a
fresh fragment with its header, or a first body row split only to carry the
table's top padding/border or its container's leading decoration) breaks before
itself as Chrome does, or before the whole table when it is the first body row,
and then continues from the fresh page at line boundaries; where it already
starts where a fresh page would put it, it splits like the row without the
declaration. A kept last row split only to carry the table's bottom
padding/border fails `FPDF1302` at the row, because Chrome keeps it whole and
paints that decoration past the page bottom. Rows without the declaration keep
splitting as described in [tables](tables.md#long-descriptions-across-pages).
A `td` or `th` with `break-inside:avoid` keeps its row the same way. `tbody`,
`tfoot` and `table` still fail `FPDF1201`; values other than `auto`, `avoid`,
`avoid-page` (= `avoid`) and `avoid-column` (keeps nothing) fail `FPDF1202`
(`TableRowBreakInsideTests.cs`, `PagedMediaBreakTests.cs`).

## Floats and clear

`float` (`none`, `left`, `right`, and `inline-start` and `inline-end`, which are left and right) is
laid out on report panels (`div`, `section`, ...), paragraphs and headings, where nothing flows
beside the float. This is how grid frameworks build rows of columns (Bootstrap 3: a `.row` with a
clearfix and floated `.col-*` boxes) and how hand-written templates put two blocks side by side.

- A run of floated sibling boxes is placed by the rules of CSS 2 section 9.5.1, as Chrome places
  it: each float goes as high as the earlier ones allow and then as far to its side as it can; one
  that does not fit beside the floats at that height moves down to where it does, which can be
  beside a taller float. Left and right floats share a row. Only the top edge of a float is tested.
- A float with a `width` has that width (percentages of its containing block, `box-sizing`,
  `min-width` and `max-width` apply). Without one it shrinks to fit its content. Its `auto`
  horizontal margins are zero, and its margins never collapse with any other margin.
- Chrome lays out in units of 1/64 px and rounds widths down, so twelve columns of `8.33333333%`
  or six of `16.66666667%` fit one row; the same tolerance is applied here.
- Floats side by side that do not fit the rest of the page together are placed one by one, as in Chrome: one
  that fits stays, one that does not (its lines cannot be split there) moves to the next page, and none starts
  above an earlier one. On each page the floats that are there go to their side afresh, so a float moved
  alone, or the rest of a float split between pages, starts at the edge, not beside a float that ended on the
  page before. A float with a `height` is not split.
- What follows the run must stand below it. Either the next box clears the floats (`clear` on
  their side or `both`): an empty box, the blank box of a clearfix, a table, or a box whose top no
  margin reaches (no top margin of its own, and padding, a border or no content). An empty box
  with a clearfix of its own (`<div class="clearfix"></div>`) counts too: its `::after` table
  clears, so the box ends below the floats. A table (or `display: table` box) with a width of
  `100%` and no top margin stands below the floats without `clear`, as it fits beside none; a box sized
  from its content (a float, a `display: table` box, a table cell) is then as wide as the floats and that
  table side by side, as in Chrome. Or the run ends
  its parent and the parent is as tall as its floats: a box with `overflow` other than `visible`
  or `clip`, a float, an inline-block, a flex or grid item, a table cell, or `body`.
- Floats that end a box which does not contain them reach below it, down to the end of the box
  around it that does. The box itself ends as if those floats were not there, with its padding,
  border, background, minimum height and margins, and the box that contains the floats ends below
  both. That is accepted, through any number of such boxes, while nothing follows them before
  that end. A box with a `height` or `max-height`, a list, a `fieldset`, a box with a top or bottom
  margin that holds nothing but the floats (the margin collapses through it, and Chrome places the
  floats below it), or floats that do not fit the rest of the page there fail with `FPDF1201` or
  `FPDF1302`.
  Several such boxes in a row that hold nothing but floats, and are as wide as the box around them,
  have no height, so their floats are placed one after another as the floats of one box are (a
  later one can stand beside a taller earlier one); sized from its content, the row is as wide as
  the widest of those boxes. Anything else fails `FPDF1201`.
- A clearfix is read as what it is: `display: table` on `::before` and `::after` with blank
  `content` (`""` or spaces) makes a box without height that no margin collapses through, so the
  margins of the first and last child stay inside the parent, as in Chrome. With `clear` the
  `::after` box also stands below the floats. The box takes no margins, padding, borders,
  background, height or float, and any other `display: table` pseudo-element fails `FPDF1201`.
- A row of floats that all start at one height is split between pages like a flex line. Floats
  that wrap beside a taller float are kept together.
- `float` does nothing on a flex or grid item, as in CSS.
- `clear` without floats before it changes nothing. `clear` on a float that follows other floats of
  that side in the same run would move it below them and fails `FPDF1201`.

These fail `FPDF1201`, since each would be laid out differently from Chrome: text or a box that
does not clear flowing beside a float; a float after text of the same box (it would stand on that
line); floats that end a box which neither contains nor clears them; a clearing box with a top
margin, or one whose first child's margin collapses through its top (with clearance that margin
shares the room of the floats); a float directly in a table cell or on an inline-block; and
`float` on inline elements, images, form controls, tables and their parts, lists, list items,
`body`, `html` and pseudo-elements. A `br` with a `clear` attribute after floats is text beside
them and fails the same way.

## Relative positioning

`position:relative` follows CSS 2.1 sections 9.3 and 9.4.3 and CSS Positioned Layout 3 as Chrome
prints them, on paragraphs (`p`, `pre`, `h1`-`h6`), report panels (`div`, `section`, `article`,
`header`, `footer`, `main`, `nav`, `aside`, `hgroup`, `search`, `blockquote`, `figure`,
`figcaption`, `address`, `dl`, `dt`, `dd`) outside lists and tables, and `body`:

- The box is laid out in the normal flow, then its text, list markers, images, backgrounds,
  borders, outlines and clip regions (with everything its descendants paint) move by the offset.
  Nothing around it moves: the next box starts where it would without the offset.
- `top`, `right`, `bottom`, `left` take `auto`, a signed length (`px`, `pt`, `pc`, `in`, `cm`,
  `mm`, `q`, `em`, `rem`, `ex`, `ch`, `lh`, `rlh`, `calc()`, `var()`) or, for `left` and
  `right`, a percentage of the containing block's content width. `inset` takes one to four sides
  (top, right, bottom, left, as for `margin`); `inset-block`/`inset-inline` one or two and their
  `-start`/`-end` longhands map to top/bottom and left/right. Left wins over right and top over
  bottom; one side alone moves the box by its opposite; `auto` on both sides is zero.
- `z-index` takes `auto` or an integer. Positioned boxes paint above the in-flow content of their
  stacking context, ordered by `z-index` and tree order; a FactsPDF page paints one layer in a
  fixed order (backgrounds and borders in tree order, list markers, images, then text). A
  positioned box is therefore accepted where its ink overlaps nothing, or only content it
  already paints above (an earlier box's background, a later box's background under its text);
  any other overlap, and any overlap of a box with a negative `z-index` (or inside one), fails
  `FPDF1201` instead of printing a different stacking. Glyph ink is taken from 0.8em above to
  0.25em below the baseline.
- On a static box (any element not listed above, or a listed one without `position:relative`)
  the offsets and `z-index` change nothing, as in Chrome: the PDF is byte-identical to the page
  without them. A flex or grid item's negative `z-index` would paint it below its container and
  fails `FPDF1201`.
- A flex or grid item, and a box inside one, accepts `position:relative` with `z-index: auto` or a
  non-negative integer while every offset is zero or `auto` (the columns and alerts of Bootstrap):
  the box stays where it is, and the PDF is byte-identical to the page without the declaration. The
  overlap rule above is checked against the rest of the same item only. Content of another item
  that overflows onto the box is not checked: Chrome would paint the positioned box above it. A
  nonzero offset or a negative `z-index` there fails `FPDF1201`. `html` accepts `position:relative`, any `z-index` and zero or `auto` offsets
  (the root element is the root stacking context); a nonzero offset there fails `FPDF1201`.
- `clear` and the `br` element's `clear` attribute are described under
  [Floats and clear](#floats-and-clear).
- Tagged PDF keeps a positioned box in document order in the structure tree.

Still failing: `position:sticky` (`FPDF1202`); `position:relative` on
inline text, list items, tables and table parts, images and pseudo-elements; a nonzero offset or
a negative `z-index` on or inside a flex or grid item; a percentage `top` or `bottom` (it refers to the containing block's height); a
nonzero offset on a box that spans pages (Chrome offsets each page fragment); an offset that moves
the box's ink out of the page area; and the paint-order overlaps above (all `FPDF1201`). Pinned by
`RelativePositioningTests`.

## Absolute and fixed positioning

`position:absolute` and `position:fixed` take a block, a paragraph or heading, a list, a table, an image, an inline
element (`span`, `a`, `b`, which becomes a block box; only one with content, written in a block before or after its
text lines, not within one) or the `::before` or `::after` box of a report panel out of the
flow and place it as Chrome does:

- The containing block is the padding box of the nearest ancestor with `position:relative` or `absolute`, or a
  transform. Without one it is the page area of the first page, cut down to whole CSS pixels; a `fixed` box is printed
  on every page. Where that ancestor is a grid and the box has a `grid-row`, `grid-column` or `grid-area`, Chrome
  uses the grid area instead, which fails with `FPDF1202`.
- `top` or `bottom` is required, except on a box without `left` and `right` that nothing precedes in its containing
  block, which starts at the top left of that block's content box as the flow would put it. Offsets and percentages, `inset`, `width`, `height` and their limits, opposite offsets
  that stretch the box, auto margins that share the free space, and shrink-to-fit widths follow CSS 2.1 sections 10.3.7
  and 10.6.4. Without `left` and `right` the box starts where the flow would put it. Vertical auto margins need
  `Strict = false`, as on every block.
- Boxes are painted over the flow by `z-index` and then in document order. `overflow` on the containing block or
  outside it clips them; on a box between the two it does not. The box's own `opacity` and `transform` apply to it.
- The containing block may be, or lie in, a flex or grid item, a float or another absolutely positioned box: the box is
  placed where that part lands on the page, and `overflow` boxes inside the part clip it too.
- The PDF of a document with such boxes is untagged.

An absolutely positioned `img` is a block box of its own size; a percentage width refers to the containing block, and
a percentage height, or opposite offsets without a size between them, fail `FPDF1202`. A generated box takes `content`
text or `""`, its own `opacity` and `transform`, and is painted after its element's start (`::before`) or after
everything in the element (`::after`); `position:relative`, and `opacity` or a transform on one that stays in the flow,
fail `FPDF1201`.

Text beyond the page area is kept, where Chrome cuts it off. Failing with `FPDF1201`, `FPDF1202` or `FPDF1302`: a box
without `top` and `bottom` that something precedes in its containing block or that sets `left` or `right`; an inline element whose `display` is
`inline-block`, `inline-flex` or `inline-grid`; a generated box of an inline element or with a `display` other than
`block`; a negative `z-index`; a box on or inside inline text, a table, an inline-block or columns; a
containing block that is empty or spans pages, or lies in a row of items or floats split between pages; a translucent
box between the two; a box inside a translucent or transformed absolutely positioned one, or inside one that holds a
later positioned, translucent or transformed element; right-to-left content; a box past the bottom edge of the page area, a fixed box or a shadow or text past the right edge (an absolute box whose own edge passes the right edge shrinks the page as any wide block does), where Chrome would shrink the page
or add one; and a box that a later positioned, translucent or transformed element covers. Pinned by
`AbsolutePositionTests`.

## Orphans and widows

`orphans` and `widows` (CSS Fragmentation 3) are accepted with the CSS
inherited cascade, `!important` and `inherit`/`initial`/`unset`, as in
`p, h2, h3 { orphans: 3; widows: 3; }`. They act on the line boxes of every
paragraph FactsPDF paginates: `p`, `pre`, `h1`–`h6`, anonymous text in report
panels, list items (the marker moves with the first line) and paragraphs in
table cells of rows that split across pages. A value is a positive CSS
`<integer>` (`3`, `+3`, `03`); values above 32767 compute to 32767, as Chrome
stores them. `0`, negative numbers, `3.0`, `3e0`, lengths, keywords other than
the CSS-wide ones and `calc()` fail `FPDF1202`.

**Every paragraph uses the CSS initial value `orphans:2;widows:2`**, as Chrome
does. Earlier versions broke a paragraph wherever the page ended, keeping a
single line at the bottom of a page or at the top of the next; such pages now
move that line as Chrome prints them (`orphans:1;widows:1` restores the old
breaks).

Placement matches Chrome, verified by printing synthetic pages in Chrome:

- A paragraph that cannot leave at least `orphans` lines on the current page
  moves whole to the next page, with its panel's leading padding and border,
  when the page already holds content. At the top of a page, or when the move
  would separate it from a `break-after:avoid` heading, it breaks where the
  page runs out instead.
- Otherwise the break moves earlier so that at least `widows` lines start the
  next page, but never before `orphans` lines: when a paragraph has fewer lines
  than both need, orphans are kept and widows are not.
- The same rules apply on every page of a paragraph longer than a page; each
  continued page counts its own lines. A paragraph's painted box ends at the
  page bottom when its text breaks early, as in Chrome.
- A `break-after:avoid` heading group moves to the next page exactly when the
  paragraph after it cannot leave its orphans after the headings, even when
  the group is taller than a page; otherwise the paragraph breaks inside and the
  heading stays ([heading pagination](heading-pagination.md)).
- A `break-inside:avoid` box moves whole when its first break would be an
  unforced one, so a paragraph that cannot leave its orphans there moves with
  it; inside the box, once placed, paragraphs apply orphans and widows as
  usual. Forced `break-before`/`break-after` come first.
- In a fixed-column table row that splits across pages, each cell continues
  independently and each cell paragraph keeps its orphans and widows: a later
  paragraph of a cell that cannot keep its orphans moves to the next page within
  its cell, and a paragraph that starts a cell's fragment and cannot keep them
  makes the whole row break before itself when content precedes it on the page.
  Rows that fit a fresh page still move whole (an existing difference from
  Chrome, which also splits those; see [tables](tables.md)). The table itself
  is split between rows when it does not fit the rest of its page.
- Inline text, `br`, `img`, `hr` and `col` hold no line box of their own and no
  block can nest in them, so the declaration is validated and dropped there.

Tests: `OrphansWidowsTests.cs` (Chrome's printed page splits for paragraphs,
lists, headings and table cells, byte equality, `FPDF1202`).

## Current-source print section page boundaries

For controlled LTR reports, standalone `div`, `section`, `article` and
`blockquote` outside lists/tables accept `break-before:page|auto` and
`break-after:page|auto`. Page boundaries occur at the **real panel box
boundary**, before its first background/padding/text or after its last
fragment; an opening forced break does not manufacture an empty first page.
Nested painted panels continue across the correct PDF page slices.

Existing explicit `p/pre/h1–h6` breaks remain. The legacy
`page-break-before` and `page-break-after` **names** additionally accept
`always` as the exact synonym of `page`, or `auto`; for the already
supported heading-only `break-after:avoid`, legacy
`page-break-after:avoid` is the same bounded heading hint.
Normal CSS cascade, source order, `!important`, individual
`inherit`/`initial`/`unset` and non-inheritance apply. A modern and
legacy declaration compete for the same physical break slot.

```css
.inspection { page-break-before: always; break-after: page; }
.signoff { break-before: auto; }
```

See [Break values, lists, rows and avoid](#break-values-lists-rows-and-avoid) for the page-side
values, list and row breaks and `avoid`. `break-inside:avoid` is defined in [its own section](#break-inside-avoid). Unsupported values and
applicability reject with `FPDF1201/1202` before replacing a customer's
PDF. Source `67566764419232585632d8ea6f2106aeeeff2f70` adds
`SectionPageBreakTests.cs`, the
[facilities report](../examples/report-section-page-breaks.html),
[independent modern syntax oracle](../examples/report-section-page-breaks-oracle.html)
and a native qpdf/Poppler PDF geometry/page/text/failure witness.
Real source implementation and a test route are not a new installable
candidate, legal rights or human PDF approval. Check exact-head CI and
independent review separately.

## Break values, lists, rows and avoid

Measured on the Chrome 158 C15 reference pack (headless `--print-to-pdf`):

- **Page sides.** `left`, `right`, `recto` and `verso` (and the legacy
  `page-break-before/after:left|right`) break exactly like `page`: Chrome 158
  inserts no blank page to reach a page side (`break-right` prints two pages,
  not three) and a side break on the first box breaks nothing. They only decide
  which `@page :left`/`:right` rules apply, which follow the page number anyway.
- **Column values.** `column` and `avoid-column` act only inside a multi-column
  container, which a report never has, so they break and avoid nothing
  (`break-column` prints one page). Chrome rejects `region`, `avoid-region`,
  `all` and `always` on `break-before`/`break-after`; they fail `FPDF1202`
  (`always` stays the legacy `page-break-*` synonym of `page`).
- **Lists and rows.** `ul`, `ol`, `menu`, `li` and panels inside lists take
  `break-before`/`break-after:page`; a list item starts the next page with its
  marker. A `tr` takes them between rows: the fragment ends there and the next
  page repeats the header; on the first body row the break is before the table
  and on the last row after it (CSS Fragmentation 3 propagates a box's first and
  last breaks to its parent's edges). A forced break on a `td` or `th` is its
  row's, whichever cell of the row carries it, as in Chrome.
- **avoid.** Between the rows of a table, `break-before:avoid` and
  `break-after:avoid` on a `tr` or on one of its cells move a page break that
  would fall there to the last earlier row boundary of the page that nothing
  avoids; when the page has none, the break is taken, as in Chrome.
  `break-before:avoid`, `break-after:avoid` and `avoid-page` also work on
  paragraphs, headings, panels, lists and list items outside tables. The
  boundary includes the breaks of every box closing before it and every box
  opening after it, so a last child's `break-after:avoid` reaches its parent's
  end and a first child's `break-before:avoid` its parent's start. When the page
  would break exactly there, FactsPDF breaks before the unit that precedes the
  boundary instead, as Chrome takes the last earlier break that violates
  nothing: a single-line block or a short paragraph moves to the next page with
  what follows (`avoid-after-single`), only the last paragraph of a panel moves
  (`avoid-after-panel`), and a chain of avoids moves together (`avoid-chain`).
  A unit already at the top of its page stays, and the avoided break is taken
  (`avoid-no-earlier`). A forced break wins over an avoid. When the unit before
  the boundary would itself be broken by Chrome (a paragraph of `orphans` +
  `widows` lines or more, a table, a flex or grid row, or content already split
  across pages) the conversion fails `FPDF1302`. Headings with
  `break-after:avoid` followed by a paragraph in the same container keep their
  [bounded heading keep](heading-pagination.md); avoid on a `tr` fails
  `FPDF1202`, and breaks on a paragraph in a table cell fail `FPDF1201`.

Tests: `PagedMediaBreakTests.cs`.

FactsPDF now accepts embedded CSS stylesheets in addition to inline styles. This is a bounded, strict implementation for controlled document templates, not full browser CSS. It does not add a new markup language or a browser dependency. The previous font, Unicode and optional subsetting paths are reused.

## Example

```html
<html>
<head>
<style>
  body { font-size: 12pt; line-height: 1.5; color: #222; }
  h1, h2 { color: #1d4568; }
  .report > p.lead { font-size: 16pt; }
  .report .accent { color: #008000; }
  #summary { color: #1d4568 !important; }
  p.next { break-before: page; }
</style>
</head>
<body>
  <section class="report">
    <h1>Report</h1>
    <p class="lead">Hello, world.</p>
    <p id="summary">A paragraph with <span class="accent">shared styling</span>.</p>
    <p class="next">A new page.</p>
  </section>
</body>
</html>
```

No new command-line flag is required to enable stylesheets. With the .NET 10 SDK and your own trusted, appropriately licensed static TrueType fonts:

```sh
dotnet run --project src/FactsPDF.Cli -c Release -- examples/stylesheet-document.html stylesheet.pdf --font fonts/Latin.ttf --font fonts/Chinese.ttf --subset-fonts
```

Font paths are examples, not shipped files. The fontless ASCII mode still works. Library callers use the same `Pdf.Write()` writer, for example `writer.ToBytes(html)`.

## Sources and selectors

| Area | Supported |
| --- | --- |
| Stylesheet source | Embedded `style` at head, document, supported container, paragraph or inline level (not a direct list child or in a table) |
| Type and media | type absent/empty/text/css (any other `type`, ASCII case-insensitively, is not a stylesheet: the whole element is ignored in both modes, as Chrome 158 ignores `text/less`, `text/css; charset=utf-8` and ` text/css`); media evaluated as a [print media query list](#media-queries-supports-and-container) (a style whose media does not match is not applied) |
| External stylesheets | `link rel=stylesheet` and `@import` with caller-supplied text ([contract](#external-stylesheets-and-import)) |
| Simple selectors | `p`, `*`, `.note`, `#summary` |
| Compound selectors | `p.note.active#summary`, `*.note` |
| Selector lists | `h1, h2, p.note` |
| Descendants | `.report p`, `.report .accent` |
| Direct children | `.report > p`, mixed child/descendant chains |
| Root pseudo-class | `:root`, `:root p`, `:root > body`, `html:root` |
| Structural pseudo-classes | `tr:nth-of-type(even)`, `li:first-child`, `p:last-of-type`, `.divider:empty` ([contract](#structural-pseudo-classes-and-not)) |
| Logical | `:is()`, `:where()` (forgiving lists), `:not()` with selector lists and complex arguments, `:has()` with relative selectors ([contract](#selectors-level-4)) |
| Print-state pseudo-classes | `:lang()`, `:dir()`, `:link`, `:read-only`, `:read-write`, and `:hover`, `:focus`, `:visited`, `:target` and the other states that never match when printed |
| Namespaces | `@namespace`, `ns|E`, `*|E`, `|E`, `[ns|attr]` as Chrome treats them in HTML documents |
| Pseudo-elements | `.note::before`, `.divider::after`, legacy `:before`/`:after` with string `content` |
| Inline declarations | Existing `style="..."` attributes with the same supported values |

HTML tag selectors are ASCII case-insensitive; class/ID values are case-sensitive. Class attributes are split on HTML whitespace after attribute entity decoding. Escaped and non-ASCII identifiers are supported ([Selectors Level 4](#selectors-level-4)). A synthetic document root is not an element and cannot match `*`. The existing partial HTML tree-construction rules still apply; no browser DOM conformance is claimed.

Style elements and style attributes inside a `<template>` are inert and never compiled, because the template and its contents are dropped (`TemplateElementTests.cs`); so are style markup and CSS text inside `<script>` data, which is skipped (`ScriptElementTests.cs`). All other style elements are compiled before content styling, so later styles can affect earlier content. Style contents use HTML RAWTEXT: entities are not decoded and fake markup inside CSS comments is not parsed as elements. The actual HTML `</style>` delimiter still ends the element even inside a CSS quote/comment. CSS comments separate lexical tokens without becoming descendant-combinator whitespace or concatenating identifiers.

Nothing is fetched: `link` stylesheets and `@import` apply only caller-supplied text ([external stylesheets](#external-stylesheets-and-import)). The at-rules implemented are `@media` and `@supports` ([media queries](#media-queries-supports-and-container)), `@page` (see [CSS `@page`](#css-page-paper-margins-and-margin-boxes)), `@layer`, `@import` and `@keyframes` (validated and dropped). `@layer` is supported ([cascade layers](#cascade-layers)), as are the sibling combinators ([below](#sibling-combinators)) and [nesting](#css-nesting). Pseudo-classes other than `:root`, the structural ones and `:not()`, pseudo-elements other than `::before`/`::after` ([generated content](#current-source-before-and-after-generated-content)), escapes and other selector functions remain unsupported. Custom properties and `var()` are supported as described in [custom properties](#custom-properties-and-var).

`:root` matches the document's root element, which in HTML is the `html` element: it renders exactly like the same rule written on `html`, except that it has pseudo-class specificity (0,1,0), so `:root{color:navy}` beats a later `html{color:maroon}` (0,0,1) and ties with a class on `html`, where source order decides. The pseudo-class name is ASCII case-insensitive and composes with type, class, ID, attribute, descendant and child selectors (`:root .note`, `html:root`). A page without an `html` tag has the implied `html` element as its root, so `:root` matches it there too, exactly like `html{}` (see [implied html, head and body](#implied-html-head-and-body)). `:root` composes with the structural pseudo-classes and `:not()` (`:root:first-child`, `:not(:root)`); `:lang()` with a primary language subtag matches as described under [HTML tree construction](#html-tree-construction); other pseudo-classes and pseudo-elements (`:hover`, `::before`) still fail with `FPDF1203` (`RootPseudoClassTests.cs`). Style blocks within a paragraph/span/title are rejected rather than silently reparented.

### Structural pseudo-classes and :not()

`:first-child`, `:last-child`, `:only-child`, `:first-of-type`, `:last-of-type`,
`:only-of-type`, `:nth-child()`, `:nth-last-child()`, `:nth-of-type()`,
`:nth-last-of-type()`, `:empty` and `:not()` match as Chrome matches them
(`StructuralPseudoClassTests.cs`), so report stylesheets can write zebra rows
(`.table tbody tr:nth-of-type(even) td`) and first/last row rules.

- Names are ASCII case-insensitive and count as one class in specificity.
  `:not()` takes the specificity of its most specific argument, so
  `p:not(.a, #b)` is (1,0,1).
- The nth arguments use the CSS Syntax An+B grammar: `odd`, `even`, `B`, `An`
  and `An+B`, with its sign and whitespace rules (`2n + 1` and `-n+3` are valid,
  `- n+3`, `+ n` and `2n+ +1` fail). Values beyond ±1,000,000,000 fail: Chrome
  stops matching some valid selectors near the 32-bit limits. The `of S` form
  is described under [Selectors Level 4](#selectors-level-4).
- Every element counts as a sibling, as in the browser's DOM: `style`, `br`,
  `hr`, `col`, and `script` and `template` elements that are dropped before
  rendering. Implied `p` and `li` end tags close siblings as the HTML parser
  does, and the [document structure](#implied-html-head-and-body) is the one
  the HTML parser builds.
- `:empty` matches an element with no child element and no text. As in Chrome,
  whitespace-only text is content and a comment is not; the line feed the HTML
  parser drops after `<pre>` does not count.
- `:not()` takes a list of compound selectors (`:not(.a, p.b:first-child)`,
  `:not(:root)`, nested `:not()` up to 32 levels and 32 arguments, `FPDF1205`
  beyond). Complex arguments work as described under Selectors Level 4.

Matching is charged to `MaxCssMatchOperations` (`FPDF1205`); positions are
computed in one pass over the reader's own tokens with the reader's own implied
end tags, only when a stylesheet uses a structural pseudo-class. Invalid An+B,
and empty `:not()` arguments fail `FPDF1203`. A matched rule still fails like any other when its declaration is
unsupported on the element: `tr:nth-of-type(even){background-color:#f7f7f7}`
fails `FPDF1201` and `.divider:not(:empty){gap:1rem}` `FPDF1202`, as without
the pseudo-class.

### Selectors Level 4

Selectors are parsed from CSS Syntax components (`CssSelectorParser`) as Chrome 158 parses them; the accepted and rejected forms below were checked against Chrome (`SelectorMatchingTests.cs`: about 800 `querySelectorAll` and stylesheet results; `scripts/css_syntax_browser_differential.py`: 898 CSSOM cases).

- `:is()` and `:where()` take a forgiving list: an empty entry or one Chrome cannot parse is dropped and the rest still counts (`:is(:foo, p)` is `:is(p)`, `:is()` matches nothing). `:where()` has specificity 0; `:is()`, `:not()` and `:has()` take that of their most specific argument.
- `:not()` takes selector lists with combinators (`:not(div > p, .a + .b)`) and is not forgiving. `:has()` takes relative selectors (`> p`, `+ h2`, `~ .x`, `p b`); `:has()` inside `:has()` is invalid. Matching walks the document tree from the right, tries each (compound, element) pair once, caches `:has()` answers per element and charges every step to `MaxCssMatchOperations` (`FPDF1205`).
- `:nth-child(An+B of S)` and `:nth-last-child(An+B of S)` count the siblings that match the selector list `S` (the keyword is lower-case `of`, as in Chrome); `:nth-of-type()` has no `of` form.
- `:lang(range)` takes one identifier (Chrome 158 accepts no list, string or wildcard) and matches the nearest `lang` attribute by prefix up to a hyphen, ASCII case-insensitively; an empty `lang` means no language. `:dir(ltr)` and `:dir(rtl)` match by the nearest `dir` attribute (`ltr` without one), never by the CSS `direction`. `:link` and `:any-link` match `a` and `area` with `href` (and svg `a` with `href` or `xlink:href`); `:read-write` matches `contenteditable` elements and what they contain, `:read-only` the other HTML elements.
- A printed page has no user action, focus, visited link, URL fragment, fullscreen, popover, media playback or form interaction, so `:hover`, `:active`, `:focus`, `:focus-visible`, `:focus-within`, `:visited`, `:target`, `:fullscreen`, `:modal`, `:popover-open`, `:user-valid`, `:user-invalid`, `:autofill`, `:host`, `:host()`, `:state()`, and the media states never match, and `:not(:hover)` matches everything. `:open` matches a `details` element with an `open` attribute. The form states follow the markup (see `CssElementState`): `:checked` (a checkbox or radio button with `checked`, an option with `selected`), `:enabled` and `:disabled` (input, button, select, textarea, fieldset, option and optgroup; disabled by the element's own `disabled`, an ancestor `fieldset disabled` or, for an option, its optgroup's), `:read-write` (a text-like input or textarea that is neither `readonly` nor disabled; other inputs and buttons are `:read-only`), `:required` and `:optional` on input, select and textarea, `:placeholder-shown` (an empty text-like input whose placeholder has a character other than a line break; on a textarea with a placeholder it fails `FPDF1203`, since its emptiness is its content), `:default` on a checkbox, radio button or option, and basic constraint validation: `:valid`/`:invalid` for required-empty, email/URL syntax and number range/step, plus `:in-range`/`:out-of-range` for number inputs with `min`/`max`; disabled or readonly controls are barred and match neither. Aggregate validation on `form`, `fieldset`, `output` or `object` and on buttons, `:default` on a submit button and `:indeterminate` on a radio button fail `FPDF1203` where they could match (`FormStateSelectorTests.cs`).
- Attribute selectors read every attribute the markup carries. An attribute name is any run of characters except white space, quotes, `/`, `<`, `=` and `>`, lower-cased in ASCII only, so `[data-x]`, `[a\:b]`, `[é]` and `[*|href]` work; element and attribute names match ASCII case-insensitively in HTML documents. The values of the HTML enumerated attributes (`type`, `dir`, `rel`, `target`, `lang`, `align`, ...) compare ASCII case-insensitively on HTML elements, every other value case-sensitively, and the `i` flag folds ASCII letters. Chrome 158 does not know the `s` flag, so it makes the selector invalid. Empty operands of `^=`, `$=`, `*=` and `~=` match nothing and `|=""` matches only an empty value. An attribute that HTML or SVG defines and the reader does not model still fails `FPDF1103` (`align`, `controls`, `srcset`); `border` on `img`, `cellpadding` on `table`, `srcdoc` on a plain-text `iframe`, `bgcolor`/`text` on `body`, `noshade` on `hr` and `popover` have presentational meaning and are handled, while an attribute neither defines, and `role`, `aria-*`, `tabindex`, `contenteditable` and the other global attributes that print nothing, are accepted and kept.
- Identifiers use the full CSS escape syntax (`#\31 23`, `.a\:b`, `.\1F600`, non-ASCII names); an ID selector must be an identifier (`#1a` is invalid, `#\31 a` is not). Class and ID values compare case-sensitively.
- `@namespace [prefix] url(...)|"..."` must precede every rule but `@charset`, `@import` and `@layer` statements; a late or malformed one is dropped (`FPDF1204` in strict mode). `ns|E`, `*|E`, `|E`, `ns|*` and `[ns|attr]` follow Chrome in HTML documents: HTML elements are in the XHTML namespace and the descendants of an svg element in the SVG namespace (except inside `foreignObject`, `desc` and `title`); a default namespace limits every compound, also inside `:not()` and `:is()`; an undeclared prefix is invalid; `|E`, MathML and any other URI select nothing.
- The nesting selector `&` may stand anywhere (`.x &`, `& + &`, `span&`, `:not(&)`): a single parent selector merges into its compound, a parent list or a complex parent becomes `:is()`, so no expansion limit applies.
- Pseudo-elements: `::before` and `::after` are generated boxes, `::marker` styles list markers ([lists](lists.md#markers-counter-styles-and-marker-as-chrome-prints-them-c13)) and `::placeholder` (also `::-webkit-input-placeholder`) styles a form control's shown hint: `color` colours the hint text and `background-color` paints the control's content box behind it; `::first-line` and `::first-letter` (either spelling) paint their `color`, font properties and `background-color` on the first line or first typographic character of a paragraph/heading, and `::details-content` applies those properties to the content after a `details`' summary; other box properties on these style-only pseudo-elements fail `FPDF1201`; the others Chrome accepts (`::selection`, `::backdrop`, `::-webkit-scrollbar`, `::part()`, ...) paint nothing in a static print, so their rules never match. An unknown pseudo-class or pseudo-element, an unbalanced combinator and the other forms Chrome rejects are invalid: strict mode fails `FPDF1203`, non-strict mode drops the rule.

### Conditional group rules

The block of `@media`, `@supports`, `@layer`, `@container`, `@scope` and `@starting-style` outside a style rule is a rule list (CSS Syntax "consume a list of rules"): a declaration written there starts a qualified rule whose prelude runs to the next block, so its invalid selector drops it together with that rule, and a trailing declaration is dropped alone (`FPDF1203` in strict mode). Inside a style rule the block holds declarations and nested rules. An empty `@media{}` query list matches every medium.

### Scoped rules, registered properties and custom counter styles

`@scope (<scope-start>) { ... }` limits every inner style rule to descendants of the scope-start selector: the scope root is prepended as an ancestor compound (a child combinator at the start of an inner selector stays a child). The basic one-parenthesized-selector form without a `to (...)` limit is supported; nested `@scope` and other forms fail `FPDF1204`.

`@property --name { syntax: "<color>"; inherits: false; initial-value: #b02040; }` registers a custom property's initial value: `var(--name)` uses it when the property is not declared on the element or an ancestor. The three standard descriptors are validated and the initial-value tokens are substituted like any custom property; other descriptors fail `FPDF1201`.

`@counter-style name { system: cyclic | fixed; symbols: "<one string>"; suffix: "<string>"; }` defines a one-symbol custom counter style for `list-style-type` and `list-style`; the marker is the symbol followed by the suffix (the default suffix is `. `). Other systems, descriptors or multiple symbols fail `FPDF1201`.

### Sibling combinators

`+` (the next sibling) and `~` (any later sibling) select by element siblings under one parent: text and comments never count, `script` and `template` elements (which render nothing) do, an implied `p`, `li`, `td` or `html`/`head`/`body` is an element as the HTML parser builds it, and a left operand may be any compound (a type, classes, attributes, `:nth-child()`, `:not()`). They compose with `>` and the descendant combinator in any chain (`section > p + span ~ b`) and add nothing to specificity (the compounds' own do). Matching walks the element positions the structural pseudo-classes already use, charges every step to `MaxCssMatchOperations` and tries each (compound, element) pair once, so a hostile document costs a bounded number of operations (`FPDF1205` past the budget). Inside an svg the same positions apply to its shapes. A doubled, leading or trailing combinator, or one inside `:not()`, is an invalid selector (`FPDF1203`). Chrome oracle: the cases in `SiblingCombinatorTests.cs` (text, comments, scripts, templates, chains, specificity ties).

### CSS nesting

A style rule may hold declarations and rules: `.card{color:navy; .title{font-weight:bold} &.wide{width:200pt} > p{margin:0} + .note{color:gray} .dark &{color:white}}`. The nesting selector `&` (written, or implied before a selector without one, as a descendant) stands for the parent's selector list as `:is()` does: each resolved selector replaces it with one parent selector, merged into the compound it is written in, and carries the specificity of the most specific parent selector. Declarations after a nested rule apply at their own position in the cascade order. `@media`, `@supports`, `@container` and `@layer` nest inside style rules (their declarations apply to the parent selector) and in one another; a nested `@container` size query never holds ([container queries](#media-queries-supports-and-container)). At the top level `&` is the root element. Where `&` cannot be merged into one compound (a parent with combinators outside the first compound, `.x &`, `& + &`, `span&`, `:not(&)`, a parent list) it stands for the parent list as `:is()`, which matches complex selectors, so each `&` costs one compound and no expansion limit applies; each resolved selector counts against the selector budget. A rule nested under a selector ending in a pseudo-element (`p::before{.x{}}`), nested `@scope` and a nested `@container` style query fail `FPDF1203`. NUnit: `CssNestingTests.cs`.

### Cascade layers

`@layer a, b;` (statement), `@layer a { ... }` (block), `@layer { ... }` (anonymous, each one distinct) and dotted sublayers (`a.b`) order the cascade as Chrome does. A layer's position is fixed where its name first appears in document order (across `<style>` elements, and inside `@media print`); a layer's own declarations rank above its sublayers; every layer ranks below the unlayered declarations, whatever their specificity. `!important` reverses the order (the earliest layer wins, a layered important declaration beats an unlayered one); the style attribute beats layers for normal declarations and loses to important ones. `revert-layer` rolls a property back to the best declaration in the layers below the declaration's own (the unlayered ones and the style attribute roll back to the last layer; with nothing below, to the user-agent style, keeping presentational hints as Chrome does). `@layer a, b {}`, a bare `@layer;` and a malformed name are invalid: `FPDF1204`, dropped when non-strict. `@import ... layer()` puts a supplied stylesheet in a layer ([external stylesheets](#external-stylesheets-and-import)). NUnit: `CascadeLayerTests.cs`.

### Math functions and viewport units

`calc()`, `min()`, `max()`, `clamp()`, `round()` (`nearest`/`up`/`down`/`to-zero`), `mod()`, `rem()`, `abs()`, `sign()`, `sin()`, `cos()`, `tan()`, `asin()`, `acos()`, `atan()`, `atan2()`, `pow()`, `sqrt()`, `hypot()`, `log()` and `exp()` (and `-webkit-calc()`) work where the plain value does (and inside `transform` functions and `font-style: oblique`), with numbers, angles (`deg grad rad turn`), lengths (`pt px pc in cm mm q em rem`) and percentages, nested to 32 levels, `+ - * /` (white space around `+` and `-` is required, as in CSS), the constants `pi` and `e`, and `none` as a `clamp()` bound. Viewport units (`vw vh vmin vmax` and the `s`/`l`/`d` and `i`/`b` spellings) are percentages of the page area, the page size less the margins: with `@page{size:300pt 400pt;margin:20pt}`, `50vw` is 130pt and `25vh` 90pt, matching Chrome's print. The expression resolves when the element is computed, in the same place the plain value would: `em` is the element's own font size (the parent's inside `font-size`), `rem` the root's, and a percentage stays a percentage of whatever the property resolves it against (the containing block width for boxes, the parent's font size inside `font-size`, the element's own inside `line-height`, where it folds to points). A percentage plus a length (`calc(100% - 40pt)`) is kept as both parts and resolved against the containing block at layout. `min()`, `max()` and `clamp()` that compare a percentage with a length (`min(920px, 100%)`, `clamp(100px, 50%, 300px)`) are decided at layout in `width`, `min-width`, `max-width` and the gaps; elsewhere, inside a sum, or with two different percentages on one side they fail `FPDF1202`. As in Chrome, a table column whose width mixes a percentage and a length is sized as `auto`. A result below zero is clamped where the property's range is non-negative (`width`, `padding`, border widths, `font-size`, `tab-size`), as Chrome clamps it; a bare number is accepted where a number is (`line-height`, `flex-grow`, `tab-size`, `counter-*`, `grid-*`), and an angle expression resolves to degrees where an angle is accepted (`transform`, `font-style: oblique`, colour channels). The expression is checked when the rule is read; the declaration is compiled for each element it applies to, so a value the property cannot take (a `letter-spacing` outside 0 to 1000pt) fails for that element exactly as the folded value would.

Invalid expressions (a missing operator or white space, a number added to a length, a quotient with a unit on the right, an empty argument, `calc(2 * 3)` or `acos(0.5)` for a length, `asin(0.5)` for `opacity`) fail `FPDF1202` and are dropped when non-strict. Valid expressions that cannot be computed before layout fail `FPDF1202` in both modes: a division by zero or non-finite result (`sqrt(-1)`, `log(0)`, `tan(90deg)`, Chrome computes infinity/`NaN`), `min()`/`max()`/`clamp()`/`round()`/`mod()`/`rem()`/`abs()`/`atan2()`/`hypot()` comparing or combining a percentage with a length (except the `min()`, `max()` and `clamp()` above), units whose size the renderer does not know (`ex`, `ch`, `lh`), a negative margin result, and any math or viewport length inside the `font` shorthand. NUnit: `CssMathTests.cs`.

### Modern colour functions

`lab()`, `lch()`, `oklab()`, `oklch()` and `color()` (`srgb`, `srgb-linear`, `display-p3`, `a98-rgb`, `prophoto-rgb`, `rec2020`, `xyz`, `xyz-d50`, `xyz-d65`) take space-separated channels (numbers or percentages, `none` for a missing channel that paints as zero, hue as a number or an angle) with an optional `/ alpha`, wherever a colour is accepted. They convert to sRGB the way Chrome writes them into its PDF: through XYZ with the Bradford D50/D65 adaptation and the sRGB transfer curve, and an out-of-gamut colour is clipped channel by channel (no chroma reduction), within half a byte of Chrome's PDF operands. Relative colour syntax (`from`), dashed `color()` profiles and the commas of the legacy syntax fail `FPDF1202`; the SVG paint attributes still take `rgb()`/`hsl()` only. NUnit: `ModernColorTests.cs`.

### Animations at print time

A page is printed at animation time zero, so an animation that names a `@keyframes` rule shows that keyframe's state, not nothing. A running animation shows the keyframe its direction starts from (`from` for `normal`/`alternate`, `to` for `reverse`/`alternate-reverse`); one waiting for a delay shows it only with a backwards fill; one that has ended (zero duration, or a negative delay past its end) shows its last keyframe only with a forwards fill, picked by the last iteration's direction. The state is laid over the cascade as the animations origin: above every normal declaration (the style attribute included), below `!important`; later animations in the list override earlier ones, and the longhands (`animation-name`, `-duration`, `-delay`, `-iteration-count`, `-direction`, `-fill-mode`, `-timing-function`) cascade one by one. Only the `from`/`0%` and `to`/`100%` keyframes can show; a keyframe declaration marked `!important` is invalid and ignored; a value that is the identity transform (`rotate(0deg)`, a whole turn, `translate(0)`, `scale(1)`) changes nothing. A state between the keyframes (a negative delay that ends inside an iteration, a fractional iteration count that ends at its fraction, `steps(2, start)`) would need interpolation and fails `FPDF1202`, as does a shown keyframe holding a value the renderer cannot honour (`opacity:0` in a fade-in: `FPDF1202` naming the keyframes rule). `animation:inherit` fails when keyframes exist. The keyframes are compiled only when an animation shows them, so unused keyframes (and keyframes for animations that never reach a state) stay free. Chrome oracle: 30 animation configurations compared pixel for pixel. NUnit: `AnimationKeyframeStateTests.cs`, `AnimationTests.cs`.

### Implied html, head and body

Every page has the `html`, `head` and `body` elements the HTML parser builds,
written or not (`ImpliedDocumentElementTests.cs`), so `body > p`, `html body p`,
`:root p` and `body{color:navy}` match a page without those tags as in Chrome.
An omitted `html` is implied first; `style`, `script`, `template`, `title`,
`meta`, `link` and `base` before any body content go into `head` (also after an
explicit `</head>`, as the parser reopens it); the first other element or
non-whitespace text implies `body`; content after `</body>` or `</html>` is
appended to `body`. Implied elements count against no element or depth limit
and carry no source position, and an implied `body` without box declarations
adds no box, so such a page's read tree and PDF are unchanged unless a rule
styles it. A repeated or misplaced `html`, `head` or `body` start tag is ignored
as the parser ignores it. Attributes on a repeated `body` start tag merge into the
existing body; attributes on a repeated `html` or `head` start tag still fail
`FPDF1101` (the reader does not reproduce their merge).

A `tr` directly in a `table` (or after its `colgroup`, `caption` or `thead`) is put in a `tbody` the parser implies (the HTML "in table" insertion mode), closed by the next `thead`, `tbody` or `tfoot` or the table's end tag; it takes part in selectors like an explicit `tbody`.

`background-color` on `html`, or on `body` when `html` has none, is the page canvas: as Chrome prints it, it covers the page content area, to the nearest CSS pixel, under every other paint and is clipped at the page margins. Boxes, borders, outlines, shadows and images are also cut at the page area; text, list markers and the contents of a transformed box are not. Opaque white and transparent paint nothing; other box properties on `html` still fail `FPDF1201`. With `html{display:flex}` the `body` is a flex item, so a `body` wider than the page content box shrinks to it (`flex-shrink` 1, never below its min-content width) and lays out like an auto-width body; a `body` that cannot shrink (`flex-shrink:0`, a `min-width`, or min-content wider than the page) fails `FPDF1201`.

### HTML tree construction

The token list carries the element tree the HTML parser builds (HTML Standard
13.2.6, the insertion modes from "initial" to "in cell"), so selectors, the
cascade and layout read the same tree as Chrome (`HtmlTreeBuilderTests.cs`):

- **Omitted end tags** are written out where the parser implies them: a `p` is
  closed by the start of a block (`address`, `article`, `aside`, `blockquote`,
  `details`, `dialog`, `div`, `dl`, `fieldset`, `figcaption`, `figure`,
  `footer`, `form`, `header`, `hgroup`, `main`, `menu`, `nav`, `ol`, `p`,
  `pre`, `search`, `section`, `summary`, `ul`, `h1`-`h6`, `li`, `dd`, `dt`),
  an `hr` or a `table`, and by the end tag of a block, list item or cell; an
  `li` by the next `li` (also past a `div` or `p` inside it), a `dt` or `dd` by
  the next `dt` or `dd`, a heading by the next heading and `</h1>`-`</h6>` close
  whichever heading is open; a cell, row, row group, `caption` or `colgroup` is
  closed by the next table part or the table's end. A `tbody` is implied
  before a `tr` or cell directly in a `table`, a `tr` before a cell directly in
  a row group and a `colgroup` before a `col` directly in a `table`; implied
  elements match selectors like written ones and count against no limit.
- **Stray end tags** with no open element of their name in scope are ignored,
  as the parser ignores them (`</div>` with no open `div`, `</img>`,
  `</base>`). `</p>` without an open `p` inserts an empty paragraph, as the
  parser does (`<div>A</p>B</div>` prints like `<div>A<p></p>B</div>`), and
  `</br>` is a `br` start tag without attributes.
- **Ignored start tags:** a `form` start tag while the parser's form element
  pointer is set (from the last `form` start tag until the next `</form>`, even
  when another end tag already closed that form) is ignored with its
  attributes, so `<form><form>A</form>B</form>` prints like
  `<div>A</div>B`; a repeated `head` start tag is ignored with its attributes.
  A repeated `body` start tag with attributes merges them into the existing body
  (attributes already present win, new ones are appended). A repeated `html` start
  tag with attributes still fails `FPDF1101` (its merge is not reproduced).
- **End of input** closes every open element, so `<div><p>A` prints like
  `<div><p>A</p></div>`.
- **Not reproduced:** the parser closes a formatting element (`a`, `b`, `big`,
  `code`, `em`, `font`, `i`, `nobr`, `s`, `small`, `strike`, `strong`, `tt`,
  `u`) implicitly only to reopen it in the next block (the list of active
  formatting elements and the adoption agency algorithm), and moves misplaced
  table content in front of the table (foster parenting). An omitted end tag is
  written out only when no formatting element is closed by it; otherwise the
  tags stay as written and fail `FPDF1101` (`<p><b>A<div>B</div>`,
  `<ul><li><b>A<li>B</ul>`, text or a `p` directly in a table row group). The
  document is read in no-quirks mode: a `table` closes an open `p` with or
  without a doctype.
- **Doctype:** the HTML5 doctype and every doctype a browser reads in no-quirks
  mode are accepted and print the same page: HTML 4.01 Strict, XHTML 1.0
  Strict, XHTML 1.1, `SYSTEM "about:legacy-compat"`, and identifiers on neither
  of the HTML Standard's quirks and limited-quirks lists. A doctype that selects
  quirks or limited-quirks mode (HTML 4.01 Transitional, XHTML 1.0
  Transitional, HTML 3.2, a name other than `html`, a malformed doctype) fails
  `FPDF1101`, because those modes lay out differently.
- **Metadata in body:** `title`, `meta`, `link` and `base` are accepted in body,
  lists and table cells, where the parser inserts them as written and the
  user-agent sheet hides them; they print nothing and still count as siblings
  for structural pseudo-classes. An author `display` that shows one fails
  `FPDF1201`; one directly in table structure (which the parser would move in
  front of the table) fails `FPDF1101`.

**Character references** decode exactly as the HTML tokenizer decodes them: all
2,231 named references of the HTML Standard (`&euro;`, `&hellip;`,
`&NotEqualTilde;`), the 106 legacy names also without a semicolon (`&amp`,
`&copy2026`, the longest name winning: `&notit;` is `¬it;`), decimal and
hexadecimal references with or without a semicolon, `&#0;`, surrogates and
values past U+10FFFF as U+FFFD and 0x80-0x9F as the windows-1252 characters.
In an attribute value a legacy name without its semicolon followed by `=` or
an ASCII alphanumeric is kept as written (`?a=1&copy=2`). Anything that is not
a reference (an unknown name such as `&bogus;`, `&#` without digits) is text,
as in Chrome; whether a decoded character prints still depends on the fonts.

**Encodings:** a .NET string is already decoded, so `<meta charset>` and
`<meta http-equiv="content-type" content="...; charset=...">` are accepted when
they name an encoding FactsPDF decodes: UTF-8, UTF-16 (LE, BE) or windows-1252
under any of its Encoding Standard labels (`latin1`, `iso-8859-1`, `ascii`,
`us-ascii`, `cp1252`, ...). Any other label fails `FPDF1103`, and so do other
pragmas (`content-language`, `default-style`, a zero-delay `refresh`, ...);
`X-UA-Compatible`, a `refresh` with a delay of a second or more and a
`Content-Security-Policy` without style, image, font or base-URL directives are
accepted (see the meta note in [feature notes](feature-notes.md)). The CLI reads bytes and sniffs them as Chrome does: a UTF-8 or
UTF-16 byte order mark, then a meta declaration found by the HTML prescan (every
tag of the first 1024 bytes, then on while the document is still in head), then
UTF-8. Malformed UTF-8 or UTF-16 fails instead of printing replacement
characters.

**Global attributes** that print nothing are accepted on every element and can
be selected with attribute selectors: `id`, `class`, `title`, `lang`, `data-*`,
event handlers (`on*`), `role`, `aria-*`, `tabindex`, `accesskey`, `inert`,
`autocapitalize`, `autocorrect`, `enterkeyhint`, `inputmode`, `spellcheck`,
`writingsuggestions`, `draggable`, `translate`, the microdata attributes
(`itemscope`, `itemprop`, `itemtype`, `itemid`, `itemref`), `slot`, `part`,
`exportparts` and `nonce`, and `xmlns` on `html` with the HTML namespace.
`popover` is accepted on printable elements and hides the element with its subtree
until opened, like `hidden`; `contenteditable` (it changes line breaking) and
`autofocus` (a focus ring) still fail `FPDF1103`.

**Language:** `lang` (the element's own or the nearest ancestor's) drives
`:lang()` with one primary language subtag (`:lang(fr)` matches `lang=fr` and
`lang=fr-CA`, not `lang=fry`, ASCII case-insensitively; an empty `lang` is no
language); a range with subtags, a wildcard or a list fails `FPDF1203`. A `q`
prints English quotation marks, so a `q` whose language is set and not English
fails `FPDF1103`, where Chrome would print that language's marks. `lang` is not
written to the PDF and does not select fonts or hyphenation.

## Custom properties and var()

A declaration whose name starts with two dashes (`--brand-700: #b3261e`) is a custom property. It is accepted on every element, in stylesheets and `style` attributes, with any value; the name is case-sensitive (`--Brand` and `--brand` differ), `--` alone is not a name (`FPDF1201`), and its value is the declared token sequence with leading and trailing white space trimmed (it may be empty: `--none:;`). Custom properties cascade by name like other declarations (`!important`, style attribute, specificity, source order), are inherited by default, and accept `initial` (the guaranteed-invalid value), `inherit` and `unset` (both the parent's value); `revert` and `revert-layer` roll the author origin back, so a custom property inherits its parent's value, as with `unset` (Chrome 158).

`var(--name)` and `var(--name, fallback)` may appear in the value of every supported property, including shorthands (`padding: 0 var(--space-6)`, `border-top: 2px solid var(--brand)`, `margin: var(--space-10) 0`), inside functions (`rgb(var(--r), 20, 30)`), with `!important`, and in custom properties (`--brand: var(--red-700)`). The function name is ASCII case-insensitive. For each element a declaration applies to, references are substituted with the element's computed custom properties (a custom property's own references are resolved first, in dependency order), the fallback is used when the referenced property has no value, and the substituted value is then parsed and checked exactly as the same literal value would be: the page renders byte-identical to the page with every `var()` written out ([example](../examples/report-custom-properties.html), [literal oracle](../examples/report-custom-properties-oracle.html), `CustomPropertyTests.cs`). A shorthand with `var()` expands into its longhands after substitution, at the shorthand's place in the cascade. `var()` in SVG presentation attributes, selectors or at-rule preludes is not supported. A `::before` or `::after` is a child of its element for custom properties: it sees the element's, its own `--name` declarations never reach the element's children, and `var()` works in its `content` and `display` (`CustomPropertyTests.cs`).

Syntax is checked while the stylesheet is parsed: a `var()` that is not `var(--name)` or `var(--name, fallback)` (`var(brand)`, `var(--a --b)`, `var()`) fails `FPDF1202` even in an unmatched rule, and an unsupported property still fails `FPDF1201` first. The rest of a value holding `var()` can only be checked after substitution, so an unmatched rule's value is not checked.

**CSS-wide keywords from substitution.** A substitution that yields exactly one CSS-wide keyword applies as that keyword, as in Chrome 158, in both modes: `color: var(--x, inherit)` renders like `color: inherit`, `var(--x, revert)` like `revert`, and a custom property whose own substitution yields a keyword takes it (`--c: var(--x, inherit)` inherits `--c`; `initial` makes it guaranteed-invalid). A keyword the property cannot render still fails like the literal (`display: var(--x, initial)` is `display: initial`, which computes to `inline`); a keyword next to other components (`var(--x, initial) red`) is invalid at computed-value time.

**Invalid at computed-value time (decision).** A browser treats a declaration as unset when, after substitution, a reference has no value and no fallback (undefined, `initial`, part of a cycle, or itself invalid) or the property rejects the substituted value. In strict mode FactsPDF fails instead, with `FPDF1202` (or the code the literal value would get, such as `FPDF1201` for padding on inline text) at the declaration that holds `var()`, and the message names the reference or shows the substituted value. Reason: the renderer already rejects invalid and inapplicable values that browsers drop, including in losing declarations, instead of rendering something that differs from the author's intent; silently unsetting would render a page that differs from the literal stylesheet without saying so. Like every other matched declaration, a losing declaration is substituted and checked too. What browsers handle without any visible effect is accepted: a custom property that is never used, an unused reference cycle, and a custom property that is invalid but only referenced with a fallback (the fallback applies, as in a browser). [Non-strict mode](#strict-and-non-strict-css) treats a declaration that is invalid at computed-value time as `unset`, as a browser does, when the reference has no value or the substituted value is invalid per the specifications; a valid substituted value the renderer does not implement still fails.

## Strict and non-strict CSS

FactsPDF has one switch for CSS it rejects. **Strict mode is the default** and is exactly the behaviour described everywhere else on this page: every construct the renderer does not render exactly fails with a `FactsPdfException`. **Non-strict mode** is opt-in, `Pdf.Write().WithStrict(false)` in the SDK and `--strict false` (or `--strict=false`) in the CLI; `WithStrict(true)`, `--strict true` and `--strict=true` name the default. It changes one thing: CSS that is **invalid per the CSS specifications**, which a browser silently ignores, is ignored exactly as a browser ignores it, and each occurrence is reported as a warning carrying the code, message and source offset strict mode would have thrown. **Valid CSS FactsPDF does not implement still fails**, because ignoring it would render something different from a browser, and so does every resource limit.

The table below is the contract (class A: invalid, dropped as a browser drops it; B: valid but unsupported, fails in both modes, except in a style rule that selects no element, described under the table; C: limits, fail in both modes).

| Class | Code | What | Non-strict mode |
| --- | --- | --- | --- |
| A | `FPDF1201` | A property name neither the CSS specifications nor Chrome know (`colr`, `-moz-transform`, `-o-user-select`, `--` alone) | The declaration is dropped |
| A | `FPDF1202` | A value its property's grammar cannot match: an unknown keyword (`color:bogus`, `text-align:middle`, `float:lefty`), a value out of the grammar's range (`padding:-4pt`, `font-size:-1pt`, `font-weight:1001`), an unknown unit (`5foo`), too many or repeated components (five `margin` values, two border styles), a CSS-wide keyword with other components (`inherit red`), an empty value, an unknown function, or a malformed `var()` (`var(brand)`) | The declaration is dropped; a shorthand drops all of its longhands |
| A | `FPDF1201`, `FPDF1202` | A declaration a CSS specification defines and Chrome does not read, so Chrome drops it: the 116 properties of the known list for which `CSS.supports(name, "inherit")` is false in the reference Chrome (`string-set`, `bookmark-level`, `bookmark-label`, `footnote-display`, `text-spacing`, `hanging-punctuation`, `flow-into`, ...), a `leader()`, `string()` or `element()` function in `content`, `float:footnote` and `position:running()` | The declaration is dropped; the warning starts with "Chrome does not read this declaration" (`CssChromeSupport.cs`; NUnit `DeclarationsChromeDoesNotReadAreDroppedInNonStrictModeOnly`) |
| A | `FPDF1202` | A `var()` declaration invalid at computed-value time: a reference without a value and without a fallback (undefined, `initial`, in a cycle) or a substituted value its property's grammar cannot match (`--w:-2pt; padding:var(--w)`) | The declaration still wins the cascade and computes as `unset` (inherited or initial value), for each element it applies to |
| A | `FPDF1203` | CSS Syntax errors: a bad string or URL, an unmatched `)`, `]` or `}`, a stray `}` at the top level, a name without a colon, a `{}` block mixed into a value; and a string, URL, block or comment still open at the end of the style | CSS Syntax error recovery: the declaration or rule the parser drops (a bad string drops its declaration up to `;`; a stray `}` starts a rule that never gets a block); constructs open at the end are closed and kept |
| A | `FPDF1203` | An invalid selector list: an empty selector (`h1,,p`, a trailing comma), a leading, trailing or doubled combinator, `.` without a class name, an ID that is not an identifier (`#1a`), a malformed attribute selector (`[a b]`, `[a=b x]`), an unknown pseudo-class or pseudo-element (`:frobnicate`, `::frobnicate`), a page pseudo-class outside `@page` (`:first`, `:left`, `:right`), a compound selector after a pseudo-element | The whole style rule is dropped, declarations included |
| A | `FPDF1203` | An unknown at-rule inside a style rule (`p{color:navy;@frobnicate;font-size:9pt}`) | The at-rule is dropped; the rule's declarations stay |
| A | `FPDF1204` | An unknown at-rule at the top level or inside `@media` (`@frobnicate{…}`, `@frobnicate;`, and the viewport at-rules Chrome does not have: `@viewport`, `@-ms-viewport`, `@-webkit-viewport`), and `@media` or `@supports` without a block (`@media print;`) | The at-rule is dropped with its block, or up to its `;` |
| A | `FPDF1204` | A malformed media query (`@media screen or print`, also in a `media` attribute), a malformed `@supports` condition, and a misplaced or malformed `@import` | The query is `not all`; the `@supports` rule or `@import` is dropped |
| A | `FPDF1204` | A `style` element whose `type` is neither empty nor an ASCII case-insensitive match for `text/css`: HTML does not process it as a stylesheet (Chrome 158 ignores `text/less`, and also `text/css; charset=utf-8` and ` text/css`: parameters and white space are not stripped) | The whole element is ignored, with its other attributes |
| A | `FPDF1204` | A malformed `@keyframes` rule (no name, `none` or a CSS-wide keyword as the name, a keyframe selector other than `from`, `to` or a percentage) | Dropped; no animation can use it |
| A | `FPDF1204` | A malformed `@layer` rule (`@layer a, b {}`, `@layer;`, a name that is not identifiers joined by dots) | Dropped whole |
| A | `FPDF1203` | A nested rule with an invalid selector list (`p{..x{…}}`) | The nested rule is dropped; the declarations and other nested rules stay |
| A | `FPDF1202` | An invalid math expression (`calc(10pt+5pt)`, `calc(10pt + 2)`, `calc(2 * 3)` for a length) | Dropped |
| A | `FPDF1202` | `padding` with `auto` and a border width as a percentage (the whole declaration, including the shorthands) | Dropped; the message says Invalid CSS |
| B | `FPDF1201` | A property the specifications or Chrome know but FactsPDF does not render (`grid-template-columns`, `table-layout`), and every applicability rule (box properties on inline text, list properties outside lists, margins in table cells, …) | Fails |
| B | `FPDF1202` | A valid value FactsPDF does not render: `position:absolute`, `display:flex`, `font-style:oblique`, `transform:rotate(5deg)`, `background:url(…)`, a computed size outside the renderer's range, a CSS-wide keyword the property cannot render (`display:initial`, also from `var(--x, initial)`), and a `var()` declaration whose `unset` the renderer cannot render (`display:var(--missing)` computes to `inline`) | Fails |
| B | `FPDF1203` | Valid selectors FactsPDF cannot attach: a pseudo-element followed by a combinator or another pseudo-element (`p::before::after`, `p::before span`) | Fails |
| B | `FPDF1204` | Known at-rules (`@font-face`, `@container`, `@namespace`, `@charset`, …), `@page` forms outside [its supported subset](#css-page-paper-margins-and-margin-boxes) (page selectors such as `@page :first`), unmodelled media features (`@media (hover)`, also in a `media` attribute), undecidable `@supports` tests, declarations directly inside `@media`, and `link` stylesheets or `@import` whose text was not supplied | Fails |
| B | `FPDF1202` | A valid value FactsPDF does not render: `position:absolute`, `display:flex`, `font-style:oblique -10deg`, `transform:rotate(5deg)`, `background:url(…)`, a computed size outside the renderer's range, a CSS-wide keyword the property cannot render (`display:initial`, also from `var(--x, initial)`), and a `var()` declaration whose `unset` the renderer cannot render (`display:var(--missing)` computes to `inline`) | Fails |
| B | `FPDF1203` | Valid selectors FactsPDF does not match: other pseudo-classes and pseudo-elements (`:hover`, `::before`, `:not(…)`), `&` needing `:is()` to match a complex selector | Fails |
| B | `FPDF1204` | Known at-rules (`@import`, `@supports`, `@layer`, `@container`, `@namespace`, `@charset`, …), `@page` forms outside [its supported subset](#css-page-paper-margins-and-margin-boxes) (page selectors such as `@page :first`), media queries other than one `print` or `all` (`@media screen`, also as a `style` element's `media`), declarations directly inside `@media`, and `link` stylesheets | Fails |
| B | any | What cannot be proven invalid: values of properties without a grammar here (`box-shadow`, `background`, `transform`, `filter`, transitions, animations, grid, …), values holding a known function (`calc()`, `rgb()`), values that are valid in quirks mode (unitless lengths, hashless hex colours), arguments of functional pseudo-classes (`:is(…)`, `:nth-child(…)`), namespace prefixes and the nesting selector | Fails, as in strict mode |
| C | `FPDF1205` and the other limit codes | Every resource limit (`MaxCssCharacters`, `MaxCssSelectors`, `MaxCssDeclarations`, `MaxCssMatchOperations`, `MaxCssSyntaxNodes`, `MaxCssSyntaxDepth`, element, depth, page and output limits) | Fails |

**`@charset`.** A style element's text is already decoded and a browser's parser drops `@charset "…";` wherever it stands, so both modes accept it and it changes nothing.

**Class B declarations in a style rule that selects no element.** A stylesheet written for browsers, and a CSS framework above all, is mostly rules for elements the page does not have: grid columns that float, rows with negative margins, hover states, components the document never uses. Such a rule cannot change what is printed. Strict mode validates every declaration of every rule, selected or not. Non-strict mode keeps a class B `FPDF1201` or `FPDF1202` declaration of a style rule apart from the declarations it applies, and fails with that error (the first such declaration of the rule, at its own location) only when a selector of the rule matches an element that is drawn, including a `::before`, `::after`, `::marker`, `::first-line`, `::first-letter` or `::placeholder` the element has rules for. A rule that matches no element is accepted without a warning, and so is a rule whose selector names a state no printed element is in (`:hover`, `:focus`, `:active`) or a pseudo-element that is never printed (`::selection`). The check is on the rule, not on the computed value: `.lead{float:left}` fails on an element of class `lead` even when a later `float:none` wins the cascade. Declarations in a `style` attribute always apply, so they fail as before; so do class B selectors, at-rules and `@page` declarations, which are not tied to an element.

**Elements that `display:none` removes.** In non-strict mode an element whose computed `display` is `none`, and everything inside it, takes no part in that check: nothing of it is drawn, so its rules may hold class B declarations, and the declarations of the elements inside it are neither applied nor checked. A page written for the screen often carries a toolbar with `position:sticky` that its print styles hide with `display:none !important`; it prints as the page without the toolbar. A property that the hidden element itself cannot take at all (a `width` on a hidden `b`) still fails, and strict mode checks everything as before. A form control inside such an element makes no box either, so its author styling and its fonts are not asked for. The `accept` attribute of a file input is read and changes nothing.

### Skipping unsupported CSS

Strict mode and non-strict mode both keep one promise: a PDF that is written shows what Chrome prints. A document that uses CSS the renderer does not implement is therefore refused, whole. **`Pdf.Write().WithUnsupportedSkipped()`** (CLI `--skip-unsupported`) gives that promise up for documents that would otherwise fail: a class B declaration, valid CSS that is not implemented, is left out as if it were not written, and the conversion goes on. It is off by default, and strict mode stays the default; turning it on implies non-strict handling of invalid CSS, and `--skip-unsupported` with `--strict true` is a usage error.

Every declaration that is left out is reported: a `PdfWarning` with the code, message and source offset the failure would have had and with `Skipped` set to `true`, and a line on stderr that starts with `skipped` instead of `warning`. A warning for invalid CSS, which a browser drops too, has `Skipped` `false`. A conversion that reports no skipped declaration is the same PDF, byte for byte, as without the option, and still what Chrome prints; one that reports any may differ from Chrome wherever a report points (a `float` that is left out leaves its box in the normal flow).

What is left out is a declaration: in a style rule that selects a drawn element (all such declarations of the rule are reported), in a `style` attribute, one a specific element cannot take, one whose value arrives through `var()`, or one in an `@page` rule or page-margin box. An HTML attribute that is not supported (`FPDF1103`, "Attribute '…' is not supported") is left out and reported in the same way. Everything else still fails: at-rules and selectors that are not supported (`FPDF1203`, `FPDF1204`), other HTML the reader does not accept (`FPDF11xx`), images and fonts (`FPDF13xx`, `FPDF15xx`, `FPDF16xx`), limits (`FPDF1001`, `FPDF14xx`), and combinations the layout finds only later, such as content beside a float or a horizontal margin on a table with a percentage width. At most `MaxCssWarnings` items are listed; the rest are counted.

**Declarations directly inside `@media` (decision: they keep failing).** CSS Syntax's current error recovery parses `@media print { color: red; p { … } }` as a dropped declaration followed by a valid rule, and FactsPDF's parser builds that tree, but Chrome 158 (whose `@media` block still uses the older rule-list parsing) drops `color: red; p { … }` together as one invalid rule, so the following rule never applies. Dropping only the declaration would render that rule where Chrome does not, and dropping both would contradict the specification and every other browser that follows it; the input fails `FPDF1204` in both modes instead.

**How invalidity is decided.** A construct is dropped only when it is proven invalid. Property names come from Chrome 158's property list (every CSSOM property, alias and `-webkit-` spelling confirmed with `CSS.supports(name, "inherit")`) plus the properties of current CSS specifications Chrome does not implement; pseudo-classes, pseudo-elements and at-rules likewise. Values are matched against a grammar per property written as a superset of what the specifications and Chrome accept: Chrome-only and legacy `-webkit-` keywords, quirks-mode unitless lengths and hashless colours are accepted, and any known function may stand for any value type, so a value the grammar rejects is rejected by Chrome and by the specifications. Chrome 158 accepted none of the 25,957 property-value and selector vectors the grammars reject ([`NonStrictCssTests`](../tests/FactsPDF.Tests/NonStrictCssTests.cs) pins examples). Dropping never changes how the rest of the stylesheet parses: the parse tree is the one CSS Syntax error recovery produces in strict mode too.

**Output.** A non-strict page renders byte-identical to the same page with every dropped declaration, rule or at-rule removed (a declaration invalid at computed-value time: with its value replaced by `unset`); warnings never change the output. A page without class A CSS that strict mode accepts renders identically in both modes; a page strict mode refuses only for class B declarations in rules that select no element renders byte-identical to the same page with those declarations removed.

**Warnings.** `WithWarnings(handler)` receives a `PdfWarnings` once per successful conversion, before the output is written, for `ToBytes`, `ToStream`, `ToStreamAsync`, `ToBufferWriter`, `ToFile` and `ToFileAsync` alike (empty in strict mode). `Items` holds `PdfWarning(Code, Message, SourceOffset)` in source order; the message has no code prefix and `ToString()` returns `FPDF####: message`, the strict exception's message. A declaration dropped for several elements (an invalid `var()` substitution) is recorded once; a repeated `style` attribute is recorded for each element. At most `MaxCssWarnings` warnings (default 1,000, set with `WithLimits(l => l.MaxCssWarnings(n))`) are stored; later ones are only counted in `TotalCount`, so hostile input cannot allocate unbounded diagnostics. A failed conversion reports no warnings: its exception explains the failure. The CLI prints each warning to stderr as `warning FPDF####: message Location: line L, column C.`, then a count of any warnings past the limit, and still exits 0.

Limits (`FPDF1205`): each value after substitution (a custom property's computed value or a property value) holds at most `MaxCssSyntaxNodes` syntax nodes and nests functions and blocks at most `MaxCssSyntaxDepth` deep (a spliced value keeps its own nesting), a chain of references between custom properties is at most `MaxCssSyntaxDepth` links long however it is resolved (a chain declared in resolution order counts the same as one resolved recursively), and every component placed by a substitution is charged to `MaxCssMatchOperations`. A doubling chain (`--b: var(--a) var(--a)`, `--c: var(--b) var(--b)`, …) therefore fails quickly with bounded memory instead of growing exponentially. A page may use at most `MaxCssCustomProperties` (default 4,096) distinct custom property names across its stylesheets and style attributes; a repeated name counts once.

Cost: an element's computed custom properties are a layer over its parent's that holds only the names the element itself declares, so an element pays for its own custom property declarations (already charged to `MaxCssMatchOperations` when offered), never for a copy of everything it inherits. A reference is looked up through the layers of the element's declaring ancestors (at most `MaxDepth`), and every ancestor layer read is charged to `MaxCssMatchOperations`. 4,000 tokens on `:root` with 20,000 elements that each declare a custom property render in about 22 MiB of allocation (previously about 2.2 GiB, one copy of the inherited tokens per element; `CustomPropertyBudgetTests.cs`).

## Cascade and inheritance

Winners are selected independently for each property:

1. Important declarations beat normal declarations.
2. Within the same importance level, inline declarations beat stylesheet declarations.
3. Stylesheet declarations use lexicographic ID/class/type specificity, then source order.

Only actually matching arms of a grouped selector contribute specificity. Repeating a simple selector increases specificity. Duplicate declarations use the last winner at the appropriate importance. This author cascade sits above the renderer's existing defaults; it does not implement user-origin styles, cascade layers, animations or transitions.

Inherited values are the parent's computed values; the parent's importance and selector specificity do not compete with declarations on a child. `inherit`, `initial` and `unset` are supported for the text properties below. `revert` and `revert-layer` (with no cascade layers, the same) are accepted for every property, in stylesheets, `style` attributes and from `var()`: the property computes as if no author declaration had been written for it, so the renderer's user-agent defaults (heading sizes, paragraph gaps, list markers) or inheritance apply, and, as in Chrome 158, the presentational hints of that property are discarded too (`ol{list-style-type:revert}` ignores `type="a"`, `div{display:revert}` shows a `hidden` div) ([`RevertKeywordTests`](../tests/FactsPDF.Tests/RevertKeywordTests.cs)). `unset` resolves to inheritance or the initial value, not a lower-priority heading/paragraph default.

Renderer initial values are the writer's base font size (`WithFonts(f => f.Size(…))`, normally 12pt), line-height normal (the first font's metrics, see the [user-agent stylesheet](#user-agent-stylesheet)), black, left alignment, zero margins and automatic breaks. The element defaults (body margin, paragraph and heading margins, heading sizes and weight, list padding and the rest) are the user-agent stylesheet's, which every author declaration overrides.

## Property scope

| Property | Values / applicability |
| --- | --- |
| font-size | pt/px/mm/cm/in/pc/q lengths, non-negative parent-relative percentages and `em`, non-negative `rem` relative to the computed `html` root font (configured initial font when absent), keywords, viewport units and math functions. Zero or any positive computed size, as in Chrome: there is no upper limit below Chrome's own clamp to 10000px (7500pt), and an absolute size may be below 1pt; a line taller than the page fails at layout (`FPDF1302`). Text of `font-size:0` is laid out with no size, keeps the room of an explicit `line-height` and paints nothing (a tab in it with a `tab-size` length fails `FPDF1202`); a relative size below 1pt paints at its computed size: Chrome applies no minimum font size when it prints; `ex`/`ch`/`lh`/`cap`/`ic` sizes fail `FPDF1202` ([`FontSizeRangeTests`](../tests/FactsPDF.Tests/FontSizeRangeTests.cs)) |
| font-weight | `normal`, `bold`, `bolder`, `lighter` and any number from 1 to 1000 (CSS Fonts 4), including equivalent numeric CSS tokens; `bolder`/`lighter` follow the CSS Fonts 4 table from the inherited weight (lighter than 900 is 700). The weight drives [font matching](font-styles.md#font-families-and-font-face): against a registered or `@font-face` family the CSS Fonts 4 order picks the face; against the explicit default chains above 500 is bold. A face lighter than the request is emboldened as Chrome does it ([synthesized styles](font-styles.md#synthesized-bold-and-italic); `font-synthesis-weight:none` prints it as it is); 0 and above 1000 fail `FPDF1202` |
| font-style | `normal`, `italic` and `oblique` with an optional angle from 0deg to 90deg; italic and oblique match italic (or oblique) faces, `oblique 0deg` is upright. An upright-only family asked for italic is slanted as Chrome does it (`font-synthesis-style:none` prints it upright); a negative oblique angle fails `FPDF1202` |
| font-synthesis, font-synthesis-weight, font-synthesis-style | `none` or any of `weight`, `style`, `small-caps`, `position` (the shorthand), `auto` or `none` (the longhands), inherited: they allow or forbid the bold and italic Chrome synthesizes for a face that lacks them ([synthesized styles](font-styles.md#synthesized-bold-and-italic)); a forbidden synthesis prints the face as it is |
| font-stretch | A keyword (`ultra-condensed` … `ultra-expanded`) or a non-negative percentage, inherited; it narrows font matching before style and weight (faces' widths come from the OS/2 width class or the `@font-face` descriptor). With only the default chains it changes nothing, as with a single installed face |
| font | The CSS Fonts shorthand `[font-style \|\| font-variant \|\| font-weight \|\| font-stretch]? font-size [/ line-height]? font-family#`, with at most four `normal` keywords among the leading ones, a CSS-wide keyword (`inherit`, `initial`, `unset`, `revert`, `revert-layer`) or a system font keyword. It expands into the longhands at the declaration's own position, with its specificity, `!important` and origin, and every part is validated and compiled by the code of its longhand (`font-style`, `font-weight`, `font-stretch`, `font-family`, `font-size` and `line-height` change the face, size and line height; `font-variant` keeps no state and is validated and dropped), so the page bytes equal the page with the equivalent longhand declarations (`font:bold italic 14px/2 F` is `font-style:italic;font-weight:bold;font-size:14px;line-height:2`). The longhands the shorthand covers but does not mention are reset to their initial value: `font-style`, `font-weight`, `font-stretch` and `line-height` to `normal` (a later `font:12pt F` overrides an earlier `font-weight:bold` and `line-height:40pt`, and a later `font-weight:bold` still overrides the earlier `font`); `font-variant`, `font-size-adjust`, `font-kerning`, `font-feature-settings`, `font-variation-settings`, `font-optical-sizing`, `font-language-override` and the `font-variant-*` longhands hold no state here, so their reset changes nothing. A CSS-wide keyword applies to every covered longhand. `var()`, inline `style` and tables and lists work as for the longhands. Values the longhand cannot draw fail exactly as it does, at the offending token, in strict and non-strict mode: `small-caps` (`FPDF1202`, font-variant), a negative oblique angle (`FPDF1202`, font-style), a zero or out-of-range size, and an empty family string. System font keywords (`caption`, `icon`, `menu`, `message-box`, `small-caption`, `status-bar`, any case, and Chrome's `-webkit-small-control`, `-webkit-mini-control`, `-webkit-control`) name the platform's UI font, which FactsPDF never discovers, and fail `FPDF1202`. A value that is invalid per the specifications (no size or no family, a repeated keyword, more than four `normal`, a weight outside 1-1000, a stray or doubled comma, a CSS-wide keyword or `default` among the families, a keyword together with a system font) fails `FPDF1202` in strict mode and is dropped with a warning in non-strict mode, as Chrome drops it. `font` is not accepted inside a page-margin box (`FPDF1201`; use `font-size`, `font-weight`, `font-style` and `font-family` there). `line-height:normal` stays the fixed 1.2 ([`FontShorthandTests`](../tests/FactsPDF.Tests/FontShorthandTests.cs)) |
| font-variant-caps, font-variant | `normal`, `inherit`, `initial`, `unset`, `revert`, `revert-layer`, `small-caps`, `all-small-caps`, `petite-caps`, `all-petite-caps`, `unicase` and `titling-caps`. A font with its own small capitals (`smcp`, plus `c2sc` for `all-*`; `pcap` and `c2pc` for petite capitals, else the small ones) draws them, as in Chrome. For any other font small and petite caps are synthesised: uppercase glyphs at 0.7 of the font size, rounded to whole CSS pixels, `ß` as `SS` (lowercase only for `small-caps`/`petite-caps`, the whole run for `all-*`, everything except lowercase for `unicase`, which is always synthesised); `titling-caps` and `common-ligatures` print as normal on faces without those features. The `font-variant` shorthand accepts the caps keywords, `common-ligatures` and `normal`, mapping onto this state; `none` and other font-variant features fail `FPDF1202`. |
| -webkit-text-stroke, -webkit-text-stroke-width, -webkit-text-stroke-color | Inherited glyph outline stroke over the normal fill: the width is a non-negative length (math functions accepted; `em` and `rem` too; `thin`/`medium`/`thick` are 1/48, 3/48 and 5/48 of the font size) and the colour is any CSS colour (`currentcolor` by default). The shorthand accepts width and/or colour in either order and resets an omitted width to 0. A second stroke-only text pass uses a round miter limit of 4, matching Chrome's vector text-stroke rendering. |
| text-emphasis, text-emphasis-style, text-emphasis-color | Inherited emphasis marks above each non-space character, drawn at half the font size with the mark baseline 0.9375em above the text baseline: `none`, `filled`/`open` with `dot`, `circle`, `double-circle`, `triangle` or `sesame`, or one string whose first scalar is repeated. Colour defaults to `currentcolor` and accepts any supported CSS colour. The shorthand accepts a style and/or colour and resets an omitted style to none or an omitted colour to currentcolor. Missing mark glyphs render the embedded face's `.notdef` tofu. A mark reaches 1.3em above the baseline; what does not fit in the line, the element's own top padding or the margin above it pushes the line down, as in Chrome. Not done: the first line of a table cell is not pushed down, and `list-style-position: inside` items and lines after a block with spare space under its text sit a few CSS pixels too low. |
| line-height | `normal` (the default: the first font's ascent, descent and line gap; 1.2 for the built-in font), any non-negative unitless multiplier, `%`/`em` (element font), `rem` (computed root font), `ex`/`ch` (element font), `lh` (the parent's line height), `rlh` (the root's), or `pt/px/mm/cm/in/pc/q` lengths, zero included, as in Chrome; inherited as fixed points except unitless/normal. A line box taller than the page fails at layout (`FPDF1302`); negative values fail `FPDF1202` ([`LineHeightUnitsTests`](../tests/FactsPDF.Tests/LineHeightUnitsTests.cs)) |
| color | #rgb/#rrggbb (and #rgba/#rrggbbaa); 148 named colours, transparent; rgb()/rgba(), hsl()/hsla() and hwb() with the full CSS Color 4 channel grammar (legacy comma form with channels of one type; modern space form with numbers and percentages mixed, `none`, fractional and out-of-range channels clamped as Chrome clamps them, any finite hue, CSS math functions producing numbers, percentages or hue angles in a channel), lab()/lch()/oklab()/oklch()/color() ([modern colour functions](feature-notes.md#modern-colour-functions)), all with alpha ([translucent colours](#translucent-colours)). Relative colour syntax (`from`) and system colours fail `FPDF1202`; `light-dark()` selects its light argument (print prefers light) and `color-mix()` mixes two sRGB colours with optional percentages and premultiplied alpha ([`CssColorChannelTests`](../tests/FactsPDF.Tests/CssColorChannelTests.cs)) |
| text-align, text-justify | left/center/right, and bounded `justify`; `text-justify:none` leaves justified lines ragged, `auto`/`inter-word` distribute retained U+0020 spaces only on automatically wrapped report lines via measured PDF `TJ` gaps, and `inter-character`/`distribute` give every typographic glyph gap the same extra advance so measured positions match Chrome; final and explicit-break lines stay ragged; start/end, RTL and other locales’ rules are unsupported |
| white-space | `normal` (default), `nowrap`, scoped `pre-line`, bounded `pre-wrap` and unwrapped `pre` on explicit `p` / `h1`–`h6` or supported `<pre>`, inherited from `html`/`body`/ordinary report `div`/`section`/`article`/`blockquote`; `pre-line` collapses spaces, `pre-wrap` retains each space and soft-wraps, `pre` retains each space and source break without auto-wrap; tab stops fail `FPDF1305` in preserving modes |
| letter-spacing | Supported report text and inline spans: `normal`, nonnegative 0–1000pt print lengths, or scoped `em` (own computed font) / `rem` (computed root); resolved to fixed points before real PDF glyph advances, wrapping, centring and decorations; negative/%/calc unsupported |
| word-spacing | Supported text and inline spans: `normal`, any print length (negative included, as in Chrome), `em` (own final font), `rem` (root font), `ex`/`ch`/`lh`/`rlh`, viewport units and calc(); the computed extra advance after each collapsed U+0020 (narrower for a negative value) affects real PDF placement, wrapping, alignment, decorations and pagination; percentages are invalid in Chrome and fail `FPDF1202`. Not full CSS Text. |
| text-indent | Explicit `p` / `h1`–`h6` outside table cells, or inherited from `html`/`body` and ordinary report containers (including flat fixed-column cell paragraphs): nonnegative `pt/px/mm/cm/in/%`, scoped `em` / `rem`, or zero; percentages use the final paragraph content width; only the first logical line indents (with cell alignment handled in glyph placement), later wrap/`br`/page fragments retain normal x; direct table-cell declarations still reject; unfit words fail `FPDF1302` without replacing the output |
| text-decoration, text-decoration-line | `none`, `underline`, `line-through`, `overline` in any combination, deprecated `blink` (ignored in print), and `grammar-error`/`spelling-error` light-grey/red wavy markers; real PDF text-run decoration placed at Chrome's baseline ratios |
| margin-top, margin-bottom | Ordinary p/pre/headings, div/section/article/blockquote report panels and standalone hr support nonnegative print/rem/em/% lengths or zero. Vertical percentage bases are containing content widths, affecting real PDF outside margins and pagination. Direct percentage margins in lists/tables and table-cell p rem/em remain unsupported. `ul`, `ol`, `menu`, `li` and `table` also take lengths, `em`/`rem` and CSS-wide keywords; vertical margins of all block boxes collapse as in CSS 2 and are truncated at unforced page breaks ([block margin collapsing](#current-source-block-margin-collapsing-and-list-and-table-margins)). |
| margin-left, margin-right | Paragraphs/headings only outside table cells; nonnegative pt/px/mm/cm/in/%/rem/em or zero, plus `auto`; percentages use containing width, rem uses computed html root, em uses own computed font; auto side takes remaining free space |
| margin (bounded shorthand) | Ordinary p/pre/headings and scoped div/section/article/blockquote panels; 1–4 TRBL values with nonnegative vertical print/rem/em/%/zero, horizontal print/rem/em/%/zero/`auto`. Vertical percentages use containing content width, not height. `margin:0 auto` centres explicit-width boxes; CSS-wide keywords and per-side cascade work. List/table paragraphs retain their restrictions. |
| break-before, break-after; page-break-before/after aliases | Explicit p/pre/headings and ordinary div/section/article/blockquote report panels outside lists/tables; auto/page. Legacy aliases accept auto/always; heading-only break-after:avoid remains a bounded keep hint. Real page boundaries, not general CSS Fragmentation. [Precise print-section scope](#current-source-print-section-page-boundaries) and [heading pagination](heading-pagination.md) |
| break-inside; page-break-inside alias | `auto` / `avoid` on panels, paragraphs, headings, lists, list items, tables and table rows (`tr`, `thead`): a box that does not fit the rest of the page moves whole to the next page, a box taller than a page moves and then breaks normally, a box that starts a page or whose first break is forced stays. Flex/grid containers, inline elements, other table parts and anything inside a table cell fail `FPDF1201`; other values `FPDF1202`. [Exact scope](#break-inside-avoid) |
| orphans, widows | Positive integers, inherited, on any block (`html`, `body`, report panels, `p`/`pre`/headings, lists and list items, tables and cells), initial value 2 everywhere: the minimum number of a paragraph's lines kept at the bottom of a page before a break and at the top of the next page, placed as Chrome places them, including cell paragraphs of split table rows. Inline text, `br`, `img`, `hr` and `col` drop it. `0`, negative, non-integer and other values fail `FPDF1202`. [Exact contract](#orphans-and-widows) |
| background-clip; background-repeat, background-position, background-size | `background-clip` `border-box` (initial), `padding-box` or `content-box` on a report panel, paragraph, heading or inline box (`span`, `a`, ...) outside lists and tables (the first value of a list; the `background` shorthand resets it to `border-box`): the background colour is painted to that edge, with the corner radii of a rounded box shrinking by the border (and padding) and the top/bottom or continued inline fragment insets omitted where split. Elsewhere (list items, tables, cells) only `border-box` is accepted, on columns any value is dropped, `text` and `border-area` fail `FPDF1202`, and `content-box` with a percentage padding fails `FPDF1201`. `background-repeat`, `-position` and `-size` accept every valid value (a grammar a superset of Chrome's, so an invalid value fails `FPDF1202` and is dropped in non-strict mode) on any element. They place a [background image](#background-images); a [gradient](#linear-gradient-backgrounds) must fill its box. Pinned by `BackgroundLayerPropertyTests` and `InlineBoxModelTests` |
| object-fit, object-position | On an `img`: `fill` (initial), `contain`, `cover`, `none`, `scale-down` and one to four position terms (`left`, `right`, `top`, `bottom`, `center`, a length or a percentage; `right 10pt bottom 5pt`, `left 10% top 20%`, negative lengths), applied to the content box inside padding and border with the image scaled at 0.75pt per pixel (or stretched to the content box for `fill` and translated by any non-zero offset) and clipped to the content box; the same boxes in lines, table cells and flex items. Every element records them (so `inherit` works) but only an `img` has pixels to place; an inline `svg` ignores them as Chrome does. A position term may be a `calc()` of lengths and a percentage (`calc(10pt + 5%)`); `anchor()` and custom lengths fail `FPDF1202`. Pinned by `ObjectFitTests` |
| table-layout | `auto` (initial) or `fixed` on a `table`. With a table width other than `auto`, `fixed` takes the column widths from the table width, the `col` widths and the cells of the first row only (a content-box cell width plus its padding and borders, divided over the columns a spanning cell covers; percentages of the table width, plus the padding of a content-box cell, scaled down together past 100%); columns without a width share what is left equally, widths short of the table width grow in proportion, and columns wider than the table grow it, as Chrome sizes them (`border-collapse` tables included). With `width:auto` the table uses automatic layout, as Chrome does. A column left with no width and a cell that has content fails `FPDF1302` where Chrome lets the text overflow. Pinned by `TableFixedLayoutTests` |
| hyphens | `manual` (initial) breaks a word at a soft hyphen (U+00AD, `&shy;`) and prints a hyphen where the line ends (U+2010 when the first font has it, else the hyphen-minus); an unbroken soft hyphen is invisible and has no width, and a word is breakable when the text between soft hyphens, with its hyphen, fits a line. `none` ignores soft hyphens. Inherited, on any element, also in table cells and list items. `auto` fails `FPDF1202`: Chrome hyphenates with locale dictionaries that headless Chrome does not load. Pinned by `HyphensTests` |
| counter-reset, counter-increment, counter-set; `content` with `counter()` and `counters()` | Lists of counter names (case-sensitive) with optional integers, `none` and CSS-wide keywords, on any element and pseudo-element: reset, then increment, then set, in document order; a counter is in scope for its element, descendants and following siblings, a reset replaces a counter a sibling created, a reset under a counter of the same name nests inside it and goes out of scope with its element (Chrome's scoping), an increment or `counter()` without a counter creates one, and `display:none` elements count nothing. `counter(name, style?)` and `counters(name, separator, style?)` in `::before`/`::after` and `::marker` content, with the predefined styles list markers print (`decimal`, `decimal-leading-zero`, `lower-alpha`/`lower-latin`, `upper-alpha`/`upper-latin`, `lower-roman`, `upper-roman`, `lower-greek`, the Armenian and Georgian styles, `cjk-decimal`, `cjk-earthly-branch`, `cjk-heavenly-stem`, the kana styles and `none`; other styles fail `FPDF1202`; out-of-range values print in the style's fallback). `attr(name)` prints the originating element's attribute (a missing one prints nothing; a type or fallback fails `FPDF1202`), and `open-quote`, `close-quote`, `no-open-quote` and `no-close-quote` insert the `quotes` marks at the depth `q` elements share. The implicit `list-item` counter numbers `li` (and `ol start`); a list item's `counter-increment`/`counter-set` of it renumbers the item and its marker, while `counter-reset` of it, changing it elsewhere, or reading it in an `ol reversed`, fails `FPDF1201`. Pinned by `CssCounterTests` |
| all | `initial`, `inherit`, `unset`, `revert` and `revert-layer` for every property the cascade models, at the shorthand's position (so a later longhand wins and an earlier one loses; `!important` as usual); custom properties, `direction` and `unicode-bidi` are untouched. `revert` and `revert-layer` work on every element. The other keywords change `display` to `inline` or the parent's, so they are accepted where that is what the element already is (inline text, replaced elements, blocks that inherit block display) and fail `FPDF1201` on a block, list item or table part that would become inline text; properties that show nowhere on the element are dropped, an inherited box property that inline text cannot draw fails. `font-family` is not modelled, so a browser's reset to the default family does not happen. Pinned by `AllShorthandTests` |
| page | `auto` (initial), CSS-wide keywords and a `<custom-ident>` page name: a block whose page name differs from the page currently being filled forces a page break before it (and before the following sibling when its name returns to auto); every page still has the one geometry and page furniture of the writer’s options and unnamed `@page` rules. Named `@page name {}` rules fail `FPDF1204`, because per-name page geometry is not implemented |
| aspect-ratio | `auto` or a positive `<ratio>` (optionally `auto` followed by the ratio), on a block with an auto height: the content height is the used content width divided by the ratio (or the border-box width under `box-sizing:border-box`), acts as a minimum height so taller content still grows the box, and follows `inherit`/initial. On a block, float, absolutely positioned box or inline-block with a height that is a length and an auto width, the width is the height multiplied by the ratio instead, within `min-width` and `max-width`; on a flex or grid item that fails `FPDF1201`. Inline boxes validate and drop it; percentages and non-positive ratios fail `FPDF1202` |
| justify-self on block-level boxes | `justify-self:center`, `end` or `flex-end` (including through `place-self`) shifts a normal-flow block’s margin box inside its containing block by the free space; flex and grid items use the same longhand through their own layout |
| -webkit-text-fill-color | Any CSS colour or `currentcolor`, inherited with CSS-wide keywords and `var()`: glyphs and list markers paint in the fill colour while text decorations and borders keep `color`; alpha colours use the same ExtGState path as `color` |
| env(), symbols(), light-dark(), color-mix() | `env(name, fallback)` resolves desktop safe-area variables to `0px` and substitutes the fallback for other variables; `symbols(cyclic or fixed "<symbol>")` is a one-symbol string list marker with Chrome’s space suffix; see the colour row for `light-dark()` and `color-mix(in srgb, ...)` |
| clip-path | `none` or a basic shape (`inset()`, `circle()`, `ellipse()`, `polygon()`, `path()`, `xywh()`, `shape()`) and/or a geometry box (`border-box`, `padding-box`, `content-box`, `margin-box`, `fill-box`, `stroke-box`, `view-box`): bare geometry boxes clip to that edge (fill-box behaves as content-box and stroke-box/view-box as border-box on HTML boxes). Supported on report panels, paragraphs and headings outside lists and tables (including flex and grid items): a PDF clipping path clips the box's own background and borders, its glyphs, markers, images and descendants. Inline text, list items, table cells, replaced elements and a box spanning pages fail `FPDF1201`; `url()` fails `FPDF1202`; rounded `inset()`/`xywh()` corners and circle radius keywords fail `FPDF1201`. Padding-box and border-box clip edges differ from Chrome by its 1/64 CSS px layout-unit quantisation of padding and line-height (approved residual diffs). |
| text-shadow | `none` or one or more comma-separated layers of horizontal and vertical lengths (unitless zero or CSS lengths, including `calc()`/`min()`/`max()`/`clamp()`), optional blur radius (must be 0; blurred shadows fail `FPDF1202`), and an optional colour before or after the lengths (`currentcolor` by default). Inherited; each layer paints an offset copy of the glyphs behind the main text, so zero-offset and coloured same-position layers reproduce Chrome's double-painted antialiasing. `inset` and percentages fail `FPDF1202`. |
| position, top, right, bottom, left, inset, inset-block, inset-inline, inset-block-start, inset-block-end, inset-inline-start, inset-inline-end, z-index, clear | `position:static` (initial) and `relative` on paragraphs, headings, report panels and `body` outside lists, tables and flex or grid items: the box is laid out where it stands and everything it paints moves by its offsets, the flow around it unchanged. The offsets take `auto`, signed lengths and (left and right) percentages of the containing block width; `inset` takes one to four sides like `margin`, the logical forms map to the physical sides of left-to-right horizontal writing; left wins over right and top over bottom. `z-index` takes `auto` or an integer. On a static box (every other element) the offsets and `z-index` change nothing, as in Chrome; `html` takes `relative` and zero or `auto` offsets. `clear` takes every keyword and lays out as `none`: no float exists to clear (`float` accepts only `none`). `absolute` and `fixed` follow [their own contract](#absolute-and-fixed-positioning) and `sticky` fails `FPDF1202`; `relative` elsewhere, a percentage top or bottom, a nonzero offset on a box that spans pages or moves its ink off the page area, a positioned box whose paint overlaps other content in an order a one-layer PDF page cannot reproduce, and a negative `z-index` on a flex or grid item fail `FPDF1201`. [Exact contract](#relative-positioning) |
| position, float, clear, overflow, overflow-x, overflow-y, visibility, z-index, filter, backdrop-filter, mix-blend-mode, isolation, font-feature-settings (also `-webkit-`/`-moz-`), font-variation-settings, font-variant-ligatures, font-variant-numeric, font-stretch, font-optical-sizing, font-size-adjust, font-variant, font-variant-caps, font-variant-east-asian, font-variant-alternates, font-variant-position, font-language-override, font-variant-emoji, font-palette, text-emphasis, text-emphasis-style, direction, unicode-bidi, writing-mode, text-orientation, text-combine-upright, column-count, column-width, columns, column-gap, row-gap, gap, column-span, column-fill, column-rule, column-rule-style, text-overflow, line-clamp (and `-webkit-`), box-decoration-break (and `-webkit-`), rotate, scale, translate, perspective, transform-style, mask, mask-image (both also `-webkit-`), shape-outside, hanging-punctuation, hyphenate-character, text-spacing-trim, text-underline-position, background-attachment, background-blend-mode, background-origin, container-type, container, mask-repeat, mask-size, mask-origin, mask-clip, mask-mode, mask-composite, mask-type, animation-composition, animation-timeline, animation-range, animation-range-start, animation-range-end, scroll-timeline, scroll-timeline-name, scroll-timeline-axis, view-timeline, view-timeline-name, view-timeline-axis, view-timeline-inset, timeline-scope, view-transition-name, view-transition-class, anchor-name, anchor-scope, position-area, position-try, position-try-fallbacks, position-try-order, overlay, interpolate-size, reading-flow, field-sizing, dynamic-range-limit, caret, caret-animation, caret-shape, text-wrap-style, text-box, text-box-trim, text-box-edge, paint-order, math-style, math-shift, contain-intrinsic-size, contain-intrinsic-width, contain-intrinsic-height, contain-intrinsic-block-size, contain-intrinsic-inline-size, transform-box, top, right, bottom, left, inset, inset-block, inset-inline, inset-block-start, inset-block-end, inset-inline-start, inset-inline-end, border-image, border-image-source, border-collapse, border-spacing, empty-cells, caption-side, offset-path, offset-rotate, offset-anchor, initial-letter, text-emphasis-color, zoom, contain, content-visibility, line-break, image-rendering | Initial value only, on any element: `position:static`, `float:none`, `clear:none`, `overflow*:visible`, `visibility:visible`, `z-index:auto`, `filter`/`backdrop-filter:none`, `mix-blend-mode:normal`, `isolation:auto`, `font-feature-settings`/`font-variation-settings`/`font-variant-ligatures`/`font-variant-numeric`/`font-stretch:normal`, `font-optical-sizing:auto`, `font-size-adjust:none`, `font-variant`/`font-variant-caps`/`font-variant-east-asian`/`font-variant-alternates`/`font-variant-position:normal`, `font-language-override`/`font-variant-emoji`/`font-palette:normal`, `text-emphasis`/`text-emphasis-style:none`, `direction:ltr`, `unicode-bidi:normal`, `writing-mode:horizontal-tb`, `text-orientation:mixed`, `text-combine-upright:none`, `column-count`/`column-width`/`columns:auto`, `column-gap:normal`, `column-span`/`column-rule`/`column-rule-style:none`, `column-fill:balance`, `text-overflow:clip`, `line-clamp`/`-webkit-line-clamp:none`, `box-decoration-break`/`-webkit-box-decoration-break:slice`, `rotate`/`scale`/`translate`/`perspective:none`, `transform-style:flat`, `mask`/`mask-image`/`-webkit-mask`/`-webkit-mask-image`/`shape-outside:none`, `hanging-punctuation:none`, `hyphenate-character`/`text-underline-position:auto`, `text-spacing-trim:normal`, `background-attachment:scroll`, `background-blend-mode:normal`, `background-origin:padding-box`, `container-type:normal`, `container:none`, `mask-repeat:repeat`, `mask-size:auto`, `mask-origin`/`mask-clip:border-box`, `mask-mode:match-source`, `mask-composite:add`, `mask-type:luminance`, `animation-composition:replace`, `animation-timeline`/`view-timeline-inset:auto`, `animation-range`/`animation-range-start`/`animation-range-end:normal`, `scroll-timeline`/`scroll-timeline-name`/`view-timeline`/`view-timeline-name`/`timeline-scope`/`view-transition-name`/`view-transition-class:none`, `scroll-timeline-axis`/`view-timeline-axis:block`, `anchor-name`/`anchor-scope`/`position-area`/`position-try`/`position-try-fallbacks`/`overlay:none`, `position-try-order:normal`, `interpolate-size:numeric-only`, `reading-flow:normal`, `field-sizing:fixed`, `dynamic-range-limit:no-limit`, `caret`/`caret-animation`/`caret-shape:auto`, `text-wrap-style`/`text-box-edge:auto`, `text-box-trim:none`, `text-box`/`paint-order`/`math-style`/`math-shift:normal`, `contain-intrinsic-size` and its `-width`/`-height`/`-block-size`/`-inline-size` longhands at `none`, `transform-box:view-box`, `top`/`right`/`bottom`/`left`/`inset` and the logical `inset-block`/`inset-inline` (with `-start`/`-end`) at `auto` (only `position:static` is accepted, so offsets never move a box), `border-image`/`border-image-source:none`, `border-collapse:separate` and `border-spacing` at one or two zero lengths (`0`, `0 0`; table cells already paint separate border boxes that touch without spacing, so `collapse` and non-zero spacing fail `FPDF1202`), `empty-cells:show` (empty cells already paint their background and borders) and `caption-side:top` (no `caption` element is accepted), `offset-path:none`, `offset-rotate`/`offset-anchor:auto` (no box is placed along a motion path), `initial-letter:normal` (no drop cap is drawn) and `text-emphasis-color:currentcolor` (no emphasis mark is painted), `zoom:normal` (or `1`/`100%`), `contain:none`, `content-visibility:visible`, `line-break`/`image-rendering:auto` (and CSS-wide keywords, which compute to it). Normal flow already lays out exactly this, so the declaration is validated and dropped and the PDF bytes equal the undeclared page; common reset rules in stylesheets therefore no longer fail. Every other value (`position:absolute`, `float:left`, `overflow:hidden`, `visibility:hidden`, `z-index:1`, `text-shadow:1px 1px #ccc`, `font-feature-settings:'tnum'`, `font-stretch:condensed`, `zoom:2`, `contain:layout`, `line-break:anywhere`, `background-attachment:fixed`, `container-type:inline-size`, `mask-size:cover`, ...) fails `FPDF1202`; no positioning, floats, clipping, hiding, stacking, text shadows, filters, OpenType feature or variation-axis selection, optical sizing, aspect adjustment, font width selection, zoom, containment, content skipping, alternative line breaking rules, image interpolation control, background blending or container queries are implemented ([`InitialValueNoOpTests`](../tests/FactsPDF.Tests/InitialValueNoOpTests.cs)) |
| cursor, pointer-events, user-select (and its `-webkit-`/`-moz-`/`-ms-` spellings), resize, -webkit-user-drag, -webkit-touch-callout, -ms-overflow-style, speak, font-synthesis (and its `-weight`, `-style`, `-small-caps` and `-position` longhands), text-decoration-skip-ink, text-decoration-skip (and `-webkit-text-decoration-skip`), quotes | Any single keyword value, on any element: every CSS UI `cursor` keyword (`auto`, `default`, `pointer`, `text`, `not-allowed`, the `*-resize` cursors, ...), `pointer-events` (`auto`, `none` and the SVG keywords), `user-select` (`auto`, `text`, `none`, `contain`, `all`), `resize` (`none`, `both`, `horizontal`, `vertical`, `block`, `inline`), `-webkit-user-drag` (`auto`, `element`, `none`), `-webkit-touch-callout` (`default`, `none`) and `-ms-overflow-style` (`auto`, `none`, `scrollbar`, `-ms-autohiding-scrollbar`) and `speak` (`auto`, `never`, `always` and the CSS 2 aural `none`, `normal`, `spell-out` that icon-font stylesheets write), plus CSS-wide keywords. `text-decoration-skip-ink` accepts only `auto` or `none`, and `font-synthesis` and its four longhands only `none`: the renderer synthesizes no bold or italic face and never breaks an underline around descenders, which is what those values allow; `text-decoration-skip-ink:all` and other `font-synthesis` values (including `font-synthesis-weight:auto`) fail `FPDF1202`; the legacy `text-decoration-skip` (normalize.css 7 and Bootstrap 4 write `-webkit-text-decoration-skip:objects` on links) accepts `none`, `auto` or `objects`, since no image or other atomic inline can sit inside a line, while `ink`, `spaces`, `edges` and other values fail `FPDF1202`; `quotes` accepts `auto`, `none`, `match-parent` or one or more pairs of strings and, unlike the others, is inherited and picks the marks of `q` elements and quote content (a single string and other values fail `FPDF1202`). They only change how a screen reacts to a pointer, a drag, a long press or a scrollbar, or how a screen reader speaks, or ask for nothing the renderer would do, so the declaration is validated and dropped and the PDF bytes equal the undeclared page, except that `resize:none` removes a textarea's grip. `-webkit-user-select`, `-moz-user-select` and `-ms-user-select` are aliases of `user-select`. Cursor images (`url(...)`), unknown keywords, several components and other prefixes (`-o-user-select`) still fail (`FPDF1202`, or `FPDF1201` for unknown names) ([`InteractionOnlyCssTests`](../tests/FactsPDF.Tests/InteractionOnlyCssTests.cs), [`ScreenGestureHintTests`](../tests/FactsPDF.Tests/ScreenGestureHintTests.cs)) |
| font-family | A comma-separated list of family names (one string, or a sequence of identifiers) and generic families (`sans-serif`, `monospace`, `system-ui`, ...), any case, `!important` and CSS-wide keywords, on any element; validated and dropped. No font is ever discovered or matched by name: the supplied font chain (or the standard Courier fallback) is the only installed font, so every list falls back to it, as a browser does when none of the named families is installed, and the PDF is byte-identical to the page without it. `monospace` also uses that chain. Empty entries (`Arial,`), a string mixed with identifiers (`'Open' Sans`), lengths, functions such as `var()`, `default` and CSS-wide keywords inside a list fail `FPDF1202`. `@font-face` remains unsupported; the family part of the `font` shorthand is validated and dropped the same way. |
| position, float, clear, overflow, overflow-x, overflow-y, visibility, z-index, opacity, box-shadow, text-shadow, transform, filter, backdrop-filter, mix-blend-mode, isolation, font-feature-settings (also `-webkit-`/`-moz-`), font-variation-settings, font-variant-ligatures, font-variant-numeric, font-optical-sizing, font-size-adjust, font-variant, font-variant-caps, font-variant-east-asian, font-variant-alternates, font-variant-position, font-language-override, font-variant-emoji, font-palette, text-emphasis, text-emphasis-style, direction, unicode-bidi, writing-mode, text-orientation, text-combine-upright, column-count, column-width, columns, column-gap, row-gap, gap, column-span, column-fill, column-rule, column-rule-style, text-overflow, line-clamp (and `-webkit-`), box-decoration-break (and `-webkit-`), rotate, scale, translate, perspective, transform-style, mask, mask-image (both also `-webkit-`), shape-outside, hanging-punctuation, hyphenate-character, text-spacing-trim, text-underline-position, background-attachment, background-blend-mode, background-origin, container-type, container, mask-repeat, mask-size, mask-origin, mask-clip, mask-mode, mask-composite, mask-type, animation-composition, animation-timeline, animation-range, animation-range-start, animation-range-end, scroll-timeline, scroll-timeline-name, scroll-timeline-axis, view-timeline, view-timeline-name, view-timeline-axis, view-timeline-inset, timeline-scope, view-transition-name, view-transition-class, anchor-name, anchor-scope, position-area, position-try, position-try-fallbacks, position-try-order, overlay, interpolate-size, reading-flow, field-sizing, dynamic-range-limit, caret, caret-animation, caret-shape, text-wrap-style, text-box, text-box-trim, text-box-edge, paint-order, math-style, math-shift, contain-intrinsic-size, contain-intrinsic-width, contain-intrinsic-height, contain-intrinsic-block-size, contain-intrinsic-inline-size, transform-box, top, right, bottom, left, inset, inset-block, inset-inline, inset-block-start, inset-block-end, inset-inline-start, inset-inline-end, border-image, border-image-source, border-collapse, border-spacing, empty-cells, caption-side, offset-path, offset-rotate, offset-anchor, initial-letter, text-emphasis-color, zoom, contain, content-visibility, line-break, image-rendering | Initial value only, on any element: `position:static`, `float:none`, `clear:none`, `overflow*:visible`, `visibility:visible`, `z-index:auto`, `opacity:1` or `100%`, `box-shadow`/`text-shadow`/`transform`/`filter`/`clip-path`/`backdrop-filter:none`, `mix-blend-mode:normal`, `isolation:auto`, `font-feature-settings`/`font-variation-settings`/`font-variant-ligatures`/`font-variant-numeric`/`font-stretch:normal`, `font-optical-sizing:auto`, `font-size-adjust:none`, `font-variant`/`font-variant-caps`/`font-variant-east-asian`/`font-variant-alternates`/`font-variant-position:normal`, `font-language-override`/`font-variant-emoji`/`font-palette:normal`, `text-emphasis`/`text-emphasis-style:none`, `direction:ltr`, `unicode-bidi:normal`, `writing-mode:horizontal-tb`, `text-orientation:mixed`, `text-combine-upright:none`, `column-count`/`column-width`/`columns:auto`, `column-gap:normal`, `column-span`/`column-rule`/`column-rule-style:none`, `column-fill:balance`, `text-overflow:clip`, `line-clamp`/`-webkit-line-clamp:none`, `box-decoration-break`/`-webkit-box-decoration-break:slice`, `rotate`/`scale`/`translate`/`perspective:none`, `transform-style:flat`, `mask`/`mask-image`/`-webkit-mask`/`-webkit-mask-image`/`shape-outside:none`, `hanging-punctuation:none`, `hyphenate-character`/`text-underline-position:auto`, `text-spacing-trim:normal`, `background-attachment:scroll`, `background-blend-mode:normal`, `background-origin:padding-box`, `container-type:normal`, `container:none`, `mask-repeat:repeat`, `mask-size:auto`, `mask-origin`/`mask-clip:border-box`, `mask-mode:match-source`, `mask-composite:add`, `mask-type:luminance`, `animation-composition:replace`, `animation-timeline`/`view-timeline-inset:auto`, `animation-range`/`animation-range-start`/`animation-range-end:normal`, `scroll-timeline`/`scroll-timeline-name`/`view-timeline`/`view-timeline-name`/`timeline-scope`/`view-transition-name`/`view-transition-class:none`, `scroll-timeline-axis`/`view-timeline-axis:block`, `anchor-name`/`anchor-scope`/`position-area`/`position-try`/`position-try-fallbacks`/`overlay:none`, `position-try-order:normal`, `interpolate-size:numeric-only`, `reading-flow:normal`, `field-sizing:fixed`, `dynamic-range-limit:no-limit`, `caret`/`caret-animation`/`caret-shape:auto`, `text-wrap-style`/`text-box-edge:auto`, `text-box-trim:none`, `text-box`/`paint-order`/`math-style`/`math-shift:normal`, `contain-intrinsic-size` and its `-width`/`-height`/`-block-size`/`-inline-size` longhands at `none`, `transform-box:view-box`, `top`/`right`/`bottom`/`left`/`inset` and the logical `inset-block`/`inset-inline` (with `-start`/`-end`) at `auto` (only `position:static` is accepted, so offsets never move a box), `border-image`/`border-image-source:none`, `border-collapse:separate` and `border-spacing` at one or two zero lengths (`0`, `0 0`; table cells already paint separate border boxes that touch without spacing, so `collapse` and non-zero spacing fail `FPDF1202`), `empty-cells:show` (empty cells already paint their background and borders) and `caption-side:top` (no `caption` element is accepted), `offset-path:none`, `offset-rotate`/`offset-anchor:auto` (no box is placed along a motion path), `initial-letter:normal` (no drop cap is drawn) and `text-emphasis-color:currentcolor` (no emphasis mark is painted), `zoom:normal` (or `1`/`100%`), `contain:none`, `content-visibility:visible`, `line-break`/`image-rendering:auto` (and CSS-wide keywords, which compute to it). Normal flow already lays out exactly this, so the declaration is validated and dropped and the PDF bytes equal the undeclared page; common reset rules in stylesheets therefore no longer fail. Every other value (`position:absolute`, `float:left`, `overflow:hidden`, `visibility:hidden`, `z-index:1`, `opacity:0.5`, `box-shadow:0 0 2pt #000`, `transform:rotate(90deg)`, `font-feature-settings:'tnum'`, `font-stretch:condensed`, `zoom:2`, `contain:layout`, `line-break:anywhere`, `background-attachment:fixed`, `container-type:inline-size`, `mask-size:cover`, ...) fails `FPDF1202`; no positioning, floats, clipping, hiding, stacking, transparency, shadows, transforms, filters, OpenType feature or variation-axis selection, optical sizing, aspect adjustment, font width selection, zoom, containment, content skipping, alternative line breaking rules, image interpolation control, background blending or container queries are implemented ([`InitialValueNoOpTests`](../tests/FactsPDF.Tests/InitialValueNoOpTests.cs)) |
| cursor, pointer-events, user-select (and its `-webkit-`/`-moz-`/`-ms-` spellings), resize, -webkit-user-drag, -webkit-touch-callout, -ms-overflow-style, speak, font-synthesis-small-caps, font-synthesis-position, text-decoration-skip-ink, text-decoration-skip (and `-webkit-text-decoration-skip`), quotes | Any single keyword value, on any element: every CSS UI `cursor` keyword (`auto`, `default`, `pointer`, `text`, `not-allowed`, the `*-resize` cursors, ...), `pointer-events` (`auto`, `none` and the SVG keywords), `user-select` (`auto`, `text`, `none`, `contain`, `all`), `resize` (`none`, `both`, `horizontal`, `vertical`, `block`, `inline`), `-webkit-user-drag` (`auto`, `element`, `none`), `-webkit-touch-callout` (`default`, `none`) and `-ms-overflow-style` (`auto`, `none`, `scrollbar`, `-ms-autohiding-scrollbar`) and `speak` (`auto`, `never`, `always` and the CSS 2 aural `none`, `normal`, `spell-out` that icon-font stylesheets write), plus CSS-wide keywords. `text-decoration-skip-ink` accepts only `auto` or `none`, and `font-synthesis-small-caps` and `font-synthesis-position` only `none`: the renderer synthesizes no small-caps or super/subscript face and never breaks an underline around descenders, which is what those values allow; `text-decoration-skip-ink:all` and those longhands at `auto` fail `FPDF1202`; the legacy `text-decoration-skip` (normalize.css 7 and Bootstrap 4 write `-webkit-text-decoration-skip:objects` on links) accepts `none`, `auto` or `objects`, since no image or other atomic inline can sit inside a line, while `ink`, `spaces`, `edges` and other values fail `FPDF1202`; `quotes` accepts `auto`, `none`, `match-parent` or one or more pairs of strings and, unlike the others, is inherited and picks the marks of `q` elements and quote content (a single string and other values fail `FPDF1202`). They only change how a screen reacts to a pointer, a drag, a long press or a scrollbar, or how a screen reader speaks, or ask for nothing the renderer would do, so the declaration is validated and dropped and the PDF bytes equal the undeclared page, except that `resize:none` removes a textarea's grip. `-webkit-user-select`, `-moz-user-select` and `-ms-user-select` are aliases of `user-select`. Cursor images (`url(...)`), unknown keywords, several components and other prefixes (`-o-user-select`) still fail (`FPDF1202`, or `FPDF1201` for unknown names) ([`InteractionOnlyCssTests`](../tests/FactsPDF.Tests/InteractionOnlyCssTests.cs), [`ScreenGestureHintTests`](../tests/FactsPDF.Tests/ScreenGestureHintTests.cs)) |
| font-family | A comma-separated list of family names (one string, or a sequence of identifiers) and generic families, any case, `!important` and CSS-wide keywords, on any element, inherited. Each entry is matched against the families this conversion has: an `@font-face` family, else a family the caller registered (`Faces`, `Family`; CLI `--font-face`, `--font-family`), compared ASCII case-insensitively; a generic family (`serif`, `sans-serif`, `monospace`, `cursive`, `fantasy`, `system-ui`, `math`) uses the registered family the caller mapped it to (`Generic`; CLI `--font-generic`). Unknown names are skipped, as a browser skips families that are not installed; an unmapped generic family ends the list, because a browser always resolves one, and the explicit default chains (`Regular`/`Bold`/`Italic`/`BoldItalic`, or the standard Courier fallback) stand in for it and for the end of every list. Within a family the CSS Fonts 4 matching algorithm picks the face (stretch, then style, then weight); characters the matched faces lack fall back to the default chain of the text's role. No font is ever discovered: without registrations every list falls back to the default chains and the PDF is byte-identical to the page without it. Where the matched face lacks the bold or italic, it is synthesized as Chrome does it unless `font-synthesis` forbids it. A list that is exactly the generic `monospace`, once mapped, takes Chrome's 13px monospace default: a font size that is not an absolute length comes from the 13px row of the keyword table (13px medium, 14px large), and a size without a keyword is scaled by 13/16 when the family becomes monospace and by 16/13 when it stops being monospace (`monospace, monospace` keeps the proportional size, as in browsers); with a configured base size other than 12pt, a size the rule would change fails `FPDF1202`. Empty entries (`Arial,`), a string mixed with identifiers (`'Open' Sans`), lengths, `default` and CSS-wide keywords inside a list fail `FPDF1202` ([font families](font-styles.md#font-families-and-font-face), `FontFamilyMatchingTests`). |
| print-color-adjust; -webkit-print-color-adjust, legacy color-adjust and non-standard background-color-adjust aliases | `exact` or `economy` (and CSS-wide keywords), on any element. `economy` only permits a user agent to adjust colours; the renderer always paints backgrounds, borders and text colours exactly as declared, which both keywords allow, so the declaration is validated and dropped and the PDF bytes equal the undeclared page. Other values fail `FPDF1202`; the deprecated `color-adjust` name and the non-standard `background-color-adjust` name (written by print resets next to both) are aliases with the same values and errors ([`PrintColorAdjustTests`](../tests/FactsPDF.Tests/PrintColorAdjustTests.cs)) |
| tab-size; -moz-tab-size alias | A non-negative number of spaces or a non-negative length (`px`, `pt`, `pc`, `in`, `cm`, `mm`, `q`, `em`, `rem`, `ex`, `ch`), and CSS-wide keywords, on any element. No tab stop reaches the page (collapsed tabs become spaces; preserved tabs fail `FPDF1305`), so the declaration is validated and dropped and the PDF bytes equal the undeclared page. Negative values, percentages, other units, keywords, strings, functions and multiple components fail `FPDF1202` ([`TabSizeTests`](../tests/FactsPDF.Tests/TabSizeTests.cs)) |
| font-kerning; text-rendering | Inherited text properties, a single keyword (and CSS-wide keywords) on any element, that switch Chrome's default shaping ([kerning and ligatures](feature-notes.md#kerning-and-default-ligatures)): `font-kerning:auto` and `normal` kern with the font's GPOS `kern` pairs (or its legacy `kern` table when it has no GPOS), `none` does not, and the `font` shorthand resets it to `auto`; `text-rendering:optimizeSpeed` turns the default ligatures (`liga`, `clig`, `calt`) off and keeps kerning, while `auto`, `optimizeLegibility` and `geometricPrecision` change nothing. A font without layout tables renders byte-identically under every keyword. Other values fail `FPDF1202` ([`KerningTests`](../tests/FactsPDF.Tests/KerningTests.cs), [`FontSmoothingHintTests`](../tests/FactsPDF.Tests/FontSmoothingHintTests.cs)) |
| -webkit-font-smoothing; -moz-osx-font-smoothing | A single keyword (and CSS-wide keywords), on any element: `auto`, `none`, `antialiased`, `subpixel-antialiased`; `auto`, `grayscale`. They only steer a screen rasteriser; a PDF stores glyph outlines and the viewer chooses anti-aliasing and hinting, so the declaration is validated and dropped and the PDF bytes equal the undeclared page. Other values fail `FPDF1202`; `font-smooth` and other prefixed text properties fail `FPDF1201` ([`FontSmoothingHintTests`](../tests/FactsPDF.Tests/FontSmoothingHintTests.cs)) |
| text-size-adjust; -webkit-, -ms- and -moz-text-size-adjust aliases | `auto`, `none` or a non-negative percentage (and CSS-wide keywords), on any element. It only controls mobile browsers' automatic font inflation, which never applies to a PDF page, so the declaration is validated and dropped and the PDF bytes equal the undeclared page. Other values fail `FPDF1202`; other prefixes such as `-ms-text-size-adjust` fail `FPDF1201` ([`TextSizeAdjustTests`](../tests/FactsPDF.Tests/TextSizeAdjustTests.cs)) |
| appearance; -webkit-appearance and -moz-appearance aliases | A single CSS UI 4 keyword (`none`, `auto`, `base`, `menulist-button`, `textfield` or a compat value such as `button`, `checkbox`, `menulist`) and CSS-wide keywords, on any element. It only switches native form-control styling, so on every other element the declaration is validated and dropped (PDF bytes equal the undeclared page); the compat keywords, `menulist-button` and `textfield` keep a control's native look. `none` cascades and paints the control as a CSS box ([form controls](feature-notes.md#form-controls-button-text-fields-checkboxes-radio-buttons-select-textarea-meter-and-progress-source-only), `StyledControlTests.cs`); on a `meter` or `progress` it fails `FPDF1201`. The `-moz-` spelling is validated and never counts, as in Chrome. `base`, or `var()`, in a rule whose subject can be a control makes a page with a form control fail `FPDF1201`. Other values fail `FPDF1202`; other prefixes fail `FPDF1201` ([`AppearanceTests`](../tests/FactsPDF.Tests/AppearanceTests.cs)) |
| backface-visibility; -webkit-backface-visibility alias; touch-action | `visible` or `hidden`; one `touch-action` keyword (`auto`, `none`, `manipulation`, `pan-x`, `pan-y`, `pan-left`, `pan-right`, `pan-up`, `pan-down`, `pinch-zoom`); CSS-wide keywords; on any element. A back face only shows under a 3D transform (one that turns the back face to the viewer fails `FPDF1201`) and touch gestures never reach a PDF, so the declaration is validated and dropped (PDF bytes equal the undeclared page). Combined `touch-action` values such as `pan-x pan-y` and other values fail `FPDF1202`; other prefixes fail `FPDF1201` ([`BackfaceTouchActionTests`](../tests/FactsPDF.Tests/BackfaceTouchActionTests.cs)) |
| will-change | `auto`, or a comma-separated list of feature names such as `transform, opacity`, `scroll-position` or `contents` (and CSS-wide keywords), on any element. It only tells a browser compositor what is about to animate; a written PDF page never changes, so the declaration is validated and dropped (PDF bytes equal the undeclared page). One effect remains in Chrome: a hint that names `transform`, `translate`, `rotate`, `scale`, `perspective`, `filter`, `backdrop-filter`, `contain`, `offset-path`, `transform-style` or `position` (also with `-webkit-`) makes its box the containing block of the positioned boxes inside it. That is not laid out, so a `position:absolute` or `position:fixed` box inside a box with such a hint fails `FPDF1202`; the hint on the positioned box itself, or on a box beside it, changes nothing. `none`, `auto` inside a list, CSS-wide keywords inside a list, space-separated or empty entries and non-identifiers fail `FPDF1202` ([`WillChangeTests`](../tests/FactsPDF.Tests/WillChangeTests.cs)) |
| transform-origin (also `-webkit-`) | One or two positions (`left`, `center`, `right`, `top`, `bottom`, a length, a percentage or `0`; a vertical keyword first is followed by a horizontal one) and an optional third length, or a CSS-wide keyword, on any element. On a box without a transform the origin changes nothing (PDF bytes equal the undeclared page); on a transformed report box it is the pivot (see [paint effects](#paint-effects-opacity-transform-and-box-shadow)); viewport units resolve against the page area and `ex`, `ch`, `lh` and `rlh` against the element's font in any position of the value. Two horizontal or two vertical keywords, a length after a vertical keyword, bare non-zero numbers, angles, a percentage or keyword as the third value, four values, commas and functions fail `FPDF1202` ([`TransformOriginTests`](../tests/FactsPDF.Tests/TransformOriginTests.cs)) |
| transition; transition-property, transition-duration, transition-timing-function, transition-delay, transition-behavior; `-webkit-` aliases of the first five | A comma-separated list of transitions (CSS Transitions 1/2): per layer at most one property name (`none` only in a single layer), a duration and a delay in `s`/`ms` (duration non-negative), one easing (`ease`, `linear`, `ease-in`, `ease-out`, `ease-in-out`, `step-start`, `step-end`, `cubic-bezier()` with x in 0–1, `steps(n[, position])`) and `normal`/`allow-discrete`; each longhand takes a list of its own values; CSS-wide keywords alone; on any element. A transition only animates a change of computed value on screen and a written PDF page is never restyled, so the declaration is validated and dropped (PDF bytes equal the undeclared page). `linear()` easing (two or more stops, each a number with up to two percentages) is accepted. Malformed lists, unitless or non-time durations, math functions in a time, CSS-wide keywords, `revert` and `default` inside a list fail `FPDF1202`. |
| animation; animation-name, animation-duration, animation-timing-function, animation-delay, animation-iteration-count, animation-direction, animation-fill-mode, animation-play-state; their `-webkit-` aliases | A comma-separated list of animations (CSS Animations 1): per layer at most one keyframes name (identifier or string), a duration and a delay in `s`/`ms` (duration non-negative or `auto`), one easing (as for `transition`), one iteration count (`infinite` or a non-negative number), one direction, one fill mode and one play state; each longhand takes a list of its own values; CSS-wide keywords alone; on any element. A written PDF page shows an animation at time zero, so the longhands cascade and an animation that names a `@keyframes` rule shows its first or last keyframe ([Animations at print time](#animations-at-print-time)); with no matching keyframes the PDF bytes equal the undeclared page. Malformed lists, two names in one layer, negative durations or counts, `linear()` easing and CSS-wide keywords, `revert` or `default` inside a list fail `FPDF1202`. |
| scroll-behavior; overscroll-behavior, overscroll-behavior-x, overscroll-behavior-y, overscroll-behavior-inline, overscroll-behavior-block; overflow-anchor; -webkit-overflow-scrolling; scrollbar-width | One keyword (and CSS-wide keywords), on any element: `scroll-behavior` `auto` or `smooth`; each `overscroll-behavior` name `auto`, `contain` or `none` (the shorthand takes one keyword, not an x/y pair); `overflow-anchor` `auto` or `none`; `-webkit-overflow-scrolling` `auto` or `touch`; `scrollbar-width` `auto`, `thin` or `none`. They only steer a scroll container, and a PDF page never scrolls (`overflow` accepts only `visible`), so the declaration is validated and dropped. Other values, including lengths and two-value forms, fail `FPDF1202`; other prefixes still fail `FPDF1201` (`ScrollOnlyPropertyTests.cs`). |
| scroll-snap-type, scroll-snap-align, scroll-snap-stop | On any element: `scroll-snap-type` `none` or an axis (`x`, `y`, `block`, `inline`, `both`) optionally followed by `mandatory` or `proximity`; `scroll-snap-align` one or two of `none`, `start`, `end`, `center`; `scroll-snap-stop` `normal` or `always`; CSS-wide keywords too. Snapping only steers where a scroll container comes to rest, and a PDF page never scrolls, so the declaration is validated and dropped. Other values and orders fail `FPDF1202` (`ScrollOnlyPropertyTests.cs`). |
| scroll-margin (and -top, -right, -bottom, -left, -inline, -block, -inline-start, -inline-end, -block-start, -block-end); scroll-padding (and the same ten longhands) | On any element: `scroll-margin*` one length each (any sign; `px`, `pt`, `pc`, `in`, `cm`, `mm`, `q`, `em`, `rem`, `ex`, `ch`, `vh`, `vw`, `vmin`, `vmax`, or `0`), `scroll-padding*` `auto` or a non-negative length or percentage each; the shorthands take one to four components, the `-inline`/`-block` pairs one or two, every side one; CSS-wide keywords too. They only offset a scroll-into-view target, and a PDF page is never scrolled to an anchor, so the declaration is validated and dropped and the PDF bytes equal the undeclared page. `auto` or percentages for `scroll-margin*`, negative padding, non-zero bare numbers, functions such as `calc()` and too many components fail `FPDF1202` (`ScrollOnlyPropertyTests.cs`). |
| caret-color; accent-color; -webkit-tap-highlight-color; scrollbar-color; scrollbar-gutter | On any element (and CSS-wide keywords): `caret-color` and `accent-color` `auto` or one colour; `-webkit-tap-highlight-color` one colour; `scrollbar-color` `auto` or two colours (thumb, track); `scrollbar-gutter` `auto`, `stable` or `stable both-edges`. A colour is a named colour, `transparent`, `currentColor`, `#rgb`/`#rgba`/`#rrggbb`/`#rrggbbaa`, or `rgb()`/`rgba()`/`hsl()`/`hsla()` of three or four numbers, percentages or angles; alpha is allowed because nothing is painted. They only style a text caret, native form controls, the WebKit tap flash and scrollbars, so the declaration is validated and dropped; an `accent-color` other than `auto` (or one written with `var()`) would recolour a checked checkbox or radio button or a progress bar's value, so a page with one and a checked checkbox, radio button or `progress` fails `FPDF1201` (`FormControlTests.cs`, `SelectTextareaGaugeTests.cs`). Other values fail `FPDF1202`; other prefixes fail `FPDF1201` (`UiColourPropertyTests.cs`). |
| color-scheme; forced-color-adjust | On any element (and CSS-wide keywords): `color-scheme` `normal`, or one or more scheme names (`light`, `dark` or custom identifiers) with at most one `only` first or last; `forced-color-adjust` `auto`, `none` or `preserve-parent-color`. They only let a browser pick dark user-agent defaults or opt out of a forced high-contrast palette; a PDF page has no forced scheme and paints every colour as declared, so `forced-color-adjust` and a `color-scheme` that resolves to light (a list naming light, `normal`) are validated and dropped (PDF bytes equal the undeclared page). A `color-scheme` that resolves to dark (names `dark` and not `light`) on the root (`html`, `:root`, the html style attribute) prints Chrome's dark scheme (canvas #121212, white default text, `#9e9eff` links; see feature notes) and fails `FPDF1202` on any other element. `normal`, `only` or CSS-wide keywords inside a list, commas and other values fail `FPDF1202` ([`ColorSchemeHintTests`](../tests/FactsPDF.Tests/ColorSchemeHintTests.cs)) |

These properties also accept `inherit`, `initial`, `unset` and `!important`. Paragraph-only breaks and text styles remain inapplicable on containers/spans, even for losing declarations; report-panel margins are a separate bounded exception. Styling `br` is unsupported; a matching declaration errors, except `orphans`/`widows` (validated and dropped: a `br` has no line box of its own). Head/title metadata remains non-rendering and does not acquire presentation from stylesheet rules. Inline styling of metadata is still rejected.

This engine's bounded `text-indent` does **not** implement negative/hanging indentation, `each-line`, `hanging`, `calc()`, inline spans, direct table-cell paragraph declarations or arbitrary container declarations. Ordinary report containers and the document root may now declare inherited text-indent; a flat fixed-column cell paragraph can inherit it and position real PDF glyphs. It affects first-line wrapping and text placement, not painted box geometry; the scoped CSS cascade and wide-keyword resolution remain in effect.

The original stylesheet increment and later box-layout increments are distinct; current block width/padding/paint scope is documented in [development](development.md), and C1 style selection in [font styles](font-styles.md). Selectors alone do not make new layout features available. Width/height, padding, borders, background fills, flex/grid, tables, images and font-family/@font-face are not added by this increment. Unsupported properties or values fail explicitly even in an unmatched selector. In strict mode (the default) that deliberately differs from browser CSS error recovery; [non-strict mode](#strict-and-non-strict-css) recovers from CSS that is invalid per the specifications as a browser does, but still fails on valid CSS outside the documented subset.

## Current-source inside/outside list marker placement

The supported `ol`, `ul` and `li` report lists accept `list-style-position:outside` (default) and `inside`. For inside, the measured, searchable ordinal or vector bullet is placed at the first line's inline start, with the marker box (text and suffix space, or symbol, gap and 1em) reserved before content. The next wrapped line returns to the normal text edge, including when continuation falls on a new PDF page. Outside, the marker box ends at the item's border-box left edge ([Chrome's geometry](lists.md#markers-counter-styles-and-marker-as-chrome-prints-them-c13)). The list marker's actual font, inherited text colour and size remain in force; the item's `text-transform` does not apply to it (Chrome's `::marker` has `text-transform:none`).

`list-style` supports one known marker type, one position keyword, or two tokens combining a supported marker type and `inside`/`outside` in either order (for example `list-style:upper-roman inside`). An omitted type resets to `disc`; an omitted position resets to `outside`, even on `ol`. A single `inherit`/`initial`/`unset` resets both longhands. Independent longhand winners participate in ordinary stylesheet/inline cascade and `!important`; both properties inherit through supported list ancestry, while initial/unset for position resolve to outside/parent respectively. Direct `li` overrides are permitted. Numbered lists retain bounded `start`, `value` and `reversed` semantics.

`list-style-type` and `list-style-position` are inherited, so they are also accepted on block containers (`div`, `section`, `body`, paragraphs ...), where they reach the lists below: an `ul` or `ol` keeps its own user-agent marker type (Chrome 158 prints discs for `list-style-type:square` on the `div`) unless it says `inherit`, while the position is inherited; on inline text, `br`, `img`, `svg`, `hr` and `col`, which hold no list, the validated value is dropped (`*{list-style:none}` renders), and on table parts it still fails `FPDF1201` (`HeadAndVoidElementStyleTests.cs`).

No `list-style-image`, multi-symbol `@counter-style` systems, inline list items, general layout modes, RTL/vertical writing or full CSS Lists conformance. Unsupported combinations and bad values, including in unmatched CSS, reject explicitly with FPDF1201/FPDF1202 rather than silently ignoring terms. The original output file is protected on error.

Evidence: `tests/FactsPDF.Tests/ListMarkerPositionTests.cs`, `examples/report-list-marker-inside.html`, an independently authored explicit-longhand oracle, an outside-control PDF, and `scripts/verify_native_feature_paths.py` (Native AOT/qpdf/Poppler positional witness and negative recovery).

## Current-source bounded list marker types

An `ol`, `ul`, or direct `li` may specify one CSS
`list-style-type` keyword or string; the full list of predefined styles,
their fallbacks and Chrome's marker geometry are in the
[list contract](lists.md#markers-counter-styles-and-marker-as-chrome-prints-them-c13),
which supersedes the older bounded statements in this section. Defaults remain `ol` decimal and `ul` solid disc,
with no byte change for an unstyled existing list. CSS-wide
`inherit`/`unset` read the computed parent kind; `initial`
resolves to disc. An explicit nested list overrides the enclosing
list's kind by its own default unless it asks for inheritance. List
items inherit the parent kind, and individual item overrides do not
renumber later siblings. The existing specificity, source order,
inline origin and `!important` cascade apply. Even unmatched
or losing declarations must have an accepted value.

The marker is part of actual PDF layout, not just an accepted CSS
token: decimal/alphabetic/Roman glyphs use the item's caller-supplied
TrueType role or built-in Courier with fallback, measured width and
tracking. The marker gutter reserves each list's widest text marker;
the list's body X, line wrapping and page continuation are accordingly
computed. A marker occurs only once alongside its first body line,
including continued items; `disc` remains the original filled vector
circle, `circle` draws a hollow stroked outline without painting over
any underlying background, and `square` paints a solid vector box.
Each uses the same list gutter, item colour, pagination and display-command
budget. The default disc PDF bytes are unchanged. `none` removes the marker and paint command but leaves
the list-item's ordinary content/gutter geometry intact.
Alphabetic labels continue after `z` as `aa`; Roman notation is
subtractive up to 3999, and larger ordinals print in decimal as in Chrome. Missing requested-font marker glyphs fail
with the existing FPDF1504/1507 paths rather than being substituted.

This is not full CSS Lists: the shorthand and position are limited
to the bounded grammar above; images, duplicate position/type
tokens and non-list targets remain unsupported and rejected. Invalid values reject FPDF1202,
invalid target elements FPDF1201, and failed output leaves an
existing PDF unchanged. Bounded HTML `ol start`/`li value` numbering
is documented in the current [list contract](lists.md). No new
fonts/platforms are implied. Earlier marker-type source implementation
`e137e523264d1250702656ee1968c5ff2f61e8fe` (initial list types),
`7665f2fbafa34e14f9d792e7e7728d67f268e0e3` (circle/square shapes),
with an [80-item Native AOT report](../examples/report-list-vector-shapes.html);
actual first-use evidence requires final CI/independent code review
on the completed PR head. See [list contract](lists.md),
[74-entry example](../examples/report-list-marker-styles.html),
`tests/FactsPDF.Tests/ListMarkerStyleTests.cs` and
`scripts/verify_lists.py`. Historical private binaries are unchanged.

## Current-source font-relative report text spacing

Controlled report templates can use `text-indent:0.4em`,
`letter-spacing:0.1em` and `word-spacing:0.15rem` alongside existing
fixed print lengths. `em` resolves against the **declaring element's final
computed font-size** after stylesheet cascade, even if a later or
higher-priority font-size declaration wins. `rem` uses the computed
`html` font-size. On `html` itself, spacing `rem` uses its
newly computed font-size; a document without `html` uses
the writer's base font size. Inherited spacing stays fixed in points rather
than recomputing on each child. A child's explicit declaration uses its
own newly computed font.

Actual PDF glyph advances, U+0020 word-gap `TJ` commands,
first-line inset, wrapping, alignment, decoration width and pagination
reflect those lengths. `normal` and zero preserve legacy PDF bytes.
Letter/word spacing remains **0–24pt after computation**;
indentation retains its nonnegative box-length limit and first-word-fit
`FPDF1302`. Invalid values fail before replacing a pre-existing output.
Percentage text-indent continues to use actual paragraph content width;
negative/percent letter/word spacing, `calc()`, hanging indentation,
indent on inline elements/containers/table-cell paragraphs, and browser
text shaping are unsupported. This is a bounded CSS Text increment,
not full relative-unit support for borders, table/image sizing, or
arbitrary browser stylesheets.

The [72-entry native report](../examples/report-relative-text-spacing.html),
[independently authored point oracle](../examples/report-relative-text-spacing-oracle.html),
`FontRelativeTextSpacingTests.cs` and Native AOT stylesheet verifier
exercise actual PDF parity, searchable text, pagination, TrueType glyphs
and target-preserving rejection. Source code, passing CI and independent
review remain distinct from an installable candidate, customer grant
or human PDF approval.

## Current-source soft-wrapped report justification

`text-align:justify` is an opt-in left-to-right report-text layout mode.
On each **automatically word-wrapped** line except the final or an explicit
`<br>` break, the remaining measured content width is divided evenly
across retained, collapsed U+0020 word spaces. Existing `word-spacing`
is included first. Indented first lines use their reduced actual content
width. The PDF emits the additional spacing using the existing Courier/CID
TrueType `TJ` path; actual glyph placement and text decoration widths
follow the expanded advances. The behavior continues across pages.
`left`, `center` and `right` retain their existing behavior and
default output remains byte-identical.

An unwrapped or `white-space:nowrap` line, explicit break, final
paragraph line or a line without retained spaces does not expand.
Explicit `text-align:justify` on inline spans rejects with `FPDF1201`;
inherited container alignment applies to the actual paragraph.
Unsupported `start`, `end`, `justify-all`, RTL and CJK
inter-character justification are not provided. Invalid values fail
`FPDF1202`, and overwide text retains its `FPDF1302` protection
of the existing target. This is not full browser CSS Text conformance.

## Current-source bounded word-spacing

`word-spacing:0.01in` (equal to `0.72pt`) is supported on report
paragraphs, headings and inline spans, including inherited and CSS-wide
computed values. HTML whitespace still collapses to one U+0020 between words;
only that retained space gains a fixed nonnegative extra advance, from zero
through 24pt. Glyph measurement, word wrapping, first-line indentation,
alignment, text-decoration widths and pagination use the same value.

Both Courier and embedded CID TrueType PDFs place word gaps using a
`TJ` displacement after the encoded space. PDF `Tw` alone does not apply
reliably to multibyte CID space codes. `normal` and all accepted zero values
preserve byte-identical prior text drawing commands. The actual printable
service report exercises this CSS through Linux Native AOT.

Negative word spacing narrows each word gap, as in Chrome, and `calc()`
resolves like any length. This is not general browser CSS Text: percentages
(invalid in Chrome), Unicode word segmentation, text shaping
and arbitrary whitespace preservation remain unsupported. Invalid values
fail with `FPDF1202`, an unbreakable overwide segment with `FPDF1302`;
both preserve the existing output.

## Current-source bounded letter-spacing

`letter-spacing:0.75pt` and positive `px/mm/cm/in` print lengths (up to 24pt)
on supported report paragraphs/headings, container-inherited text and inline
spans increase the PDF character advance. Each text run emits the matching
PDF `Tc` text-state command for both built-in ASCII Courier and the explicitly
supplied CID TrueType fonts. Since `Tc` persists across PDF text objects, a
transition back to zero emits an explicit `0 Tc` while documents with no
tracking preserve the old byte path. The same spacing is counted during word measurement,
normal/nowrap overflow checks, alignment, paragraph pagination and decoration
widths. No external font or browser layout is inferred. CJK fallback glyph
selection and content bytes are unchanged. Ordered list markers that inherit
tracking reserve their actual wider glyph advances in the list gutter, so
numbered markers do not intrude into adjacent list-item text.

`normal`, `0` and `0pt` are zero spacing and preserve the prior byte path.
CSS cascade, `!important`, `inherit`, `initial` and `unset` select the
computed fixed point spacing; nonnegative units remain fixed through children.
Negative tracking, percentages, `calc()`, and computed values above 24pt return
`FPDF1202` without altering the destination. This is fixed-positive tracking
for controlled reports, **not** full CSS Text letter-spacing, complex shaping,
kerning or word-spacing. The real printable report tracks an invoice reference
and the native oracle checks unit equivalence, actual `Tc` paint and recovery.

## Current-source nonwrapping report labels

For controlled report headings, totals and invoice references, `white-space:nowrap`
on an explicit `p` or `h1`–`h6` prevents automatic breaks at spaces and at the
existing CJK opportunities. The property operates in actual glyph-based PDF
line construction, not just CSS parsing. Whitespace is still collapsed as in
the existing normal text mode. An explicit HTML `<br>` still ends a line;
that line can continue onto another page using the ordinary pagination rules.

```html
<p style="white-space:nowrap">Reference: INV-2026-1042</p>
```

A normal wrapped paragraph and a `nowrap` paragraph with identical content
produce identical PDF bytes when the content fits on one line. If any forced-break
segment is wider than its actual containing content width, conversion raises
`FPDF1302` and preserves any existing destination, rather than clipping,
shrinking or silently inserting an automatic break. The same strict behaviour
applies to explicitly sized and nested report blocks. The current scope is
**actual paragraph/heading text only**, including text inheriting a mode
from an ordinary report container, `html` or `body`: explicit declaration on a
`span`, list/table structural element or image is rejected with `FPDF1201`. A paragraph inside a table cell still uses its actual cell width
and will fail when an unbreakable label does not fit. `break-spaces`,
other `word-break` values, Unicode grapheme shaping and non-breaking span fragments remain unsupported; `pre-line`
retains breaks but collapses spaces, `pre-wrap` preserves spaces with soft
wrapping, and `pre` preserves spaces/newlines without soft wrapping. Full CSS
Text conformance is not implemented. Unsupported values are
`FPDF1202` errors, including unmatched stylesheet declarations. Supported
CSS-wide `inherit`, `initial`, `unset`, precedence and `!important`
remain explicit; normal/default output does not change. See
`WhiteSpaceNowrapTests.cs` and the actual Native AOT verification in
`scripts/verify_stylesheets.py`.

This is a current-source feature, not an installable release or a promise to
accept arbitrary browser stylesheet content.

## Current-source background shorthand

The `background` shorthand takes one supported colour, `none`, or a colour together with a
[linear gradient](#linear-gradient-backgrounds) or an [image](#background-images) and its placement, in any order. For example,
`<div style="background:#cee8fb">Summary</div>` is byte-for-byte equivalent
to the same element with `background-color:#cee8fb`. It accepts the same
`#rgb` / `#rrggbb`, documented colour names, `transparent` and
`inherit` / `initial` / `unset` keywords, plus a single `none`, which resets the
fill like `transparent` (`background-color: none` still fails). Normal selector precedence,
`!important`, non-inheritance, element applicability and existing background
painting/fragmentation apply identically.

Several layers still fail `FPDF1202`. A malformed or unsupported declaration
leaves existing output files intact.

## Linear gradient backgrounds

`background-image` and `background` accept one `linear-gradient()` or the older
`-webkit-linear-gradient()` on every box that paints a background: panels, paragraphs, lists, tables,
cells and inline boxes. The gradient is a PDF axial shading, so it stays sharp at any zoom, and it is
drawn as Chrome prints it:

- The direction is an angle or `to` a side or corner. A stop has zero, one or two positions, as lengths
  or percentages, in any supported colour and with `currentColor`; at most 64 stops.
- Colours are mixed premultiplied, so a fade to `transparent` does not turn grey. Stops of different
  opacity use a PDF soft mask.
- The image is as large as the padding box and repeats under the border, which shows through a
  translucent, dashed or dotted one. `background-clip`, `border-radius` and `opacity` apply.
- `background-size`, `-position` and `-repeat` are accepted when the image still fills the box: `auto`,
  `cover`, `contain` or `100%`, any percentage position, `repeat` or `no-repeat`.

Refused with `FPDF1202`: `radial-`, `conic-` and `repeating-` gradients, colour hints, `in <colour space>`
and stops in `lab()`, `oklch()` and similar functions, which Chrome mixes in another colour space; a
gradient sized, moved or repeated along one axis; several layers; `fixed`; `currentColor` on inline
text when the page has `::first-line` rules. Refused with `FPDF1201`: a
gradient on `html`, `body`, rows, row groups, columns and pseudo-elements, and one
inherited by `background-image:inherit`. A gradient that is not horizontal on a box that continues on
another page fails `FPDF1302`, because its line depends on the height of the whole box. Pinned by
`LinearGradientTests`.

## Background images

`background-image` and `background` accept one `url()` on the same boxes as a gradient. It names a PNG or
JPEG image supplied by the caller (`--image`, `WithImage`), or is a `data:` URL; nothing is downloaded. The
image is placed as Chrome prints it:

- `background-size` takes `auto`, `cover`, `contain`, lengths and percentages; `background-position` takes
  keywords, lengths and percentages, also from the right and bottom; `background-repeat` takes every keyword,
  one for both axes or one each, with `space` and `round`.
- The image is placed by the padding box and cut at `background-clip`, along `border-radius` too; its tiles
  run under the border.
- A single image is painted between whole pixels: its visible part is stretched to the nearest ones. Tiles
  that repeat keep their fractional size.

An image that was not supplied fails `FPDF1604` when a matching element uses it. Refused with `FPDF1202`:
an SVG image, a path or web address, several layers, `fixed`, and `inherit` for the size, position or
repetition. Refused with `FPDF1201`: an image on `html`, `body`, rows, row groups, columns and
pseudo-elements, and one inherited by `background-image:inherit`. A box that continues on another page or
line fails `FPDF1302`; more than 10,000 tiles in one box fail `FPDF1401`. Pinned by `BackgroundImageTests`.

## Current-source opaque RGB colours for reports

Supported text, background and solid-border colour declarations now accept
`rgb(35, 68, 107)`, `rgb(35 68 107)` or `rgba(35,68,107,1)`. The
channel values are **integers 0–255**. As in CSS Color 4, `rgba()`/`hsla()`
are aliases of `rgb()`/`hsl()`: the comma form takes an optional fourth alpha
and the space form an optional `/ alpha` (`rgb(35 68 107 / 1)`,
`hsl(210 50% 40% / 100%)`); alpha must be **exactly 1 or 100%**. These opaque values are lowered
to the matching `#rrggbb` colour before normal CSS cascade, box painting and
PDF serialization. For the same computed colour and declarations, PDF bytes
and page-fragment painting match the existing hex path. This applies to
`color`, `background`/`background-color`, `border-color` and its four
longhands, and solid `border` and per-side shorthands.

Alpha other than 1 paints with PDF constant alpha, as described in
[translucent colours](#translucent-colours). Fractional numeric RGB channels,
gradients, colour mixing and nested `calc()` are
rejected with `FPDF1202`. Rejected conversions preserve existing outputs;
no CSS color-scheme, new colour spaces or implicit image loading is added.
See `OpaqueRgbCssTests.cs` and the real Linux Native AOT run of
`examples/report-print-spacing.html` with an independent hex projection.
This is a source-preview feature, not a public release or general CSS colour
conformance statement.

## Translucent colours

Every colour FactsPDF paints accepts alpha: `color`, `background` and
`background-color`, `border-color` and the border shorthands (solid, dashed,
dotted and rounded), `outline-color`, `text-decoration-color` and the list
markers that follow the text colour. The accepted spellings are:

- `rgba()`/`rgb()` and `hsla()`/`hsl()` with a comma alpha or a space-form
  `/ alpha`, the alpha being a number or a percentage
  (`rgba(164, 176, 195, 0.2)`, `rgb(35 68 107 / 50%)`, `hsl(210 50% 40% / .25)`);
- `#rgba` and `#rrggbbaa` (`#23446b80`, `#abc8`);
- `transparent`, now also for `color`, `text-decoration-color` and
  `outline-color`.

As in CSS, alpha is clamped to 0–1. It is then rounded to one byte (n/255) the
way Chrome's renderer rounds paint alpha, so `rgba(35,68,107,0.5)`,
`rgb(35 68 107 / 50%)` and `#23446b80` produce identical PDF bytes.

Each translucent paint is enclosed in `q`/`Q` and selects a constant-alpha
graphics state, `/Ann gs`, where `nn` is the alpha byte in hex. The page's
`/Resources` declare each alpha the page uses once, inline, as
`/ExtGState << /A80 << /CA 0.502 /ca 0.502 >> >>` (`/CA` for strokes, `/ca` for
fills). The colour therefore composites over whatever is already painted
below it (backgrounds, borders, images, text), as in Chrome. Within one box the
background is painted first and the border edges, which never overlap, over it.

- **Alpha 1** (`rgba(…,1)`, `/ 100%`, `#…ff`, or an alpha that rounds to 255
  such as `0.999` or `2`) produces exactly the bytes of the opaque colour, and
  a page without translucent colours has no `/ExtGState` entry, so existing
  PDFs are byte-identical.
- **Alpha 0** (`transparent`, `rgba(…,0)`, `#…00`, or an alpha that rounds to 0)
  paints nothing and adds no graphics state: no background rectangle, border
  stroke, outline, decoration or marker, and no glyphs for text. The text keeps
  its place in layout, and its own `text-decoration-color` still paints. A
  zero-alpha background on inline text is dropped like `background:transparent`.
- A translucent text run is enclosed in `q`/`Q` too, which also restores the
  character spacing (`Tc`); the next run sets its own tracking again.

Blend modes and colour management are not implemented (`opacity` is
covered under [paint effects](#paint-effects-opacity-transform-and-box-shadow)); malformed alpha fails `FPDF1202`, as does alpha written as `none` or with a unit
(`rgba(1,2,3,none)`, `rgb(1 2 3 / 1px)`). FactsPDF has no PDF/A or other
output mode that forbids transparency. Page furniture colours remain opaque
`#rrggbb`. See `TranslucentColourTests.cs`.

## Paint effects: opacity, transform and box-shadow

`opacity`, `transform` (and its `-webkit-`, `-moz-`, `-ms-`, `-o-` spellings), `transform-origin`
(and `-webkit-`) and `box-shadow` (and `-webkit-`, `-moz-`) paint on report panels (`div`,
`section`, `article`, `header`, `footer`, `main`, `nav`, `aside`, `hgroup`, `search`, `blockquote`,
`figure`, `figcaption`, `address`, `dl`, `dt`, `dd`), paragraphs (`p`, `pre`) and headings outside
lists and tables, as Chrome prints them ([`PaintEffectTests`](../tests/FactsPDF.Tests/PaintEffectTests.cs)).
None is inherited.

- **Stacking contexts.** A box with `opacity` below 1 or any `transform` other than `none` (even
  an identity such as `translateZ(0)`) is a stacking context with `z-index:auto`: it paints after
  all the in-flow content around it, in tree order (CSS 2 Appendix E, step 8), so it covers the
  background of a later sibling it overlaps. Its own content paints inside it in the usual order.
- **opacity** is a number or percentage, clamped to 0–1, quantised to a byte as Chrome's PDF
  backend stores a layer's alpha. Below an opaque byte the box and everything it holds is a PDF
  transparency group (a form XObject with `/Group << /S /Transparency >>`) painted with a
  constant-alpha ExtGState, so overlapping text and backgrounds inside it fade as one image, not
  one by one. `opacity:0` paints the group at alpha 0. A box that spans pages is one group per page.
- **transform** takes `matrix()`, `matrix3d()`, `translate()`, `translateX/Y/Z()`, `translate3d()`,
  `scale()`, `scaleX/Y/Z()`, `scale3d()` (numbers or percentages), `rotate()`, `rotateX/Y/Z()`,
  `rotate3d()`, `skew()`, `skewX/Y()` and `perspective()`, with lengths in `px`, `pt`, `pc`, `in`,
  `cm`, `mm`, `q`, `em` or `rem`, percentages of the border box for translations and angles in
  `deg`, `grad`, `rad` or `turn`. The list composes about `transform-origin` (initial `50% 50%` of
  the border box) and is written as one `cm`. A 3D transform is flattened as Chrome prints it
  without perspective: the orthographic projection onto the page (`rotateX(60deg)` prints like
  `scaleY(.5)`). A transform that collapses the box (`scale(0)`, `rotateY(90deg)`) paints nothing.
  Layout is unchanged: the box keeps its place in the flow.
  The individual **translate** (`one to three lengths/percentages`) and **scale** (`one to three
  numbers/percentages`) properties feed the same effect and compose before the transform list in the
  order translate, then scale, then transform. Unitless `calc()` results are numbers for `scale` and an
  identity translate/scale paints as absent.
- **transform-origin** keeps its accepted values on every element; it moves the pivot of a
  transformed box (`em`, `rem`, print lengths and percentages); `ex`, `ch` and viewport units fail
  `FPDF1202` only on a box that also has a transform.
- **box-shadow** takes `none` or a comma-separated list of layers: optional `inset`, two to four
  lengths (x, y, blur, spread) and a colour (default `currentColor`, translucent colours keep their
  alpha). An outer shadow is the border box moved by the offsets and grown by the spread, painted
  only outside the border box, under the background; an inset shadow fills the padding box outside
  the padding box moved by the offsets and shrunk by the spread, over the background and under the
  border. The first layer is on top. A fully transparent layer paints nothing. An outer shadow with
  a blur radius is blurred as Chrome prints it: a standard deviation of half the radius, applied at
  300 dpi by a Gaussian below two pixels of deviation and by three box filters above. It is one
  one-pixel PDF image of the colour with a grey soft mask (`PdfShadowBlur`); shadows of the same
  size and blur share the mask. Under an opaque background the blurred shadow is not cut out at the
  border box, as in Chrome. A shadow that spills into the page margins is cut at the page area, as is all
  other paint except text. A blurred inset shadow is drawn the same way: Chrome blurs a frame that ends
  a little under half the blur radius outside the padding box, so the shadow is lighter at the edge
  of the box than halfway. The shadow of a box with `border-radius` has the box's corners grown by the
  spread; a radius smaller than the spread grows by less, and a square corner stays square. `box-shadow:inherit` takes the parent's layers with `currentColor` resolved
  against the child's own colour.

These fail explicitly: any of the four on inline text, list items, table parts,
`::before`/`::after` or inside lists and tables (images take a shadow and an opacity,
see [images](images.md#inline-images-in-line-boxes); an `hr` that paints only a background colour or only
borders takes an opacity), when the declaration wins the cascade, except a shadow without a visible colour and the initial value (or `inherit` of an
initial parent value, or any `transform-origin`), which is dropped (`FPDF1201`; inline boxes need
the inline box model); `opacity` below 1 or a transform inside a flex or grid item (`FPDF1201`); an
inset shadow blurred by more than 60pt (`FPDF1202`), a negative blur or a percentage length (`FPDF1202`); a blur
radius above 1000pt, or blurred shadows whose masks together pass 32 million samples (a mask has
16 samples per square point, at most 8 million; `FPDF1401`); a shadow on a box that spans pages (`FPDF1302`); a perspective acting on a 3D rotation, whose
projection is not affine (`FPDF1202`); a 3D transform that turns the back face to the viewer
(`FPDF1201`; `backface-visibility` is not modelled); a transformed box that spans pages, or whose
transformed content leaves the sheet or passes the right edge of the page area, where Chrome would
print the page scaled down (`FPDF1302`); links inside a transformed box (`FPDF1201`); math functions
inside transform functions and other units (`FPDF1202`). `text-shadow`, `filter`
and `border-image` still accept only `none`.

## Current-source computed report line-height

Business reports can specify `line-height:150%`, `line-height:1.5em`,
`line-height:18pt`, `line-height:24px` or a physical print length
such as `line-height:0.25in`. The renderer also accepts the existing
unitless multiplier (any non-negative number) and `normal`, the default, which takes the first
font's ascent, descent and line gap rounded to whole CSS pixels as Chrome does
(1.2 for the built-in font, which has no metrics to read).

A percent or em line height is calculated **on the element where the winning
declaration is applied**, after that element's computed font-size. The result,
like a fixed absolute length, is inherited as a fixed point height by nested
spans and blocks. In contrast, a unitless multiplier is inherited as a number
and re-scales when a child changes font size. For example:

```css
body { font-size: 16pt; line-height: 150%; } /* 24pt inherited as fixed */
p { font-size: 12pt; }                       /* still 24pt */
span { font-size: 24pt; }                   /* still 24pt */
/* With line-height:1.5 instead, p gets 18pt and span gets 36pt. */
```

The resolved points feed the actual glyph line-box strut, inline metrics and
page continuation; they are not merely parsed. The runnable ASCII print report
and the real Linux Native AOT verifier compare three independent relative and
physical declarations with their handwritten absolute-point PDF projections,
check PDF structure/text and preserve existing destination bytes on invalid
zero height. Tests also cover computed inheritance, `inherit/initial/unset`,
precedence, fonts and legacy unitless/default byte stability.

Any non-negative multiplier, percentage, `em`, `rem`, `ex`, `ch`, `lh`
(the parent's line height) or `rlh` (the root's) and any non-negative length
is accepted, zero included, as in Chrome; a line box taller than the page
fails at layout (`FPDF1302`). Negative values, arbitrary CSS and browser text
shaping remain unsupported (a `line-height` inside the `font` shorthand follows
the same rules) and fail explicitly (`FPDF1202`). The accepted subset
is not full CSS Line Height conformance, and the changed source has not been
published as an installable public release.

## Current-source parent-relative report typography

Controlled report headings, paragraphs and inline spans can use a positive
`font-size:125%` or `font-size:1.125em`. The scaling factor is applied to the
**computed font size of that element's actual parent** after the winning
declaration is chosen in the existing cascade. It is not multiplied by the
renderer heading's optional default size multiplier, nor by a losing
declaration. Any positive calculated size is accepted (clamped to Chrome's 10000px), below 1pt
included: Chrome applies no minimum font size in print.
Both inline and embedded stylesheet declarations work with the documented
selector/importance/inheritance semantics; `inherit`, `initial` and `unset`
retain their previous meanings.

For example, when `body { font-size:16pt }`, `h1 { font-size:125% }`
becomes 20pt, and `p { font-size:1.5em }` becomes 24pt. A nested inline
`span { font-size:125% }` inside that paragraph becomes 30pt. Actual glyph
width, wrapping, line boxes, page continuation and embedded font selection
use the resolved absolute point size. The runnable print report exercises
percent and em values against an explicitly authored point-value projection
in real Linux Native AOT PDF generation.

This does **not** implement `ex`, `ch`, `lh`, `rlh`, `calc()`, font-size
keywords or unrestricted relative layout units; separate bounded source slices below permit `rem` and element-relative `em` for ordinary report box sizing/padding and paragraph/heading margins, not borders or general browser layout.
Non-positive, malformed or out-of-range computed values are rejected with
`FPDF1202`, before replacing an existing output. Unmatched stylesheets are
still syntax-checked. This is source-preview capability, not public delivery.

## Current-source root-relative report typography

Controlled reports may now author `font-size:1.2rem` and
`line-height:1.5rem` on supported text elements, including paragraphs,
headings and inline spans. The base is the **computed font-size of the
actual `html` element**, not the enclosing `body` or the immediate parent.
If `html` is omitted, the base is the writer's configured base font size
(default 12pt). An `html` element using `font-size:2rem` resolves that
self-reference against the configured initial size; `line-height:1.5rem`
on the same root uses its newly computed font size. For example:

```css
html { font-size: 15pt; }
body { font-size: 11pt; }
h1 { font-size: 1.6rem; line-height: 2rem; } /* 24pt font, 30pt leading */
p { font-size: 1rem; line-height: 1.5rem; }  /* 15pt font, 22.5pt leading */
p span { font-size: 1.2rem; }                /* 18pt font, 22.5pt inherited leading */
```

Winning declarations obey the existing cascade, `!important`,
`inherit`/`initial`/`unset` and explicit stylesheet/inline semantics.
The size is resolved as Chrome resolves it (any positive size, clamped to
10000px); line height is computed to non-negative points, then inherited as
**fixed points**. Unmatched rules are still
syntax-validated without assuming an arbitrary root size. Out-of-range,
zero or unsupported values fail with `FPDF1202` and preserve an existing
destination; a layout that cannot fit keeps the original `FPDF1302`
guards. Defaults and existing absolute/percent/em values retain their
byte-stable paths.

The [63-record paginated business report](../examples/report-root-relative-typography.html)
and independently authored [fixed-point PDF oracle](../examples/report-root-relative-typography-oracle.html)
exercise actual line wrapping, pagination, text extraction and native
PDF byte equivalence, with managed PDF and explicit TrueType regressions.
This typography scope itself does not add general CSS Values conformance. A
separate bounded source implementation now permits `rem` for ordinary report
box `width`, `min-width`, `max-width` and padding (see below), while a distinct
scoped implementation supports paragraph/heading `rem` margins. General container vertical
margins, borders, `letter-spacing`, `word-spacing`, table/image/column dimensions,
`ex/ch/lh/rlh` and `calc()` remain unsupported.
Real current-head CI, independent code review, installable packaging
and human page approval are separate gates.

## Current-source root-relative report box lengths

Controlled report blocks, paragraphs and headings can now use
`width:13rem`, `min-width:10rem`, `max-width:14rem`,
`padding:0.5rem` and corresponding padding longhands. Each length resolves
to **the computed `html` font size** (or the writer's base font size when
`html` is absent), including a root self-reference resolved from the initial
font size. It is a fixed point length after cascade, not a percentage of the
parent, and does not change with the immediate parent's font size.
An `html` element cannot itself be a styled box; the root font only
establishes the scale.

```css
html { font-size:15pt; }
.report { box-sizing:border-box; width:13rem; max-width:14rem;
          padding:0.5rem; border:1pt solid #23446b; }
.reference { min-width:10rem; max-width:11rem; margin:0 auto; }
```

This affects real PDF content widths, line wraps, auto centring, background
and border painting, and page-fragment continuation. Existing percentage
width/padding and box-sizing/min-max semantics retain the **containing block
content width** as their own basis. CSS cascade, `!important`,
`inherit/initial/unset` and non-inheritance continue to apply independently
per longhand. The supported nonnegative resolved box length range remains
0–14400pt; invalid/unmatched values raise `FPDF1202` and unfit boxes
raise `FPDF1302`, leaving an existing output unchanged. Unsupported rem on
`img`, `table`, `col`, table structure/cells or their child paragraphs
raises `FPDF1201`, even if a different cascade declaration would win.

The original root box-length slice does not itself change margins, but a
separately scoped implementation below permits `rem` in paragraph/heading
margins. General container/table margins, borders, text spacing, image/table/column
lengths, `calc()`, negative values, full CSS Values/Sizing and browser layout
remain unsupported. A later bounded `em` source slice below covers actual
ordinary report box widths/padding and paragraph/heading margins. Legacy templates that do not opt in retain
their existing PDF bytes. The real
[69-record printable report](../examples/report-rem-box-lengths.html) and
[independently authored points-only projection](../examples/report-rem-box-lengths-oracle.html)
exercise multi-page boxes, searchable body and exact PDF equivalence through
`RootRelativeBoxLengthTests.cs` and the Linux Native AOT stylesheet gate.
This is unshipped source functionality; exact-head CI, independent review,
human PDF approval and packaging are separate requirements.

## Current-source print-length and vertical-margin authoring

Controlled invoices, maintenance reports and service records can use physical
print lengths in existing length-bearing CSS properties: `mm`, `cm`, `in`,
`pt` and `px`. Conversion is fixed at 72pt/in, 25.4mm/in and 96px/in.
`font-size` (any positive size), `margin-top`/`margin-bottom`
(0–14400pt), `width`, `padding` and solid `border-width` (including
their existing shorthands) accept these units. `width`/`padding` retain
their existing percentage semantics; the other lengths do not gain percentage
support; `font-size` separately supports parent-relative percentages as scoped
above. All existing finite/bounds/containing-block and PDF size guards apply.

The paragraph/heading `margin` shorthand now expands into **all four** independently
cascaded sides. `margin-left` and `margin-right` also work as longhands and accept
nonnegative `pt/px/mm/cm/in/%` and unitless zero. Percentage sides resolve
against the original containing content-box width, including when the
paragraph has padding or an explicit width. Nonzero horizontal margins shift
the paragraph border/background and reduce line-wrap and alignment width
on every continued page. Opt-in heading keep also measures the inset width.

For example, `margin:2mm 5% 3mm 4mm`, `margin:5mm`, `margin:0 4mm`, and
`margin-left:5%` and `margin:0 auto` with an explicit `width` affect real PDF geometry. CSS-wide `inherit`, `initial` and
`unset` remain per-side; horizontal margins are not inherited by default.
On flat table-cell paragraphs, only **explicit zero** horizontal margin values
are allowed (preserving old vertical shorthand); `auto` or nonzero horizontal values error
with `FPDF1201`, not silently ignored. Span margins remain
unsupported; vertical margins on panels, lists and tables are described in
[block margin collapsing](#current-source-block-margin-collapsing-and-list-and-table-margins) and the bounded horizontal report-panel exception is below. Scoped paragraph/heading root `rem` is described below.
Negative margins, vertical `auto`/`%` and `calc()` are not implemented. A bounded `em` source slice below supports only paragraphs/headings. Geometry exceeding
the containing content rectangle fails with `FPDF1302` and preserves output.
Four-sided shorthand now counts four emitted declarations toward the existing
CSS budget, rather than the earlier two when both horizontal sides were zero.
For a ready-to-run example needing no external images or fonts:

```sh
dotnet run --project src/FactsPDF.Cli -c Release -- \
  examples/report-print-spacing.html report-print-spacing.pdf
```

This is a renderer/source capability and not a public package release,
automatic print/page sizing or support for
`calc()`, negative or vertical `auto` margins.
The separate root-`rem` and element-`em` margin features cover only
paragraphs/headings outside tables.
Existing reports without these explicit new values retain their old rendering
path. Results must still respect the chosen page geometry and explicit
resource contracts.

## Current-source centred report panels

Controlled business-report `div`, `section` and `article` boxes can use
**horizontal** `margin-left`, `margin-right` and `margin:0 auto` on
real PDF layout. The 1–4-value shorthand expands independently cascaded
sides. The top/bottom values on these container kinds also accept nonnegative
physical lengths and scoped root-`rem`/element-`em` as **real spacing
outside painted borders**. This deliberately does not implement negative
margins, vertical percent/auto, `calc()`, `margin-block`, CSS margin
collapse or arbitrary browser flow. Matching invalid values still reject,
even if a stronger declaration would win.

With an explicit `width` or constrained `max-width`,
`margin:0 auto` divides the free space **outside the painted border
box** equally. Horizontal lengths accept bounded nonnegative
`pt`/`px`/`mm`/`cm`/`in`/`%` and scoped root-`rem` or
element-final-font-`em`; only horizontal sides accept `auto`.
Percentages resolve against the containing content width, before
margin subtraction. The existing `box-sizing:border-box`,
`min-width`/`max-width`, padding, borders, nested wrapping,
background and multi-page fragment layout all use this resolved X/width.

```css
.report { box-sizing:border-box; max-width:440pt; margin:0 auto;
          padding:8pt; border:1pt solid #23446b; background:#f0f6fa; }
.report article { width:300pt; margin-left:auto; margin-right:auto; }
```

Horizontal and vertical `inherit`/`initial`/`unset`, inline declarations,
selectors, `!important` and per-side cascade remain supported.
This exception does **not** extend to `body`, `html`, list
containers/items, table structure, images, inline spans or flat
table-cell paragraphs, which retain strict applicability. Negative
or calculated lengths (including vertical percent/auto) raise `FPDF1202`;
unsupported elements raise `FPDF1201`; an outer box too wide for its parent
raises `FPDF1302`, preserving an existing output destination.
`margin:0` on a panel produces byte-identical legacy PDF output.

The [50-entry paginated panel report](../examples/report-panel-margins.html)
and [independently authored fixed-point oracle](../examples/report-panel-margins-oracle.html)
use identical content but `margin:0 auto` versus explicit point insets.
Managed regressions exercise byte-equivalent PDF/box X/width, root-`rem`
and final-font-`em`, percentage sides, border-box, CSS cascade,
continued fragments and failure recovery. The Linux Native AOT gate
checks qpdf, PDF-byte equality, searchable first/last entries, page
progression and original-output protection. This is development-source
capability, not an updated private preview, approved reference page,
general browser CSS support, licensing grant or customer release.

## Current-source element-relative report box and margin lengths

A controlled business report can now use nonnegative `em` lengths for
`width`, `min-width`, `max-width` and all four `padding` sides on
ordinary blocks, paragraphs and headings. Paragraphs/headings outside table
cells additionally accept `em` in `margin-top/right/bottom/left` and
the 1–4 value `margin` shorthand, including horizontal `auto`.

Unlike `rem` (the computed `html` root), each `em` is computed from
**that element's own final computed font-size**, after selector specificity,
inline declarations and `!important` resolution. It is converted to bounded
0–14400pt before PDF layout. The same resolved point lengths feed content
width, soft wraps, horizontal placement/auto-centring, painted backgrounds
and borders, vertical gaps, heading keeps and page fragments.

```css
html { font-size: 15pt; }
.report { font-size: 18pt; box-sizing: border-box;
          width: 12em; padding: .5em; } /* 216pt width; 9pt padding */
.report p { font-size: 10pt; margin: .2em .5em .3em;
            padding: .1em; }             /* 2pt/5pt/3pt margins; 1pt padding */
```

Existing `rem`, percentage, `inherit`/`initial`/`unset`, scoped
`auto`, default values and zero-value byte stability remain distinct.
No new units apply to image/table/column/inline box sizing, table-cell
paragraph margins, borders, `text-indent`, `letter-spacing`,
`word-spacing`, or general container vertical margins. `calc()`, negative,
unbounded and invalid lengths fail with `FPDF1201`/`FPDF1202`; content
too wide for its resolved geometry fails with `FPDF1302`, leaving an
existing PDF destination unchanged. This is not full CSS Values/Sizing
or full browser layout.

The source-owned [32-entry service report](../examples/report-em-layout.html)
and its [independently authored point-value oracle](../examples/report-em-layout-oracle.html)
exercise actual paginated output. `ElementRelativeBoxLengthTests.cs` and
the Linux Native AOT stylesheet verifier check PDF-byte/geometry equivalence,
text and error recovery at the specific source commit; they are not a
customer-authorised binary release or human PDF approval.

## Current-source paragraph percentage vertical margins

Ordinary `p`, `pre` and `h1`–`h6` outside lists and tables accept
nonnegative vertical `margin-top`/`margin-bottom` percentages directly,
through a 1–4 side `margin` shorthand or LTR `margin-block`
(start/end). The percentage basis is the **containing block content
width**: a 180pt-wide report panel resolves `margin-top:10%` to 18pt,
not to a percentage of page height or the paragraph's own width.
Explicit `inherit` from a percent-margined report panel uses the child's
containing width; `!important`, `initial`, `unset` and per-side
cascade retain their normal behavior. The resolved values affect actual PDF
placement, backgrounds/borders, multi-page text, heading keep and
kept boxes.

Direct percentages in list/table paragraphs fail `FPDF1201`;
negative lengths, vertical `auto` and `calc()` fail `FPDF1202`;
unplaceable percentage outside margins fail `FPDF1302`. Previous
PDF bytes and stream position are protected. No RTL or general Paged
Media support. Actual HTML-to-PDF and recovery
tests: `tests/FactsPDF.Tests/ParagraphPercentageVerticalMarginTests.cs`,
source implementation `0f6c58655d651ee934cfb2c95272dde54f4c477e`. This is candidate source,
not proof of exact-head CI/review/main merge or a published binary.

## Current-source root-relative paragraph margins

Controlled report paragraphs and headings (`p`, `h1`–`h6`) outside tables now
accept `margin:0.25rem 0.5rem`, `margin-top:0.4rem` and one to four
top/right/bottom/left values, with existing horizontal `auto` and `%`
rules. Each `rem` is resolved against the actual computed `html` font
size (or the writer's base font size if `html` is absent).
An `html` root using `font-size:2rem` refers to the configured initial
font size for that self-reference. The immediate paragraph/heading or body
font size does not change the margin's root-relative length.

```css
html { font-size: 15pt; }
.report-title { margin: 0.25rem 0.5rem; } /* 3.75pt 7.5pt */
.summary { width: 9rem; margin: 0.5rem auto 0.25rem; }
```

Top/bottom margins become bounded points before PDF paragraph layout, with
real vertical gaps and page progression. Left/right margins move painted
boxes and text, reduce wrap width, combine with `auto` centring and remain
stable on continued pages. The normal cascade, `!important`, CSS-wide
keywords, and non-inheritance apply per side. Computed margins are bounded
to nonnegative 0–14400pt. Invalid/negative values, vertical
`auto` and `calc()` reject with `FPDF1202`; scoped paragraph percentages
are resolved by the source contract below. Oversized geometry
rejects with `FPDF1302`. General container/inline margins and any `rem`/`em`
margin inside table-cell paragraphs reject with `FPDF1201` even when
another declaration could win. Vertical margins collapse as described in
[block margin collapsing](#current-source-block-margin-collapsing-and-list-and-table-margins).

The [32-entry printable report](../examples/report-rem-margins.html) and
[independently authored point-value oracle](../examples/report-rem-margins-oracle.html)
exercise actual multi-page layout and searchable text; the
`RootRelativeMarginTests.cs` and Linux Native AOT stylesheet verification
compare rendered PDFs and protected-output failures. This source feature
is not a new installable candidate, licence grant or human PDF approval.

## Current-source underline and strike-through for reports

Report templates can use `text-decoration:underline`, `text-decoration:line-through`
and the `text-decoration-line` alias on supported text and inline spans.
The renderer paints actual solid PDF lines with each font-resolved glyph-run
width and current text colour, including wrapped lines and page fragments.
Unstyled and explicit `none` output still use the original PDF rendering.
These values participate in the normal cascade, `!important` and
`inherit`/`initial`/`unset` handling.

This is **bounded text decoration**, not complete browser CSS. Only one
decoration per computed run is available. Line offsets/thickness are estimated
from font size, not complex font metrics. No `overline`, wavy/dotted/dashed
line, compound decorations, decoration-colour/style/thickness options,
`<u>`/`<s>` HTML tags, browser subtree-decoration propagation or RTL shaping.
Unsupported values/attributes error even in unmatched rules. Paint commands
count against existing budgets; failing conversions preserve original files.
Actual feature evidence is in `TextDecorationTests.cs` and the print-spacing
example; there is no public package or automatic visual approval.


## Current-source border-box report panel widths

Ordinary blocks (`body`, `div`, `section`, `article`, `ol`, `ul`, `li`,
paragraphs and headings) accept `box-sizing:border-box`. With a specified
`width`, the declared width now includes the resolved padding and solid
borders; content width is reduced *before* text wrapping, auto-margin centring,
heading keeps, painting and continued-page fragmentation. Percent width and
percent padding still resolve against the original parent content width.
`width:auto` preserves the existing fill-available-width behaviour.

`box-sizing:content-box` is the non-inherited default and preserves existing
PDF bytes. `<html>` and inline text (`span`, `b`, `strong`, `i`, `em`,
`small`, `u`, `s`, `del`, `ins`, `a`, `code`, `kbd`, `samp`, `var`, `cite`,
`dfn`, `time`, `data`, `abbr`, `q`, `bdi`) also accept `box-sizing`, where it
changes nothing because no width or height applies there; on `<br>` it is
validated and dropped (any other declaration on `<br>` still fails `FPDF1103`), so the universal
resets `*{box-sizing:border-box}` and `html{box-sizing:border-box}
*{box-sizing:inherit}` reach every block (a child's `inherit` reads the root or
inline value, as in a browser). On a `<table>`, `box-sizing:border-box`
makes an explicit `width` include the table's padding and borders (column
percentages resolve against the remaining content width). Columns, column
groups, row groups, rows, cells and cell paragraphs accept it with no effect,
because none of them takes a width together with padding or borders there, so
universal resets also pass on pages with tables (`BorderBoxSizingTests`). The normal cascade, `!important`, and explicit `inherit`,
`initial` and `unset` work independently of width and padding. The legacy
`-webkit-box-sizing` and `-moz-box-sizing` spellings (which Bootstrap 3 and
older resets write before `box-sizing`) are aliases: they share the
`box-sizing` cascade slot (the later declaration wins), values, applicability
and errors (`BoxSizingPrefixAliasTests`). The same holds for the other legacy
engine spellings older themes still write: `-webkit-`/`-moz-border-radius`,
`-webkit-`/`-moz-box-shadow`, `-webkit-`/`-moz-`/`-ms-`/`-o-transform`,
`-webkit-filter`, `-webkit-clip-path` and `-webkit-backdrop-filter` behave
exactly like the standard name, so `-webkit-transform:none` is dropped while
`-webkit-box-shadow:inset 0 1px -2px #000` fails `FPDF1202` (`LegacyPrefixAliasTests`);
`-webkit-text-decoration` and `-webkit-text-decoration-line`/`-color`/`-style`
are aliases of the text-decoration shorthand and longhands in the same way, and
`-webkit-border-top-left-radius`/`-top-right-radius`/`-bottom-right-radius`/`-bottom-left-radius`,
`-webkit-background-clip`/`-origin`/`-size`, `-webkit-flex`/`-basis`/`-direction`/`-flow`/`-grow`/`-shrink`/`-wrap`,
`-webkit-align-content`/`-items`/`-self`, `-webkit-justify-content`, `-webkit-order`,
`-webkit-transform-style`, and `-webkit-perspective` share the cascade slots, values,
applicability and errors of their unprefixed standard names. For example:

    <section style="box-sizing:border-box;width:140mm;padding:5mm;border:0.25mm solid #23446b">
      <p>Service summary</p>
    </section>

This implementation does not extend the separate image/table sizing paths:
`img`, `table`, structural table elements, table-cell paragraphs, inline
spans and `html` reject the property with `FPDF1201`. Invalid `padding-box`,
`calc()` and multi-token values are `FPDF1202`, including in unmatched rules.
A border-box that cannot contain its own padding/borders or fit its containing
width fails with `FPDF1302` and leaves existing output intact. No general CSS
height, flex/grid, column sizing or full box-model conformance.
`BorderBoxSizingTests.cs` and the real Native AOT stylesheet gate compare actual
PDF geometry with an independently authored content-box projection; the
resource-free `examples/report-print-spacing.html` exercises the feature.

## Current-source bounded report min/max widths

Ordinary block boxes, paragraphs and headings can now use `min-width` and
`max-width` for real PDF layout. `min-width:auto` (the unchanged default)
and `max-width:none` (the unchanged default) impose no extra constraint;
bounded nonnegative `pt`, `px`, `mm`, `cm`, `in`, `%`, scoped root-relative
`rem`, scoped own-font `em` and unitless zero are accepted. Percentages resolve against the **containing block content
width**, including inside nested sections, not a post-margin box. Bounds are
resolved after `width` (including `auto`) and before auto margins are
distributed; max-width can therefore centre a content panel without requiring
a fixed width. `min-width` takes precedence if it exceeds `max-width`.

For `box-sizing:content-box`, min/max constrain the *content* width; for
`box-sizing:border-box`, they constrain the outer width including padding
and solid borders. The adjusted content width drives real text wrapping,
backgrounds, border geometry, heading keeps and page fragments, and does not
change unstyled or unconstrained output bytes. For example:

```html
<section style="max-width:146mm;padding:4mm">
  <p style="box-sizing:border-box;min-width:82mm;max-width:90mm;width:70mm">
    Reference: SR-2026-0142
  </p>
  <p style="max-width:95mm;margin:0 auto">Approved service summary</p>
</section>
```

The scope does **not** add intrinsic `min-content`/`max-content`/`fit-content`,
height constraints, negative lengths, `calc()`, text-overflow,
CSS flex/grid, image sizing, table and cell width constraints, or inline span
boxes. Unsupported values reject with `FPDF1202`, unsupported elements with
`FPDF1201`, and boxes that cannot fit their content area with `FPDF1302`;
conversion preserves any prior destination. The existing independent
stylesheet cascade, `!important`, `inherit`/`initial`/`unset`, and box
fragments apply. Scope is **source-only**, not a published engine release.

The resource-free [actual report](../examples/report-width-constraints.html),
[hand-authored fixed-width oracle](../examples/report-width-constraints-oracle.html),
`MinMaxWidthTests.cs` and Native AOT stylesheet check compare PDF bytes,
searchable content, layout positions, real multi-page painting and invalid
output recovery. Engine implementation starts at
`bc704aed90b1e5dbdc1deec65a7fd314b626467e`; introduction in a
distributed version remains unknown.

## Current-source ASCII report text-transform

(The heading keeps its anchor; the conversion is no longer ASCII-only.)

Business invoice labels, report headings and status fields can opt into
`text-transform:uppercase`, `text-transform:lowercase` or
`text-transform:capitalize`; `none` is the unchanged inherited default. These declarations work on styled headings,
paragraphs, inline spans and text-bearing containers with normal selector
cascade, `!important`, `inherit`, `initial` and `unset` semantics.
A nested `span style="text-transform:none"` can preserve a customer's
proper name inside an uppercase label.

The conversion is Chrome's (Blink's CaseMap over ICU):

- `uppercase` and `lowercase` use the full Unicode case mappings, including
  the SpecialCasing expansions (`ß` to `SS`, the ligature `ﬁ` to `FI`, `ŉ` to
  `ʼN`, Greek letters with ypogegrammeni to the capital and `Ι`), Roman
  numerals and circled letters, and the final form of Greek capital sigma
  at the end of a word (Unicode's Final_Sigma context, within one text run).
- The element's language (`lang`, else the nearest ancestor's) selects the
  language rules Chrome applies: Turkish and Azerbaijani (`tr`, `az`) map `i`
  to `İ` and `I` to `ı`; every other language uses the root rules.
- `capitalize` maps the first character of each word to its simple titlecase
  (`ǆ` to `ǅ`; `ß` and the ligatures stay) and leaves the rest untouched, in
  every language. Words follow Unicode word segmentation (UAX #29 with ICU's
  root tailoring): an apostrophe or period between letters and an underscore
  join words (`don't` prints `Don't`, `e.g.` prints `E.g.`), Hiragana, Han and
  Katakana never join a following Latin word. Inline spans do not create
  word boundaries, including spans with `none`; `<br>` starts a new word.

Mappings that produce a combining mark (`ǰ` to `J` + U+030C, the root
lowercase of `İ`, Lithuanian `lang=lt` dotted lowercase of `Ì`, `Í`, `Ĩ`) need
mark positioning, which is not implemented, and Greek-language (`lang=el`)
uppercasing removes accents through a rule FactsPDF does not implement:
those fail `FPDF1305`. A result outside the simple text subset (Armenian,
for example) fails `FPDF1305` as any such text does. `full-width`,
`full-size-kana`, `math-auto` and combined keywords raise `FPDF1202`;
applying this text property to a standalone image raises `FPDF1201`.
Missing result glyphs raise `FPDF1504`. All failures preserve an existing
destination.
The operation occurs before actual font/glyph fallback and width measurement:
searchable PDF glyph text, line wrapping, page positions, decoration widths
and pagination are based on the *transformed* characters (an expansion such
as `SS` is two glyphs). `none` and unstyled content retain byte-identical PDF
output. List markers measure and paint the same transformed text.

Run the fontless [case labels report](../examples/report-case-labels.html)
and [54-entry capitalized service register](../examples/report-capitalized-register.html)
from source; the [independent literal-case register oracle](../examples/report-capitalized-register-oracle.html)
and separately authored
[visible-text oracle](../examples/report-case-labels-oracle.html), NUnit
`TextTransformTests.cs` and the Linux Native AOT stylesheet verifier compare
actual PDF bytes, searchable text, mixed spans and negative recovery. The
original uppercase/lowercase support began at `8c946a29423ee3de6c171548fe6f633393ca76b6`;
ASCII capitalize extends it in source commit `06d0be5aab6fcdf15e20f8f1e6b7432e27a4ed35`.
Neither establishes a published version or new installable candidate.

## Budgets and diagnostics

`WithLimits(l => …)` sets per-conversion limits:

| Limit | Default |
| --- | ---: |
| MaxCssCharacters | 262144 across embedded and decoded inline CSS, including comments |
| MaxCssSelectors | 4096 selector arms, including comma groups and empty blocks |
| MaxCssDeclarations | 32768 across embedded and inline declarations |
| MaxCssMatchOperations | 5000000 charged candidates, matching steps, offered declarations, components placed by `var()` substitution and ancestor custom property layers read by a `var()` lookup |
| MaxCssCustomProperties | 4096 distinct custom property names (`--name`) across embedded and inline CSS |

Each selector is limited to 32 compounds with at most 32 simple terms per compound. Rightmost ID/class/type indices reduce unrelated candidates; mixed combinators use bounded dynamic programming over ancestry, not exponential backtracking. Parsing uses two HTML scans rather than a retained full DOM: lower retained tree scope is traded against a second scan. This is an architectural choice, not a benchmark result or a constant-memory guarantee.

Cancellation is cooperative and checked during source scanning, compilation and matching. CSS failures happen before PDF serialization, leaving the caller's output untouched. Existing final-copy I/O limitations still apply. Input limits and font trust requirements remain unchanged.

| Code | Meaning |
| --- | --- |
| FPDF1201 | Unsupported CSS property or unsupported element applicability |
| FPDF1202 | Invalid/unsupported value or declaration |
| FPDF1203 | Unsupported/malformed selector, token or stylesheet structure |
| FPDF1204 | Unsupported at-rule, style type or media |
| FPDF1205 | CSS resource/complexity budget exceeded |

Embedded stylesheet token offsets refer to the HTML source. Inline diagnostics are anchored to the element with decoded-value offsets; they are not an exact reverse mapping through HTML entities. Diagnostics remain development contracts, not complete browser parse-error classification.

## Verification

The NUnit suite checks selector matching, specificity, inline/important order, globals, inheritance, comments, late styles, HTML ancestry, RAWTEXT boundaries, budgets, cancellation and concurrent isolation. The two old tests rejecting all stylesheets and important declarations are replaced by positive PDF assertions, not silently removed without coverage.

The Native AOT fixture compares `examples/stylesheet-document.html` against an independently hand-authored `examples/stylesheet-inline-oracle.html`. Both use the same native FactsPDF executable and complete explicit fonts with native subsetting. Verification requires identical PDF bytes, identical extracted text matching visible HTML, page-contained text, and identical 120 DPI page pixels. qpdf and Poppler inspect outputs; no browser or third-party CSS renderer generates an expected PDF. This validates the authored cases, not every aspect of CSS conformance.

The artifact contains only the public two-page PDF, two PNG previews and a verification JSON record. No standalone font, executable or package is uploaded. Exact-head results belong in [the CSS ledger](css-development-ledger.md) and PR checks. Independent code review, broader standards-based test corpora, fuzzing and performance profiling remain necessary before production.

## Current-source bounded emergency wrapping for report identifiers

`overflow-wrap:break-word` is opt-in for explicit `p` and `h1`–`h6`
paragraphs/headings. It adds breaks at glyph boundaries **only** when a whole
otherwise-unbreakable token cannot fit the measured content width (or the
indented first line). A word that fits a fresh line instead moves whole after
its preceding collapsed space. Spaces still collapse, explicit `<br>` works
and `white-space:nowrap` continues to prohibit automatic breaking.
`overflow-wrap:normal` or omitted retains identical PDF drawing bytes.

Only `normal`, `break-word`, `anywhere` and single CSS-wide
`inherit`/`initial`/`unset` values are accepted. Per CSS Text 3, `anywhere`
breaks exactly like `break-word` and differs only in min-content sizing;
FactsPDF has no min-content sizing (table columns and boxes take explicit or
containing-block widths), so `anywhere` wraps byte-for-byte like `break-word`
in every context that accepts it (`OverflowWrapAnywhereTests.cs`). The legacy `word-wrap` name is
an alias: it shares the `overflow-wrap` cascade slot (the later declaration
wins), values and applicability. Explicit declarations on
inline spans, unsupported container and table-element targets (ordinary report containers outside the table/list structure are now supported for inheritance),
`break-all`, hyphen insertion, grapheme/complex-script shaping
and bidirectional text remain outside this scoped increment. A flat `p` inside
a fixed-column table cell may opt in for its own text, but this does not add
auto column widths or general table layout.
Unsupported declarations fail `FPDF1201/1202`; a glyph wider than its
usable line or an impossible first-line indent fails `FPDF1302` without
replacing any existing output. Breaks are scalar-glyph boundaries in the
already-supported simple horizontal text model, not full CSS Text support.

The [32-entry real report](../examples/report-overflow-wrap.html) has an
[independently authored manual-break oracle](../examples/report-overflow-wrap-oracle.html).
`OverflowWrapTests.cs` and the Native AOT stylesheet verifier test PDF bytes,
actual glyph positions, pagination, searchable content and error recovery.
Independent final-head review, audit-data update, candidate binaries and
human PDF approval remain separate requirements.


## Current-source real vertical report-panel margins

The bounded report-panel subset (`div`, `section`, `article`,
`blockquote` and standalone `hr`) supports nonnegative
`margin-top`/`margin-bottom` values in `pt/px/mm/cm/in`, final-font
`em`, computed-root `rem`, exact zero and **percentages**, such as
`margin-top:5%`. Vertical percentages use the **containing block's content
width**, not its height or the page height. The original percentage survives
CSS cascade/inheritance and resolves when the PDF layout knows that width.
The normal 1–4-value `margin`, bounded LTR `margin-block` 1–2-value
shorthand and physical/logical longhands retain their own cascade,
`!important` and CSS-wide keyword behavior.

These are actual outside-the-border PDF gaps: the first top margin advances
the painted background/border and its text, and the bottom gap follows the
last painted fragment. Nested percentages use each child's containing
width; continued page fragments do not repeat margin. Sibling vertical
margins collapse to the larger one. Zero/default inputs preserve their prior
byte output. Another panel can explicitly inherit the percentage and
resolve it in its own containing block.

**Limits:** A `p` or heading keeps its stricter nonnegative physical/rem/em
vertical margin contract. Vertical percentages on paragraph/heading
declarations fail `FPDF1202`; directly inheriting a percentage panel
margin into a paragraph/heading fails `FPDF1201` rather than accidentally
treating 10% as 10pt. Vertical `auto`, negative values, `calc()`,
out-of-range or underflow lengths, nonzero body/html margins, image/inline margins,
RTL/vertical writing, percentage margins on or inside lists and tables
and Paged Media are not
implemented. Geometry that cannot fit the PDF page fails `FPDF1302` and
preserves an existing PDF destination.

`<html>` and `<body>` have no margin of their own here (the page margin
options frame the content) and `<html>` has no padding, so a zero margin on
either (any zero length, `inherit`, `initial` or `unset`, including the
logical longhands) and a zero padding on `<html>` are validated and dropped:
`body{margin:0}` and `html,body{margin:0;padding:0}` render byte-identical to
the page without them. Any other value, such as `body{margin:8px}` or
`body{margin:0 auto}`, still fails `FPDF1201` (`RootZeroInsetTests`).

Inline text (`span`, `b`, `strong`, `i`, `em`, `small`, `u`, `s`, `del`, `ins`,
`a`, `code`, `kbd`, `samp`, `var`, `cite`, `dfn`, `time`, `data`, `abbr`, `q`, `bdi`) lays out no box of its own, so a zero margin or padding there (any zero
length, `initial` or `unset`, physical or logical longhands) and a
transparent background (`background-color:transparent`, `background:none`,
`background:transparent`, `initial`, `unset`) are validated and dropped too:
normalize.css's `a{background-color:transparent}` and
`span,a{margin:0;padding:0}` render byte-identical to the page without them.
A nonzero inset, `auto`, a real colour and `inherit` (which could carry a
parent block's inset or fill) still fail `FPDF1201` (`InlineZeroBoxResetTests`).

A zero margin (any zero length, `initial`, `unset`) is also the initial value
on `li` and on `tr`, `thead`, `tbody`, `tfoot`, `col`, `colgroup`, `td` and
`th`, so `*{margin:0}` reaches list and table pages without failing there.
Nonzero margins on those elements still fail `FPDF1201` (`TablePartMarginTests`).

`ul`, `ol` and `table` lay out with a zero margin, table rows, row groups,
columns and column groups take no padding, and `br` lays out no box, so a zero
margin there, a zero padding there and a zero margin or padding on `br` are
dropped too: `*{margin:0;padding:0}` now renders list and table pages, changing
only the elements with real insets (headings, paragraphs, list and cell
padding). Nonzero values and `inherit` still fail except on `br`, which takes any style and breaks the line like a plain one (`UnusedZeroInsetTests`, `HeadAndVoidElementStyleTests`).

The [50-entry percentage report](../examples/report-percentage-panel-margins.html)
and [independently authored physical-point oracle](../examples/report-percentage-panel-margins-oracle.html)
compare real PDF bytes at outer 26.164pt/15.6984pt and nested
15.12pt/7.56pt gaps, with complete searchable body, page continuations,
qpdf/Poppler and protected-output negative recovery in Linux/Windows Native
AOT. Source `0518b51d7a34457798c748db6753c4270ce20996` adds `PercentagePanelMarginTests.cs` and the
native `verify_stylesheets.py` acceptance block. Exact final-head CI,
independent review, human reference approval, private software and
commercial distribution rights are **separate**.

## Negative vertical margins on blocks

`margin-top` and `margin-bottom` take a negative length on a rule (`hr`) and on a report panel (`div`, `section`, `article`, `header`, `footer`, `blockquote` and the like) in block flow outside lists and tables: a label pulled up over a rule, a block moved up under the one before it. Adjoining margins collapse to the largest positive one plus the most negative one (CSS 2.1 section 8.3.1), through the edges of boxes without padding or borders as positive margins do. Inside a flex or grid item, a float or an absolutely positioned box, a box may be pulled above the top edge of that part. What is pulled over the content before it must paint only text: a background, a border or an image pulled there, or text pulled onto text, fails `FPDF1302`, because its place in the paint order is not modelled.

Still refused: a negative percentage (`FPDF1202`); a negative vertical margin on a paragraph or heading, a list, a list item, a table, an image, `body`, a flex or grid container or item, a float or an absolutely positioned box (`FPDF1202`, `FPDF1201` or `FPDF1302`); a negative margin next to or after a page break (`FPDF1302`); and a box pulled above the top of the page area (`FPDF1302`). Pinned by `NegativeMarginTests`.

## Negative horizontal margins on blocks

A negative `margin-left` or `margin-right` on a block box in block flow (a `div`, `section` or other panel, including one that is a flex or grid container) moves that edge of the box out of its containing block, as in a browser: the row of a gutter grid (`.row{margin:0 -15px}` inside `.container{padding:0 15px}`) fills the padding of its container. Lengths, percentages, `calc()` and `var()` are read as for positive margins.

Still refused with `FPDF1201`: a negative horizontal margin on text (`p`, headings), a table, an inline or inline-block box, a pseudo-element and a flex or grid item, and one that moves the box out of the area it is laid out in (Chrome cuts the box at the page area; nothing is cut here). Negative vertical margins fail with `FPDF1202`. NUnit: `NegativeMarginTests.cs`.

## Margins on block images

An `img` or `svg` with `display:block` is placed like a block of its own width; `display:table` on one does the same, as a replaced box has no inside to lay out as a table. `margin-left` and `margin-right` take lengths, percentages and `auto`: one auto side takes the room the image leaves in its containing block, two share it, so `img{display:block;margin:0 auto}` centres a logo. `margin-top` and `margin-bottom` collapse with the margins beside the image as a panel's do. An inline image is placed on its line by its margin box ([inline images](images.md#inline-images-in-line-boxes)). A block image directly in a flat table cell takes no margin: wrap it in a `div`. NUnit: `BlockImageMarginTests.cs`.

In non-strict mode a math function that has the wrong type only after `var()` substitution (`margin-top:calc(-1 * var(--gutter))` with `--gutter:0`, a number where a length is needed) unsets the declaration and is reported as a warning, as a browser treats a value that is invalid at computed-value time.

## Resets for every element

Style sheets often reset a property on `*` (Tailwind's `border-width:0; border-style:solid`, `min-width:0`,
`text-decoration:none`). Where the value changes nothing it is accepted on elements that take no other value of the property:

- a border without a used width on `html`, on a paragraph in a table cell and on a column. Any other border fails `FPDF1201`
  there, but a column's border is ignored in a table with separated borders, as in Chrome;
- the initial `min-width`, `max-width`, `min-height`, `max-height` and `break-inside`, on table parts too, `max-width:100%`
  on `html`, and `margin:0 auto` on `html`, rows, cells and columns;
- `text-indent:0` where no indent is inherited;
- `text-decoration:none` and `text-transform:none` on images, and every property that only shapes text on `hr` and `col`.

`max-width:100%` on cells and captions still fails `FPDF1201`.

## Current-source block margin collapsing and list and table margins

Vertical margins on block boxes are laid out the way Chrome prints them. This
covers `p`, headings, `pre`, `div` and the other report panels, `blockquote`,
`ul`, `ol`, `menu`, `li`, `table` and `hr`. FactsPDF rejects negative lengths,
so a collapsed margin is the **largest** of the adjoining margins (CSS 2
section 8.3.1):

- adjacent siblings: a table or list margin meets the paragraph or panel
  margin beside it, so two tables with 20pt margins sit 20pt apart, not 40pt;
- a parent and its first child, when no padding or border separates them (and the parent's `overflow` is `visible` or
  `clip`: `hidden` and `auto` keep its children's margins inside), and
  a parent and its last child, when none separates them and the parent's height
  is `auto` (no `height`, no `min-height`);
- an empty block, whose own top and bottom margins collapse through it. They do not collapse through one with
  `overflow:hidden` or `auto`, nor through an `hr`, which is `overflow:hidden` unless the author says otherwise.

Padding and borders keep margins apart: a parent with `padding-top:5pt` keeps
its own 20pt margin and its child's 10pt margin (20 + 5 + 10pt), and a parent
with bottom padding keeps its last child's margin inside its background. A
margin that collapses out through a parent's edge is not part of the parent's
painted box, so a background starts and ends at the content, as in Chrome.

Page breaks: margins adjoining an **unforced** break are truncated. A block
moved to a new page starts at the page top without its `margin-top` and the
trailing margins of the previous page are dropped; a margin that padding or a
border separates from the break (a child inside a padded panel) is kept. After a
**forced** break (`break-before:page`, `break-after:page`) the `margin-top` of
the next block is kept.

Table cells, flex items and grid items are formatting-context roots: the margins
of their children never collapse with the cell or item edge and count inside its
content height.

`ul`, `ol`, `menu`, `li` and `table` accept `margin-top` and `margin-bottom`
(lengths, `em`/`rem`, the `margin` shorthand and the CSS-wide keywords, as the
panels do), and `margin-left`/`margin-right` on lists and list items; a
percentage vertical margin on them fails `FPDF1201`. A table also takes
`margin-left` and `margin-right`: a length or percentage narrows the room the
table lays out in, and `auto` takes the room its used width leaves, so
`margin-left:auto` puts a totals table at the right edge and `margin:0 auto`
centres it, as in Chrome. The table's percentages resolve against the containing
block, not that room. Still failing: any horizontal margin on an `inline-table` or on a table that is a flex or grid
item (`FPDF1201`), and negative margins (`FPDF1202`). `ul`, `ol` and
`menu` take Chrome's user-agent margin of **1em** above and below (in the list's
own font size) and none when nested inside another list, so their content
moves relative to earlier output; author margins, `revert` and the CSS-wide
keywords apply per side. Paragraph and heading user-agent margins (0 above, 8pt
below) are unchanged.

A table-cell paragraph keeps its own padding on all four sides (lengths, `em`
and `rem`; a percentage, border or background still fails `FPDF1201`). The
padding is added to the cell's content height and narrows the paragraph's
width, counts in automatic column min/max content widths, and never collapses
with the margins around it.

Remaining differences from Chrome: the printed 1em of `p` and headings differs (above). A list in a table cell lays
out as a [cell list](tables.md#lists-in-cells): its margins collapse inside the
cell and stay there. Every distance above was measured against Chrome's printed PDF
and is pinned by `BlockMarginCollapseTests`.

## Current-source grid columns

`display:grid` on an ordinary report panel, a paragraph or heading, an `li` or `body` lays its
children — child blocks, images, tables, paragraphs, and each inline child and
text run — out with CSS Grid Layout (levels 1 and 2 without subgrid), as Chrome
prints it:

- **Explicit grid.** `grid-template-columns` and `grid-template-rows` take track
  lists: lengths and percentages (`em`/`rem` too), `Nfr`, `auto`, `min-content`,
  `max-content`, `minmax(min, max)`, `fit-content(length)`, `repeat(N, ...)`,
  `repeat(auto-fill, ...)` and `repeat(auto-fit, ...)` of fixed sizes (as many
  repetitions as fit the container, at least one; `auto-fit` collapses the
  empty ones and their gaps), and `[line names]`. `grid-template-areas` names
  rectangles of cells (`.` is an empty cell). The `grid-template` and `grid`
  shorthands lower to these longhands (and `grid` to `grid-auto-*`).
- **Placement.** `grid-row`, `grid-column` and `grid-area` (and the
  `-start`/`-end` longhands) take line numbers (negative from the end), line
  names (`name`, `name 2`, an area's `name-start`/`name-end`), `span N` and
  `span name`; lines past the explicit grid create implicit tracks on either
  side, sized by `grid-auto-rows`/`grid-auto-columns` (a list cycles).
  The rest are auto-placed by `grid-auto-flow` `row` or `column`, sparse or
  `dense`, in `order`-modified document order.
- **Track sizing.** Columns, then rows from the items' heights at their column
  widths, follow the track sizing algorithm: intrinsic tracks from their items'
  min-content and max-content contributions, spanning items distributed over
  the tracks they span by increasing span, items crossing flexible tracks into
  those tracks, free space to tracks below their limits, `fr` tracks sharing
  what is left (a track whose minimum exceeds its share keeps it; rows of an
  automatic height take the largest ratio of their content), and with
  `justify-content`/`align-content` `normal` or `stretch` the free space
  stretching `auto` tracks. Fixed tracks wider than the container overflow it.
- **Container size.** `height` gives the rows a definite size (`fr` rows,
  stretching, percentage rows and gaps); `min-height` stretches `auto` rows;
  `max-height` caps the box and the rows overflow it. `justify-content` and
  `align-content` place the tracks (`start`, `end`, `center`,
  `space-between`, `space-around`, `space-evenly`).
- **Gaps.** `column-gap` and `row-gap` (also under their CSS Grid names `grid-column-gap`,
  `grid-row-gap` and `grid-gap`); a percentage row gap of an automatic
  height resolves, as in Chrome, against the height computed without it.
- **Items.** `justify-items`/`justify-self` and `align-items`/`align-self`
  (`stretch`, `start`, `end`, `center`, `baseline`, `last baseline`, `safe`
  positions) place an item in its area, and `place-content`, `place-items` and
  `place-self` lower to their `align-*` and `justify-*` longhands; an image keeps its size under the
  normal alignment. A grid `li` is not a list item.
- **Pagination.** Rows that no item spans across are separate units; a page may
  break between them, and the row gap at the break is dropped. A row of short
  items that does not fit moves to the next page; any other single row is split
  between pages like a flex line (see above). A group of rows joined by a
  spanning item, and a grid with a `height`, a `min-height` that leaves free
  space, a `max-height` it reaches, distributed `align-content` space or a
  percentage row gap of an automatic height, is one unit that moves or fails
  `FPDF1302`.
- **Limits.** At most 1000 tracks in a template, an item span of 1000 tracks,
  4000 tracks across the flow and 10000 along it; an automatic repetition that
  would exceed them, and hostile placement that would exceed the auto-placement
  work budget, fail `FPDF1302`.
- **Not supported:** `subgrid`, `masonry`, auto repetitions of flexible or
  intrinsic tracks and line numbers beyond ±10000 (`FPDF1202`);
  grid on `html`, paragraphs or table parts (`FPDF1201`; a container inside a table cell is laid out); vertical `auto` margins on items (`FPDF1202`, as everywhere).
  See [`GridLayoutTests`](../tests/FactsPDF.Tests/GridLayoutTests.cs) and
  [`GridTemplateTests`](../tests/FactsPDF.Tests/GridTemplateTests.cs).

## Multi-column layout

`column-count`, `column-width` or `columns` on a report panel, a `p` or `pre`, or `body` lays its
content out in columns (CSS Multi-column Layout 1), as Chrome prints it:

- **Columns.** The count and width follow the specification: with only a count,
  that many columns share the width; with a width, as many columns as fit (at
  least one) stretch to fill it, capped by a count. `column-gap` separates them
  (`normal` is 1em). Inside, content is laid out by ordinary block layout in
  each column, so breaks between columns keep `orphans`, `widows` (balanced
  column heights reject orphans/widows violations when a taller valid balance
  fits), `break-inside:avoid` and heading keeps, a box split between columns
  paints as slices, and the first child's top margin stays inside the
  container.
- **Fill.** Columns before a spanner or under `column-fill:balance` are
  balanced to the smallest height that holds the content; without a following
  spanner, `column-fill:auto` fills each column sequentially within a `height`,
  `max-height`, or the page area without balancing, excluding uncollapsed
  trailing bottom margins after the last child when unconstrained by height.
- **Spanners.** A direct child with `column-span:all` spans every column: the
  columns before it are balanced above it and those after it below.
- **Rules.** `column-rule` (and its `-width`, `-style`, `-color` longhands)
  draws `solid`, `dashed`, `dotted` or `double` rules centred in the gaps, a
  whole number of CSS pixels wide (2pt prints 1.5pt, as in Chrome), only before
  a column that holds content; `none` and `hidden` draw nothing.
- **Pagination.** A row of columns that does not fit the rest of the page fills
  the space left, continues on full pages, and balances its last page; a
  spanner moves whole.
- **No-ops.** Column properties on a flex or grid container, and on elements
  that cannot be multi-column containers, change nothing, as in Chrome.
- **Not supported:** `column-span` with a number, `column-fill:balance-all`,
  `columns` with a row gap, the rule styles `groove`, `ridge`, `inset` and
  `outset` (`FPDF1202`); columns on headings, lists or inside tables,
  a multi-column container inside another, a spanner below a direct child, a
  forced page break inside columns, content overflowing a `height` or
  `max-height` into extra columns, spanners together with a `height` or
  `max-height`, and sizing a multi-column container from its content (`FPDF1201`);
  content whose display commands exceed the document's limit (`FPDF1401`). See
  [`MultiColumnLayoutTests`](../tests/FactsPDF.Tests/MultiColumnLayoutTests.cs).

## Current-source `::before` and `::after` generated content

A selector may end in `::before` or `::after` (also the legacy `:before` and
`:after`, any case); the pseudo-element counts as a type selector for
specificity. Its winning `content` and `display` decide whether it generates a
box:

- `content` accepts `none`, `normal` and one or more strings (joined, CSS
  escapes decoded). `none` and `normal`, or `display:none`, generate nothing,
  so rules without `content` — `*,*::before,*::after{box-sizing:border-box}` —
  change nothing. `content` on an ordinary element changes nothing, as in a
  browser, and an `img` generates no pseudo-element box.
- By default the string is **inline text** at the start (`::before`) or end
  (`::after`) of its element's content, on report blocks, list items,
  paragraphs, inline text and table cells. It inherits from its element and
  takes its own declarations (`font-weight`, `color`, …) like a `span`, with padding, borders, margins,
  a background, rounded corners and `vertical-align`. `display:inline-block` gives it a width and height too, as for
  a bullet, a badge or a label column. `position`, `float` and `opacity` on it fail (`FPDF1201`, `FPDF1202`).
- In a `display:flex` container, or with `display:block` or `display:flex`
  on the pseudo-element, it is a **block box** — a flex item in a flex
  container — with the declarations of a `div`: `width`, `height`, `padding`,
  borders, backgrounds, `flex-grow` and the rest of the flex item properties.
  Block pseudo-elements are generated in report panels, list items and `body`
  outside tables; in paragraphs and tables they fail `FPDF1201`.

The centred divider of business templates works as written:

```html
<style>
.divider{display:flex;align-items:center;white-space:nowrap;gap:1rem}
.divider::before,.divider::after{content:"";flex-grow:1;height:1px;border-top:1px solid #edeff3}
</style>
<div class="divider">Account summary</div>
```

`content` takes strings, `counter()`, `counters()`, `attr()` and the quote keywords
(see the counters row of the property table). **Not supported:** `url()` in `content`,
and `display` other than `inline`, `inline-block`, `block`, `flex` and `none`
(`FPDF1201`); pseudo-classes
(including `:not(:empty)`) and selectors that continue after a pseudo-element
(`FPDF1203`); generated content on `hr`, `html`, `q` and table structure
(`FPDF1201`). `::first-letter`, `::first-line` and `::details-content` style only
colour, font properties and `background-color` (other box properties fail `FPDF1201`). See [`GeneratedContentTests`](../tests/FactsPDF.Tests/GeneratedContentTests.cs).

## Current-source flex containers

`display:flex` lays out the children of an ordinary report panel (`div`,
`section`, `article`, `header`, `footer`, `main`, `nav`, `aside`, `hgroup`,
`search`, `blockquote`, `figure`, `figcaption`, `address`, `dl`, `dt`,
`dd`), a paragraph or heading (outside table cells), an `li` or `body` as **flex items**, following CSS Flexible Box Layout
§9 for every `flex-direction` (`row`, `row-reverse`, `column`,
`column-reverse`) and `flex-wrap` (`nowrap`, `wrap`, `wrap-reverse`) value:

- **Line breaks.** A wrapping container breaks its lines as Chrome does: Chrome holds a size in
  units of 1/64 px and rounds a percentage down to one, so a half and three items of
  `16.666667%` (a Bootstrap `col-6` and three `col-2`) fit one line although they add up to more
  than 100%. NUnit: `FlexboxAlgorithmTests.PercentageItemsFitALineByChromesLayoutUnits`.
- **Paint order.** Chrome paints a flex item, a grid item and a float whole, one after the
  other, so one covers what another lets overflow onto it. Where items overlap, the page paints
  them in the same order: from the main start of the page to its end (a reversed row, column or
  wrap paints its last item or line first), then the items with `position:relative` or a
  `z-index`, by `z-index`. Such a document is written untagged with the warning `FPDF1106`.
  Refused (`FPDF1201`): an overlapping item that holds a positioned box, which Chrome paints above
  all the items; overlapping items that later content of the page also lies on; and overlapping
  items inside an inline block or a multi-column container. Overflow from one flex container onto
  another one is not checked. NUnit: `ItemPaintOrderTests.cs`.
- **Items.** Every child block, image and paragraph element is a flex item.
  Each inline child (`span`, `strong`, `a`, …) and each run of text between
  them becomes its own item, so `<li><span>Label</span><span>Value</span></li>`
  is a two-item row; whitespace-only text between items is dropped. A `span`
  item is the block it becomes in Chrome: it takes `width`, padding, borders,
  margins and a background, and may hold blocks (`.label{width:4cm}` on the
  first `span` of a label and value row). The other inline elements are items
  of their text only. A flex
  `li` is no longer a list item: it has no marker and is not numbered. A table
  is a flex item of its own in a row container, sized by its width and content
  ([tables as flex and grid items](tables.md#tables-as-flex-and-grid-items)).
  Item margins never collapse.
- **Main axis (row).** The flex base size comes from `flex-basis` (length,
  percentage of the container's content width, `em`/`rem`, `content`, or
  `auto`), else a definite `width`, else the item's max-content width measured
  with the same glyph advances, letter/word spacing and break opportunities the
  line wrapper uses. Items grow by `flex-grow` or shrink by `flex-shrink` ×
  base size through the flexible-length loop, clamped by `min-width`/
  `max-width` and by the automatic minimum (the min-content width, or a
  smaller `width`; zero for an item with `overflow` `hidden`, `scroll` or
  `auto`). `auto` margins take the free space first; `justify-content`
  then places the items: `normal`, `stretch` and `flex-start` pack at the main
  start (the right edge with `row-reverse`), `start` and `left` at the left
  edge, `flex-end` at the main end, `end` and `right` at the right edge, and
  `center`, `space-between`, `space-around` and `space-evenly` share the free
  space; `safe` and `unsafe` are accepted before a position. `column-gap` (or
  the `gap` shorthand's second value) inserts a fixed gap between items.
  `order` reorders items (stable for equal values). The `flex` shorthand
  accepts `none`, `auto`, one number (grow, with shrink 1 and a `0%` basis),
  and `grow shrink basis` in the CSS grammar; `flex-flow` accepts a direction
  and a wrap keyword in either order.
- **Lines.** With `wrap` or `wrap-reverse`, items are collected into lines in
  order: an item whose outer hypothetical size and the column gap no longer fit
  starts a new line (a line always holds at least one item), and each line
  resolves its flexible lengths on its own. Lines stack downwards with
  `row-gap` between them (a percentage of an automatic height is zero), or
  upwards with `wrap-reverse`. A multi-line container's free height — from its
  `height` or `min-height` — is shared by `align-content`: `normal`/`stretch`
  grow every line, `flex-start`/`flex-end` pack at the cross start or end
  (swapped by `wrap-reverse`), `start`/`end` at the top or bottom, `center`
  and the `space-*` values distribute it; `safe` and `unsafe` are accepted
  before a position. A single-line (`nowrap`) container has one line filling
  its height, so `align-content` does nothing there.
- **Cross axis (row).** Each item is laid out by the ordinary block layout at
  its resolved width. A line is as tall as its tallest item (or the
  baseline-aligned extents). `align-items` and `align-self` accept
  `normal`/`stretch` (a box or image without a `height` is laid out again at
  the line height), `flex-start`/`flex-end` (the line's cross start and end,
  swapped by `wrap-reverse`), `start`/`self-start` and `end`/`self-end` (top
  and bottom), `center`, `anchor-center` (centre, as for any box that is not
  absolutely positioned), `baseline`/`first baseline` (first text baselines;
  an item without text uses its border-box bottom), `last baseline` (last text
  baselines, the group flush with the line's bottom), and `safe`/`unsafe`
  before a position (`safe` falls back to `start` when the item overflows its
  line). With `wrap-reverse` a baseline-aligned group moves down until its
  lowest margin edge meets the line's bottom.
- **Column containers.** Items stack vertically with `row-gap` between them.
  An item's width is its `width`, else the container's content width when it
  is stretched (`align-self` `normal`/`stretch`, no `auto` side margin), else
  its fit-content width, clamped by `min-width`/`max-width`; `align-items`
  and `align-self` then place it horizontally (`baseline` behaves as
  `flex-start` and `last baseline` as `flex-end`, since the baselines run
  across this axis; `auto` side margins centre or push it). Its flex base
  size is `flex-basis` (a percentage of an automatic height counts as the
  content), else a definite `height`, else its content height at that width;
  the automatic minimum is the content height (or a smaller `height`). The
  container's main size is its `height`, else the items' sum clamped by
  `min-height` and `max-height`, so `flex-grow` fills a `min-height` and
  `justify-content` places items within a definite or minimum height.
  `column-reverse` stacks items from the bottom. A multi-line column container
  with a `height` wraps items into columns side by side, `column-gap` apart
  and placed by `align-content`.
- **Pagination.** The lines of a row container with an automatic height (one
  line or several), and the items of a column container with an automatic
  height, are separate units: the page may break between them, and the gap at
  a break is dropped. A unit that does not fit the rest of the page moves to
  the next page when each of its items is a single paragraph of at most three
  lines (as a browser moves it under the default `orphans`/`widows` of 2).
  Otherwise a row line is split between pages as Chrome splits it: every item
  is laid out again across the pages on its own (keeping its own orphans,
  widows and breaks), the line's slice on the first page reaches the bottom of
  that page, each later slice fills a page, and the last ends with the items
  that reach it; a stretched item's box is extended to the end of every slice.
  Splitting needs block and text items placed at the start of the line or
  stretched: a line with an image or table item fails `FPDF1302`, a centred or
  end-aligned item `FPDF1201`, and a fixed-height item (which never fragments)
  taller than the space left `FPDF1302`. An item taller than a page is split the
  same way. Every other container is one unit: a container with a `height` or
  a `min-height` that leaves free space, a column container's items when they
  do not fit, and any container whose visual order differs from document order
  (`order`, `wrap-reverse`, `column-reverse`); when it does not fit the rest of
  the page it fails `FPDF1302` unless it is one line of short items.
- **Overflow.** Items that cannot shrink below their min-content widths
  overflow the line, and a fixed-height single-line container's taller items
  overflow it, placed as Chrome places them: `justify-content` and
  `align-items` apply unsafely (`center` and `end` move items past the start
  edge), `safe` falls back to `start`, and `space-between` to `flex-start`; a
  line wider than the page shrinks the printed page as other overflow does.
  `space-around` and `space-evenly` on an overflowing line fail `FPDF1302`.
- **Reading order.** Boxes paint in order-modified document order, while text,
  list markers and figures are emitted in document order, so a Tagged PDF's
  structure keeps the items in DOM order as a browser's reading order does.
- **`html{display:flex}`** only centres a body narrower than a browser window.
  It (with its `justify-content`, `align-items`, `align-content`,
  `flex-direction`, `flex-wrap`, gaps and `width:100%`) is accepted where
  `body` is the single item and its max-content width fills the page, which
  makes it exactly the block layout; a narrower body fails `FPDF1201`.
- **Not supported:** `display:flex` on
  lists, a `p` directly in a table cell or the parts of an ordinary table (`FPDF1201`; a container inside a
  table cell is laid out, and so is a table made a block: see [display](#current-source-bounded-report-display-suppression)); images and tables as items of a column container,
  stretched items in a multi-line column container, `max-height` on a
  multi-line column container with an automatic height, `last baseline` in a
  `wrap-reverse` container, and content sizing of a multi-line column
  container with a `height` (`FPDF1201`); baseline values of `align-content`
  (`FPDF1202`); percentage vertical margins on flex items and a percentage `text-indent` in
  a content-sized item (`FPDF1201`).

Flex properties on elements that are not flex containers or items change
nothing, as in a browser; `align-content` on any element other than an
ordinary container element is validated and dropped. See
[`FlexLayoutTests`](../tests/FactsPDF.Tests/FlexLayoutTests.cs) and
[`FlexboxAlgorithmTests`](../tests/FactsPDF.Tests/FlexboxAlgorithmTests.cs).

## Current-source bounded report display suppression

This print-report subset accepts `display:none` on every element with a
box or inline content of its own: paragraphs, headings, `pre`, report
panels, `li`, `ul`/`ol`/`menu`, inline elements (`span`, `a`, `q`, `b` ...),
`br`, `img`, `svg`, form controls, `hr` and `table`, in lists and table cells
as well as in ordinary flow. `display:block` (single identifier;
`display:flex` is described in
[flex containers](#current-source-flex-containers)) is accepted
on paragraphs, headings, `pre`, report panels and `hr` anywhere, where it
changes nothing. An `li` with `display:block` has no marker and is not numbered. A `table` with `display:block`,
`flex` or `grid` (a responsive table, usually in a `max-width` media query) is laid out as a block, and so are its groups,
rows and cells, which must each be `block`, `flex`, `grid`, `none` or empty; a part that keeps its table display would stand in
anonymous table boxes and fails `FPDF1201`. A winning `none` suppresses the entire parsed subtree, and
the text around a removed element joins as if it were absent (no paragraph
boundary is left behind); a removed `li` is not numbered and a removed table
leaves the paragraph around it to continue. The HTML `hidden` attribute is
the user-agent rule `[hidden]{display:none}` on the same elements. No other
formatting context is implemented.

**CSS semantics:** Embedded `<style>` rules and inline declarations share
the existing specificity, source-order and `!important` cascade. `display`
does not inherit; a descendant `display:block` cannot resurrect an
ancestor whose whole subtree has been suppressed. CSS-wide `inherit`,
`initial`, `unset` are deliberately rejected (`FPDF1202`): their full
standard computed behavior would include unsupported inline formatting.
Unknown `display` values (`inline`, `inline-flex`, `grid`, `contents`, etc.),
multi-token values and functions also reject `FPDF1202`, including unmatched
selectors. All applicable declarations are validated even if they lose the
cascade. `display:none` on `html`/`body`, table rows, row groups, cells,
captions, columns and svg content rejects `FPDF1201`; `hidden` on `html`, `body`,
the table parts and `wbr` rejects `FPDF1103`.

**Table parts:** report stylesheets often restate the table-part display
values. Each table part accepts the one value that names what the table
already renders, and the page is byte-identical to the page without it:
`thead{display:table-header-group}` (the header rows repeat on every
table fragment), `tbody{display:table-row-group}`,
`tfoot{display:table-footer-group}` (the initial display: the footer rows
repeat at the foot of every fragment, as in Chrome) and
`tfoot{display:table-row-group}` (footer rows render once after the body
rows), `tr{display:table-row}` and `td,th{display:table-cell}`
([tables](tables.md#long-descriptions-across-pages)). Every other pairing of these
five keywords with an element (`thead{display:table-row-group}`,
`p{display:table-cell}` …) fails `FPDF1202` with the same message and
location as before. The value is checked while the stylesheet is parsed, like
every other `display` value: it is accepted only in a `style` attribute of that
table part, or in a rule whose every selector names that table part as its
subject element (`thead`, `.table tfoot`, `td,th`). A rule whose subject has no
element name (`.row{display:table-row}`, `*{…}`) or names another element fails
`FPDF1202` even when it matches nothing, so the first error on a page is
reported exactly as before
([`TablePartDisplayTests`](../tests/FactsPDF.Tests/TablePartDisplayTests.cs)).

**Actual rendering:** The reader parses and validates a hidden block and all
descendants first, then removes it from the parent document tree when closing
the element. It never reaches heading-keep lookahead, PDF font/glyph
measurement, width/height layout, outside margins, paint-command accounting,
decorations or page fragments. Visible siblings have the same positions, page
count and PDF bytes as a separately authored document that omits the hidden
block. Nested hidden sections, suppressed quotes and headings leave no blank
space. However, invalid markup/declarations, unavailable image resources,
CSS/input/depth budgets and other errors inside hidden markup are **not**
ignored: they fail using the pre-existing error codes and preserve any prior
destination bytes and position. The feature hides rendered output, not the
original source data; it is not an information-security boundary for HTML
input documents.

**HTML `hidden` attribute:** an empty `hidden` or `hidden="hidden"` (any ASCII
case) on these same blocks is the user-agent rule `[hidden]{display:none}`: it
sits below every author declaration, so the block is removed exactly as above
unless author CSS sets `display:block` on it. `hidden="until-found"` and other
values, and `hidden` on any other element (inline text, `html`/`body`, `img`,
`hr`, lists, tables and blocks inside them) fail `FPDF1103`
([`HiddenAttributeTests`](../tests/FactsPDF.Tests/HiddenAttributeTests.cs)).

**Excluded:** CSS `visibility`/`opacity`, list/table row
suppression, general `display` layout, flex/grid, CSS media queries, scripts,
reflow or animations. See the
[40-entry visible report](../examples/report-display-visibility.html),
[separate visible-only oracle](../examples/report-display-visibility-oracle.html),
`ReportDisplayTests` and the Native AOT stylesheet gate for measured
multi-page PDF parity and output-preserving failure cases. This source change
does not create a retained preview binary, customer distribution right, or
human-approved PDF reference.

## Overflow, clipping and line breaking

Text and boxes overflow as they do in Chrome instead of failing, and lines break where Chrome breaks them. Every
expectation below was read back from headless Chrome with the same font files (`OverflowAndLineBreakingTests.cs`).

**Line breaking.** Soft wrap opportunities come from the Unicode line breaking algorithm (UAX #14, Unicode 16
`LineBreak.txt`; `src/FactsPDF/Text/LineBreaker.cs`, generated data by `scripts/generate_line_break_data.py`). The rules are
checked against the Unicode `LineBreakTest.txt` conformance file, and then follow Chrome where it differs: a break is
allowed after every run of spaces whatever follows, two printable ASCII characters break by Blink's own table (read
back for every pair, with `word-break:normal` and `break-all`), a minus sign before a digit splits from a letter or digit
that precedes it only, and a hyphen or en dash that starts a word stays with the letter after it. Spaces hang at the end
of a line. CJK text breaks between ideographs, kana and Hangul syllables; closing punctuation never starts a line and
opening punctuation never ends one; small kana and the prolonged sound mark start a line (`line-break:auto|normal`) unless
`line-break:strict`, and `loose` also lets the iteration marks start one. `line-break:anywhere` breaks between any two
grapheme clusters. No dictionary is loaded, so scripts written without spaces (Thai, Lao, Khmer, Burmese) have no break
opportunities inside a word. A soft hyphen (`&#173;`) breaks the line and shows a hyphen (U+2010, or a hyphen-minus where the font
has no U+2010) only where it fits; `hyphens:none` removes it as a break opportunity, `hyphens:auto` needs a dictionary and fails `FPDF1202`.

**white-space.** `white-space` and its longhands `white-space-collapse` (`collapse`, `preserve`, `preserve-breaks`,
`break-spaces`) and `text-wrap-mode` (`wrap`, `nowrap`; `text-wrap:wrap|nowrap`) apply to every element, `span` and other
inline elements included. Preserved spaces and tabs keep their glyphs; spaces at a soft wrap hang (`pre-wrap`) or wrap too
(`break-spaces`), and trailing spaces count for alignment only before a forced break or at the end of the text. A tab runs
to the next multiple of `tab-size` (a number of space advances, default 8, or a length) from the start of the line, first-line
indent included. `word-break:keep-all` keeps letters, ideographs, kana and Hangul syllables together; `break-all` also
splits Latin words and digits (still honouring opening and closing brackets and quotes); `overflow-wrap:break-word|anywhere`
and `word-break:break-word` break a word only when no earlier opportunity fits.

**Overflow.** A word, line, box or image wider than its box overflows it instead of failing `FPDF1302`; a line always holds at
least one unbreakable unit. Content that spills past the right edge of the page area prints scaled down, as in Chrome: the
document is laid out again on a page as much wider as the overflow (at most 1.5 times) and printed at the original size; the page area is measured in whole CSS pixels, rounded up
(`PdfOptions.PrintShrink`). The overflow is Chrome's layout overflow, so the border box of every block counts whether it
paints or not (an unpainted `div` 350pt wide on a 260pt page area, 347 whole pixels, prints at 260.25/350, like a painted one); a margin does not
(`width:240pt;margin-right:60pt` fits), and nothing inside a box that clips (`overflow:hidden`) or transforms counts beyond
that box (measured on the Chrome 158 C15 reference pack, `shrink-*` cases). Overflow beyond that is cut off by the page. Page headers, footers and numbers cannot be combined
with a scaled page (`FPDF1302`). Zero-width spaces, joiners, the word joiner and variation selectors advance nothing and paint
nothing; a zero-sized image keeps an empty box (painting its own border and background when present, without drawing an image); supplementary Han (planes 2 and 3), CJK compatibility forms and the enclosed and radical blocks are accepted.

**overflow, overflow-x, overflow-y, text-overflow, visibility.** `overflow:hidden|clip` (and `visible`) on a block clips to
its padding box with a PDF clip path, one region per page the box spans; `clip` beside a visible axis clips one axis. A fixed
height lets content overflow it (or cuts it off with `hidden`), and the next block follows the box. `scroll` fails
`FPDF1201`, as does an axis computing to `auto` (explicit `auto`, or `hidden` beside `visible`) whose content overflows,
because Chrome prints the scrollbars and gives them room; `auto` over content that fits prints nothing extra. Clipping a box
with rounded corners fails `FPDF1201`. On an inline box and on table parts other than cells these properties do nothing or
fail as before. `text-overflow:ellipsis` ends a line that overflows its clipped block with an ellipsis (three full stops
where the font has no U+2026). `visibility:hidden|collapse` keeps the layout and paints no text, background, border, image or
list marker; a visible child of a hidden box paints. `visibility:hidden|collapse` declared on a table part fails `FPDF1201`, as does a hidden table whose cells have backgrounds or borders
(a hidden table without paint keeps its room and prints no text).
