### Fixed-column cell text-flow declarations (source candidate)

### Flex, grid and block display on paragraphs, headings, list items and tables

`display:flex` and `display:grid` lay out the children of a paragraph or heading, a block inside a paragraph or heading
splits its text onto lines of its own, `li{display:block}` drops the marker, and a responsive `table` whose parts are
`display:block`, `flex` or `none` in a media query is laid out as blocks. An unpainted flex or grid item wider than the page now
shrinks the printed page as a painted one does. The limits are in
[Blocks inside inline elements](css-stylesheets.md#blocks-inside-inline-elements).

### CSS Values 4 math functions and angle arithmetic

`CssMath` evaluates `abs()`, `sign()`, `round()` (`nearest`/`up`/`down`/`to-zero`), `mod()`, `rem()`, `sin()`, `cos()`, `tan()`, `asin()`, `acos()`, `atan()`, `atan2()`, `pow()`, `sqrt()`, `hypot()`, `log()` and `exp()` alongside `calc()`, `min()`, `max()` and `clamp()`, including angle arithmetic (`deg`/`grad`/`rad`/`turn`), math expressions inside `transform` functions (`rotate(acos(0.5))`, `scale(cos(60deg))`), `font-style: oblique <angle-math>`, and CSS colour channel angles. NUnit: `CssMathTests`, `CssColorChannelTests`.

Ordinary `td/th` in explicit-column reports now consume `white-space`, `overflow-wrap` and `word-break` directly, inherited by anonymous text and flat `p` children. Supported values control measured PDF text wrapping, overflow errors, repeat headers and page splits. [Multi-page report](../examples/report-cell-text-flow.html), independent [explicit-p oracle](../examples/report-cell-text-flow-oracle.html), [NUnit tests](../tests/FactsPDF.Tests/TableCellTextFlowTests.cs), source [19c6e35eb2987aa84fc7b5ff16b2ccad57630c60](https://github.com/KoalaFacts/FactsPDF/commit/19c6e35eb2987aa84fc7b5ff16b2ccad57630c60). No general table layout, list/inline declarations or unsupported modes; all three capabilities stay partial pending gates.

### Fixed-track cell first-line indents (source candidate)

The business-register row notes can now use `td.memo { text-indent:0.25em }` (with a computed cell font size) and a nested `p { text-indent:inherit }` or an overridden `0.5rem`. Instead of merely parsing the declarations, the computed first-line offset enters actual PDF text measurement and pagination. A 24-row multi-page synthetic source and independently written point-value oracle, real byte and coordinate comparisons and prior-output-protecting errors document the bounded feature: [example](../examples/report-cell-text-indent.html), [oracle](../examples/report-cell-text-indent-oracle.html), [tests](../tests/FactsPDF.Tests/TableCellTextIndentTests.cs). Code source [7282c0839235443ab49935cb0f2e8092117786a1](https://github.com/KoalaFacts/FactsPDF/commit/7282c0839235443ab49935cb0f2e8092117786a1). Existing `text-indent` compatibility entry remains **partial**; structural table elements, inline spans, negative/calc and unlimited indent are not supported.

## Attribute selectors on actual invoice/report fields

The renderer matches accepted HTML attributes with `[name]`,
`[name=value]`, `[name^=value]` (prefix), `[name$=value]` (suffix),
`[name*=value]` (substring), `[name~=value]` (complete whitespace-separated
word), and `[name|=value]` (exact or followed by a hyphen). Values may be CSS
identifiers or quoted strings, with optional `i` (ASCII-case-insensitive) or
`s` (case-sensitive) flags on comparisons. The default is case-sensitive.
HTML attributes are decoded before matching. `~=` uses ASCII whitespace only;
`|=` is useful for `lang` such as `en` or `en-AU`. Empty non-equality
operands deliberately reject. Empty equality strings are valid.

Supported attribute names are `id`, `class`, `title`, `lang`, `href`,
`src`, `alt`, `hidden` and nonempty `data-*` names. Attribute names are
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


### Computed table-track widths for invoice templates (source implementation)

Fixed-track `table` and `col` `width` values accept bounded `em`/`rem` without changing the explicit-column contract. Table `em` resolves against the table's final computed `font-size`; column `em` resolves against the inherited `colgroup` font size; `rem` uses `html`. Table padding accepts the same units. Real column widths, cell wrapping, backgrounds, borders, repeated headers and page breaks follow the measured values. [The multi-page invoice](../examples/report-table-relative-tracks.html) and its [point-based oracle](../examples/report-table-relative-tracks-oracle.html) must generate identical PDF bytes.

Only explicitly enumerated fixed columns (1–16) are supported. Column widths must still sum to the measured table content width within 0.001pt. No auto-width, relative row/group box lengths, independent cell widths, `calc()`, negative lengths or unsupported column decorations are added. Invalid geometry fails before altering the destination stream. This expands existing partial `width` and table box behaviour, not full CSS Tables.

## Last-line alignment for quotation text (source implementation)

`text-align-last:center` can centre the final line of a wrapped quote,
without centring its earlier lines; `text-align-last:justify` extends
retained spaces on final/explicit-break lines. This also paints real flat
table-cell text at computed PDF X positions. Default `auto` keeps prior
bytes. The [44-row report](../examples/report-last-line-alignment.html)
matches an [independent explicit-break control](../examples/report-last-line-alignment-oracle.html)
in [source PDF/geometry/error tests](../tests/FactsPDF.Tests/LastLineAlignmentReportTests.cs).
See the [bounded CSS contract](css-stylesheets.md#bounded-pdf-last-line-alignment-source-implementation).
Source `09a186b4e6f33355db3014ef0b0fcd61df224bc3`; independent review and current-head checks are separate.

# FactsPDF feature notes

Detailed notes for each bounded HTML/CSS capability added to the development
source, grouped by area. Each note states exactly what is supported, what is
deliberately rejected, and where the example report, oracle and test evidence live.

All notes describe **current source only**: none of them implies a public
package, a new private candidate, human PDF approval or distribution rights.
For the overview and quick start, see the [README](../README.md); for the
authoritative CSS contract, see [CSS stylesheets](css-stylesheets.md).

## Contents

- [Stylesheets](#stylesheets)
- [Colours](#colours)
- [Borders and rounded corners](#borders-and-rounded-corners)
- [Text, fonts and typography](#text-fonts-and-typography)
- [White space and line wrapping](#white-space-and-line-wrapping)
- [Lengths, margins and spacing](#lengths-margins-and-spacing)
- [Report panels and box sizing](#report-panels-and-box-sizing)
- [Images](#images)
- [Tables and lists](#tables-and-lists)
- [Report elements](#report-elements)
- [Pages, pagination and document properties](#pages-pagination-and-document-properties)
- [.NET SDK](#net-sdk)
- [Diagnostics](#diagnostics)

## Stylesheets

### Initial-value reset declarations

Stylesheets copied from report templates often reset layout properties the engine does not implement. `float:none`, `overflow`/`overflow-x`/`overflow-y:visible`, `visibility:visible` and `text-shadow`/`filter`/`clip-path`/`backdrop-filter:none`, `mix-blend-mode:normal`, `isolation:auto`, `font-feature-settings` (also `-webkit-`/`-moz-`)/`font-variation-settings`/`font-variant-ligatures`/`font-variant-numeric`/`font-stretch:normal`, `font-optical-sizing:auto`, `font-size-adjust:none` (Tailwind preflight puts the first two on `html`), `font-variant` and its `-caps`/`-east-asian`/`-alternates`/`-position` longhands at `normal` (email and print template resets), `font-language-override`/`font-variant-emoji`/`font-palette:normal` and `text-emphasis`/`text-emphasis-style:none` (no language glyph forms, emoji switches, palettes or emphasis marks are applied), `direction:ltr`, `unicode-bidi:normal`, `writing-mode:horizontal-tb`, `text-orientation:mixed` and `text-combine-upright:none` (only left-to-right horizontal text is laid out; `direction:rtl`, `writing-mode:vertical-rl` and other values fail `FPDF1202`), `column-gap`/`row-gap`/`gap:normal` (no flex, grid or multi-column container exists there; `gap:1rem 2rem 3rem` fails `FPDF1202`; the column properties are now laid out, see [multi-column layout](css-stylesheets.md#multi-column-layout)), `text-overflow:clip`, `line-clamp`/`-webkit-line-clamp:none` and `box-decoration-break`/`-webkit-box-decoration-break:slice` (nothing clips overflow and split boxes already paint as slices; `ellipsis` and `clone` fail `FPDF1202`), `rotate`/`scale`/`translate`/`perspective:none`, `transform-style:flat` and `mask`/`mask-image`/`-webkit-mask`/`-webkit-mask-image`/`shape-outside:none` (nothing is transformed, masked or shaped; `rotate:45deg`, `preserve-3d` and `url()` fail `FPDF1202`), `hanging-punctuation:none`, `hyphenate-character`/`text-underline-position:auto` and `text-spacing-trim:normal` (nothing hangs, hyphenates automatically or trims CJK spacing, and underlines sit where the renderer puts them; `first`, `'-'`, `trim-start` and `under` fail `FPDF1202`), `background-attachment:scroll`, `background-blend-mode:normal`, `background-origin:padding-box`, `container-type:normal` and `container:none` (a gradient already scrolls with its box and no container query is evaluated; `fixed`, `multiply`, `content-box` and `inline-size` fail `FPDF1202`), `aspect-ratio:auto` and the mask longhands at their initial values (`mask-repeat:repeat`, `mask-size:auto`, `mask-origin`/`mask-clip:border-box`, `mask-mode:match-source`, `mask-composite:add`, `mask-type:luminance`; images keep their pixel ratio and no mask is applied, so `16 / 9`, `no-repeat`, `cover` and `alpha` fail `FPDF1202`), the animation timeline and view-transition resets (`animation-composition:replace`, `animation-timeline`/`view-timeline-inset:auto`, `animation-range`/`animation-range-start`/`animation-range-end:normal`, `scroll-timeline`/`scroll-timeline-name`/`view-timeline`/`view-timeline-name`/`timeline-scope`/`view-transition-name`/`view-transition-class:none`, `scroll-timeline-axis`/`view-timeline-axis:block`; no animation runs and the page is never scrolled or navigated, so `animation-timeline:scroll()`, named timelines and `view-transition-name:header` fail `FPDF1202`), the anchor positioning and top-layer resets (`anchor-name`/`anchor-scope`/`position-area`/`position-try`/`position-try-fallbacks`/`overlay:none`, `position-try-order:normal`; every box stays in normal flow and nothing reaches a top layer, so `anchor-name:--tip`, `position-area:top center`, `position-try:flip-block` and `overlay:auto` fail `FPDF1202`), the screen and UI resets (`interpolate-size:numeric-only`, `reading-flow:normal`, `field-sizing:fixed`, `dynamic-range-limit:no-limit`, `caret`/`caret-animation`/`caret-shape:auto`; nothing animates, no caret is drawn, form fields keep fixed sizing and colours stay standard range, so `interpolate-size:allow-keywords`, `field-sizing:content` and `caret-shape:block` fail `FPDF1202`), the text box and paint resets (`text-wrap-style`/`text-box-edge:auto`, `text-box-trim:none`, `text-box`/`paint-order`/`math-style`/`math-shift:normal`; lines break greedily, line boxes are never trimmed, glyphs carry no stroke and no MathML layout runs, so `text-wrap-style:balance`, `text-box-trim:trim-both` and `paint-order:stroke` fail `FPDF1202`), the intrinsic-size and transform-box resets (`contain-intrinsic-size` and its `-width`/`-height`/`-block-size`/`-inline-size` longhands at `none`, `transform-box:view-box`; size containment and transforms never apply, so `contain-intrinsic-size:auto 300px` and `transform-box:fill-box` fail `FPDF1202`), box offsets (`top`, `right`, `bottom`, `left`, `inset` and the logical insets) at `auto` and `border-image`/`border-image-source:none` (offsets never move a `position:static` box and no border image is painted; `top:0` or `border-image:url(a.png) 30` fail `FPDF1202`), `border-collapse:separate` (`border-spacing`, `empty-cells` and `caption-side` are now laid out, see [tables](tables.md#border-spacing-and-empty-cells)), `offset-path:none`, `offset-rotate`/`offset-anchor:auto`, `initial-letter:normal` and `text-emphasis-color:currentcolor` (no box follows a motion path, no drop cap is drawn and no emphasis mark is painted; `offset-rotate:90deg`, `initial-letter:3` and `text-emphasis-color:red` fail `FPDF1202`), `zoom:normal`/`1`/`100%` (old clearfix rules), `contain:none`, `content-visibility:visible` and `line-break`/`text-justify`/`image-rendering:auto`, plus CSS-wide keywords, are now accepted on any element and change nothing: the PDF is byte-identical to the page without them. Any other value of these properties still fails with `FPDF1202`, also in unmatched rules; positioning, floats, clipping, hiding, stacking (other than [paint effects](#paint-effects-opacity-transforms-and-box-shadows)), text shadows, filters, OpenType features, variation axes, optical sizing, aspect adjustment, font width selection, zoom, containment, content skipping, alternative line breaking or justification and image interpolation control are not implemented ([property scope](css-stylesheets.md#property-scope), `InitialValueNoOpTests.cs`).

### Interaction-only declarations

Web stylesheets reused for reports often set `cursor:pointer`, `user-select:none`, `pointer-events:none` or `resize:none`. These only affect pointer interaction on a screen, so any single keyword value of the four properties (and CSS-wide keywords) is now accepted on any element and dropped: the PDF is byte-identical to the page without them. `-webkit-`/`-moz-`/`-ms-user-select` are aliases of `user-select`, and `-webkit-user-drag`, `-webkit-touch-callout` and `-ms-overflow-style` keywords are dropped the same way, as is `speak` (`speak:none`/`never` in icon-font stylesheets), which only steers aural rendering. `font-synthesis:none` (and its `-weight`, `-style`, `-small-caps` and `-position` longhands at `none`) and `text-decoration-skip-ink` at `auto` or `none` (Vite's starter `:root` and Bootstrap's `abbr` reset write them) are dropped too, since the renderer synthesizes no face and skips no ink; `font-synthesis:weight` and `text-decoration-skip-ink:all` fail. `quotes` at `auto`, `none`, `match-parent` or pairs of strings is dropped as well, since no `q` element or quote content is accepted, so no quotation mark is inserted (`font-kerning` is a real property now: [kerning and default ligatures](#kerning-and-default-ligatures)). The legacy `text-decoration-skip` and `-webkit-text-decoration-skip` (`objects` on links in normalize.css 7 and Bootstrap 4) accept `none`, `auto` or `objects` the same way, since no atomic inline sits in a line; `ink` or `spaces` fail. Cursor images, unknown keywords and other prefixes still fail ([property scope](css-stylesheets.md#property-scope), `InteractionOnlyCssTests.cs`, `ScreenGestureHintTests.cs`).

Almost every copied stylesheet sets `font-family` (`body{font-family:"Helvetica Neue",Arial,sans-serif}`, normalize.css `pre{font-family:monospace,monospace}`). FactsPDF never discovers fonts: without registered families every list falls back to the fonts you supply (or the standard Courier fallback), exactly as a browser falls back when none of the named families is installed, and the PDF is byte-identical to the page without the declaration. Register families to have the names select real faces ([font families](#font-families-generic-families-and-font-face)). Malformed lists fail `FPDF1202` ([property scope](css-stylesheets.md#property-scope), `InteractionOnlyCssTests.cs`).

Print stylesheets almost always add `-webkit-print-color-adjust:exact` (or `print-color-adjust:exact`) so browsers keep backgrounds when printing. FactsPDF always paints colours and backgrounds exactly as declared, so both names (and the deprecated `color-adjust`) accept `exact` or `economy` and drop the declaration; the PDF is byte-identical to the page without it (`PrintColorAdjustTests.cs`). `economy` only permits a renderer to drop backgrounds or lighten colours to save ink; FactsPDF never does, so `economy` keeps every background, exactly as `exact` does. Print resets often add the non-standard `background-color-adjust:exact` next to them (`*{print-color-adjust:exact !important;color-adjust:exact !important;background-color-adjust:exact !important}`); it is a further alias with the same values and errors, while `-webkit-background-color-adjust` still fails `FPDF1201`. Tailwind preflight and modern-normalize put `-moz-tab-size:4;tab-size:4` on `html`; no tab stop reaches a page (collapsed tabs become spaces, preserved tabs fail `FPDF1305`), so `tab-size` and `-moz-tab-size` accept a non-negative number or length and are dropped, while other values fail `FPDF1202` (`TabSizeTests.cs`).

CSS resets and site stylesheets commonly set `-webkit-font-smoothing:antialiased`, `-moz-osx-font-smoothing:grayscale` and `text-rendering:optimizeLegibility`. These only steer how a screen rasterises glyphs, which a PDF leaves to its viewer, so any keyword value of the three is accepted on any element and dropped; the PDF is byte-identical to the page without them. Other values fail `FPDF1202` (`FontSmoothingHintTests.cs`).

normalize.css and most resets start with `html{-webkit-text-size-adjust:100%}`. It only stops mobile browsers from inflating text, which never happens to a PDF page, so `text-size-adjust` and its `-webkit-` spelling (and the `-ms-`/`-moz-` spellings normalize.css v3/v4 adds) accept `auto`, `none` or a non-negative percentage and drop the declaration; the PDF is byte-identical to the page without it (`TextSizeAdjustTests.cs`).

Resets also clear native control styling with `-webkit-appearance:none` / `appearance:none` on buttons and inputs. The renderer draws no native widgets, so `appearance` and its `-webkit-`/`-moz-` spellings accept any CSS UI 4 keyword and drop the declaration; the PDF is byte-identical to the page without it (`AppearanceTests.cs`).

Animation-ready and mobile stylesheets add `backface-visibility:hidden` (often `-webkit-` prefixed) and `touch-action:manipulation`. A back face only shows under a 3D transform, which the renderer never applies, and touch gestures never reach a PDF, so both accept a single keyword and drop the declaration; combined `touch-action` values still fail `FPDF1202` (`BackfaceTouchActionTests.cs`).

The same stylesheets add `will-change:transform` (or a list such as `transform, opacity`) as a compositor hint. A written PDF page never animates, so `will-change` accepts `auto` or a comma-separated list of property names and drops the declaration (`WillChangeTests.cs`). Component and animation CSS also sets `transform-origin` (`top left`, `50% 50%`, `0 0`) beside the transform it pivots; the only accepted transform is `none`, so a well-formed origin (one or two positions and an optional length, also `-webkit-transform-origin`) moves nothing and is validated and dropped (`TransformOriginTests.cs`).

They also add `transition:all .2s ease` or `transition:none` to buttons, links and panels. A written PDF page is never restyled, so `transition` and its five longhands accept a well-formed transition list and drop the declaration; malformed lists still fail `FPDF1202` (`TransitionTests.cs`).

Likewise `animation:spin 1s linear infinite` and its eight longhands (and `-webkit-` spellings) accept a well-formed animation list, and a well-formed `@keyframes` / `@-webkit-keyframes` rule (one name; `from`, `to` or 0–100% keyframes holding declarations, at the top level or inside `@media print`) is accepted. A page is printed at animation time zero, so an animation that names the keyframes shows their first (or last) state exactly as Chrome prints it; states between the keyframes and keyframe values the renderer cannot draw (`opacity:0`) fail `FPDF1202` (`AnimationKeyframeStateTests.cs`). Malformed animation values fail `FPDF1202` and malformed keyframes rules `FPDF1204` (`AnimationTests.cs`).

Resets and app stylesheets set `html{scroll-behavior:smooth}`, `overscroll-behavior:none`, `-webkit-overflow-scrolling:touch` or `scrollbar-width:thin`. A PDF page never scrolls, so `scroll-behavior`, `overscroll-behavior` (and its `-x`/`-y`/`-inline`/`-block` longhands), `overflow-anchor`, `-webkit-overflow-scrolling` and `scrollbar-width` accept one keyword and are dropped; other values fail `FPDF1202` (`ScrollOnlyPropertyTests.cs`). Docs and utility stylesheets offset anchored headings with `scroll-margin-top:4rem` or `scroll-padding-top:80px`; a PDF page is never scrolled to an anchor, so `scroll-margin` and `scroll-padding` with their side and axis longhands accept well-formed lengths (and `auto` or percentages for padding) and are dropped, while malformed values fail `FPDF1202`; carousel and slider CSS adds `scroll-snap-type:x mandatory`, `scroll-snap-align:start` and `scroll-snap-stop:always`, whose keywords are dropped the same way. Mobile resets add `-webkit-tap-highlight-color:transparent` (or `rgba(0,0,0,0)`), forms `accent-color`/`caret-color`, and app shells `scrollbar-color`/`scrollbar-gutter:stable`; these accept `auto`, their keywords or a well-formed colour, alpha included, and are dropped (`UiColourPropertyTests.cs`). Modern stylesheets also declare `color-scheme:light dark` and `forced-color-adjust:none`; a PDF page has no preferred or forced colour scheme, so well-formed values are dropped and malformed ones fail `FPDF1202` (`ColorSchemeHintTests.cs`).

### The `:root` pseudo-class

Design-token stylesheets put their page-wide settings on `:root`. It matches the root `html` element and renders exactly like the same rule on `html`, with pseudo-class specificity (0,1,0) instead of a type selector's (0,0,1), so `:root{color:navy}` beats a later `html{color:maroon}`. It also works in compound and descendant selectors (`html:root`, `:root p`, `:root > body`). A page without an `html` tag matches through the implied `html` element. Pseudo-classes other than the structural ones and `:not()`, and pseudo-elements, still fail with `FPDF1203` ([sources and selectors](css-stylesheets.md#sources-and-selectors), `RootPseudoClassTests.cs`).

### Structural pseudo-classes and :not()

Report stylesheets stripe and edge their tables with
`.table tbody tr:nth-of-type(even) td`, `tr:first-of-type` and
`tr:last-of-type`, and hide separators with `.divider:not(:empty)`; each such
rule failed the whole page with `FPDF1203`. `:first-child`, `:last-child`,
`:only-child`, `:first-of-type`, `:last-of-type`, `:only-of-type`,
`:nth-child()`, `:nth-last-child()`, `:nth-of-type()`, `:nth-last-of-type()`
(`odd`, `even` and An+B), `:empty` and `:not()` with compound arguments now
match the elements Chrome matches, with class-level specificity (`:not()` takes
its most specific argument). Every element counts as a sibling, including
`style` and the dropped `script` and `template`, and document-level content is
counted where the HTML parser puts it. `:empty` treats whitespace as content,
as Chrome does. The `of S` form, complex `:not()` arguments, other
pseudo-classes, pseudo-elements and An+B values beyond ±1,000,000,000 fail
`FPDF1203`; a matched rule's unsupported declaration still fails as
before (`tr{background-color}` `FPDF1201`, `gap:1rem` `FPDF1202`)
([exact contract](css-stylesheets.md#structural-pseudo-classes-and-not),
`StructuralPseudoClassTests.cs`).

### Implied html, head and body

A page without `html`, `head` or `body` tags still has those elements, as the
HTML parser builds them: `body > p`, `html body p`, `:root p` and
`body{color:navy}` now match such a page (and content after `</body>`) as in
Chrome, where before they silently matched nothing. `meta`, `link` and `base`
before body content go into the implied `head` instead of failing `FPDF1101`.
An implied `body` without box declarations adds no box, so unstyled pages render
unchanged; a repeated `head` or `html` start tag with attributes fails `FPDF1101`,
while attributes on a repeated `body` start tag merge into the existing body as
the HTML parser does ([exact contract](css-stylesheets.md#implied-html-head-and-body),
`ImpliedDocumentElementTests.cs`). Rows written directly in a `table` (or after
its `colgroup`, `caption` or `thead`) go into a `tbody` the parser implies, so
they render exactly like the same rows in an explicit `tbody` and match
`tbody > tr` selectors. The `html` and `body` background is the page canvas:
Chrome prints it over the page content area, clipped at the page margins, and so
does FactsPDF (white or transparent paints nothing). With `html{display:flex}` a
`body` wider than the page (such as `width:210mm` on A4 with margins) shrinks to
the page like a flex item, where before it failed `FPDF1302`
(`ImpliedTableBodyAndCanvasTests.cs`).

### HTML tree construction

Pages read with the tree the HTML parser builds (`HtmlTreeBuilderTests.cs`,
`CharacterReferenceDecodeTests.cs`, `HtmlEncodingTests.cs`,
[exact contract](css-stylesheets.md#html-tree-construction)):

- Omitted end tags print as Chrome prints them: `<ul><li>A<li>B</ul>`,
  `<dl><dt>T<dd>D</dl>`, `<p>A<div>B</div>`, `<p>A<hr>`, `<h1>A<h2>B</h2>`,
  cells, rows and row groups closed by the next table part, implied `tbody`,
  `tr` and `colgroup`, and every element still open at the end of the input.
  Stray end tags (`</div>` with nothing to close, `</img>`) are ignored as the
  parser ignores them; `</p>` without an open `p` inserts an empty paragraph and
  `</br>` is a `br`, as in Chrome. A nested `form` start tag (while the parser's
  form element pointer is set) and a repeated `head` start tag are ignored with
  their attributes. Where the parser would reopen a formatting element in the
  next block (`<p><b>A<div>`) or move content in front of a table, the page
  still fails `FPDF1101`.
- All 2,231 named character references, legacy names without a semicolon,
  numeric references with the tokenizer's replacements and the attribute-value
  rule; an unknown name such as `&bogus;` prints as written instead of failing
  `FPDF1104` (that code is retired).
- `meta charset` and `http-equiv=content-type` accept every label of UTF-8,
  UTF-16 and windows-1252 (`latin1`, `iso-8859-1`, `ascii`); the CLI sniffs a
  byte order mark and the meta prescan and decodes those encodings. Other
  encodings fail `FPDF1103`.
- `title`, `meta`, `link` and `base` are accepted in body (hidden, as in Chrome);
  `role`, `aria-*`, `tabindex`, `inert`, microdata and the other global
  attributes that print nothing are accepted everywhere and selectable.
- `lang` drives `:lang(fr)`; a `q` in a language other than English fails
  `FPDF1103` instead of printing English quotation marks. Declarative shadow
  DOM (`template shadowrootmode`) still fails `FPDF1103`.

### Custom properties and var()

Design-token stylesheets declare colours, font sizes and spacing once as custom properties (`:root{--brand-700:#b3261e;--brand:var(--brand-700);--space-6:12pt}`) and use them everywhere with `var()`: `font-size:var(--font-3) !important`, `padding:var(--space-3) var(--space-6)`, `border-top:2px solid var(--brand)`, `style="padding: 0 var(--space-6)"`. Custom properties cascade, inherit and accept `inherit`/`initial`/`unset`; `var()` works in every supported property, shorthands included, with fallbacks and nested references, and the page renders byte-identical to the same page with the values written out ([example](../examples/report-custom-properties.html) with 71 tokens and its [literal oracle](../examples/report-custom-properties-oracle.html)). Where a browser would quietly unset a declaration (a reference with no value and no fallback, a used reference cycle, a value the property does not accept after substitution) FactsPDF fails with `FPDF1202` at that declaration; doubling or deep reference chains fail with `FPDF1205` ([custom properties](css-stylesheets.md#custom-properties-and-var), `CustomPropertyTests.cs`).

### CSS-wide keywords: revert and substituted keywords

`revert` and `revert-layer` work on every property in both modes: the element renders as if the author had declared nothing for that property, so the renderer's user-agent defaults or inheritance apply, and the presentational hint of that property is discarded as in Chrome (`ol{list-style-type:revert}` ignores `type="a"`). A `var()` fallback or substitution that yields one CSS-wide keyword applies as that keyword (`color: var(--x, inherit)`, `var(--x, revert)`), and a custom property set to `revert` or to a substituted `inherit` takes its parent's value ([cascade](css-stylesheets.md#cascade-and-inheritance), `RevertKeywordTests.cs`, `CustomPropertyTests.cs`).

### Font-relative lengths: ex, ch, lh and rlh

Box lengths (`width`, `min-`/`max-width`, `height`, padding, margins, border widths where em is accepted) and the text lengths `text-indent`, `letter-spacing` and `word-spacing` accept `ex`, `ch`, `lh` and `rlh` wherever `em` and `rem` are accepted. `ex` is the x-height of the element's first font (OS/2 `sxHeight`, as Chrome reads it), `ch` the advance of "0" in that font (half an em when the font has no "0"), `lh` the element's computed line height and `rlh` the line height of `html`; the built-in font uses Courier's metrics. An element whose declarations use these units is computed on its own, never from the shared computed-box cache. `rex`, `rch`, `cap`, `ic` and the other font-relative units still fail FPDF1202. Tests: `FontMetricLengthUnitsTests`.

### Font-size keywords and spacing ranges

`font-size` keywords use Chrome's size table for a 16px medium: `xx-small` 6.75pt, `x-small` 7.5pt, `small` 9.75pt, `medium` 12pt, `large` 13.5pt, `x-large` 18pt, `xx-large` 24pt, `xxx-large` (and `-webkit-xxx-large`) 36pt; `larger` and `smaller` scale the parent by 1.2. The earlier CSS 2 factors (7.2pt to 14.4pt) were not what Chrome prints. `letter-spacing` takes nonnegative lengths up to 1000pt (a safety bound, previously 24pt); negative and percentage letter spacing stay refused. Parity kind `block-box-model`.

### Text height per platform

`MatchChromeOn(ChromePlatform.Windows)` or `--chrome-platform windows|macos` places text at the height Chrome gives it on that system; the default is Linux on every machine. The tables each platform reads are in [font styles](font-styles.md#text-height-per-platform). A `line-height` and the page position of every line round as Chrome rounds them ([user-agent stylesheet](css-stylesheets.md#user-agent-stylesheet)).

### Font size, line height and word spacing ranges as in Chrome

`font-size` takes zero and any positive size: the 1–144pt bound is gone, an absolute size may be below 1pt, and the computed size is clamped to Chrome's maximum of 10000px (7500pt); a line taller than the page fails at layout (`FPDF1302`) like any other oversized line. Text of `font-size:0` is laid out, keeps the room of an explicit `line-height` and paints nothing, as in email templates that close the gaps between inline blocks; a relative size below 1pt paints at its computed size, as Chrome applies no minimum font size when it prints. `line-height` takes any non-negative value, zero and multipliers above 10 included, plus `ex`, `ch`, `lh` (the parent's line height, as CSS Values 4 defines it inside `line-height`) and `rlh`. `word-spacing` takes negative lengths (em, rem, ex, ch and calc() too) and has no upper bound; percentages are invalid in Chrome and fail. An `ex`, `ch`, `lh` or `rlh` term now resolves against the font wherever it stands in a multi-term value (`object-position:2ex 0`, `transform-origin:1ch 3pt`); before, only a final term did. Tests: `FontSizeRangeTests`, `LineHeightUnitsTests`, `WordSpacingTests`, `ObjectFitTests`, `TransformOriginTests`.

### Viewport units in the font shorthand, print units in the CLI and SVG lengths

The `font` shorthand resolves viewport units for its size and line height like the longhands (`font:5vw/2vw serif`); math functions inside it still fail `FPDF1202`. The CLI options `--margin`, `--page-width` and `--page-height` accept `pc` and `q` with the other print units. SVG length attributes (`width`, `height`, `x`, `r`, `stroke-width` ...) accept the absolute CSS units `pt`, `pc`, `in`, `cm`, `mm` and `q` besides user units and `px`; `em`, `ex`, viewport units and percentages on shape geometry there still fail `FPDF1103`, and viewport units in `@page` descriptors fail `FPDF1202`. `transition` and `transition-timing-function` (and the animation easing) accept `linear()` with two or more stops. Tests: `CssMathTests`, `CliPageMarginTests`, `InlineSvgTests`, `TransitionTests`.

### Sibling combinators, nesting, layers, math and viewport units

`+` and `~` select by element siblings (`SiblingCombinatorTests.cs`); style rules nest with `&`, relative selectors and nested `@media print`/`@layer` (`CssNestingTests.cs`); `@layer` orders the cascade with `!important` reversal and `revert-layer` (`CascadeLayerTests.cs`); `calc()`, `min()`, `max()`, `clamp()` and `vw vh vmin vmax` resolve against the element and the page area (`CssMathTests.cs`). The `width` and `height` attributes of `img`, and the `width` attribute of `table`, `td`, `th`, `col` and `colgroup`, are presentational hints below every author declaration (`HtmlDimensionAttributeTests.cs`); `on*` attributes are accepted and ignored and `<div/>` opens a div like `<div>` (`HtmlSyntaxLeniencyTests.cs`); `padding:auto` and percentage border widths are invalid CSS (`InvalidPaddingAndBorderWidthTests.cs`). Selectors Level 4 match as Chrome 158 does: `:is()`, `:where()`, `:has()`, complex `:not()`, `:nth-child(... of S)`, `:lang()`, `:dir()`, `:link`, the never-matching print states (`:hover`, `:focus`, `:visited`, `:target`, ...), namespaces and `@namespace`, escaped identifiers, any attribute name, a nesting selector anywhere, and conditional group rules read as rule lists (`SelectorMatchingTests.cs`, [contract](css-stylesheets.md#selectors-level-4)). Details in [css-stylesheets.md](css-stylesheets.md).

### Strict and non-strict CSS

Strict mode stays the default: every CSS construct FactsPDF does not render exactly fails with its `FPDF` code. Non-strict mode (`Pdf.Write().WithStrict(false)`, CLI `--strict false` or `--strict=false`) drops CSS that is invalid per the CSS specifications exactly as a browser drops it, so a stylesheet written for browsers with a typo or a stray vendor prefix still renders: an unknown property (`colr:red`, `-moz-transform`) or at-rule (`@frobnicate`), a value its property cannot take (`color:bogus`, `padding:-4pt`, five `margin` values), an invalid selector list (the whole rule), CSS Syntax errors (bad strings, stray braces) and `var()` declarations invalid at computed-value time (which compute as `unset`). Each is reported as a `PdfWarning` with the code, message and location strict mode throws (`WithWarnings(handler)`; the CLI prints `warning FPDF1201: … Location: line 4, column 6.` and exits 0), in source order and bounded by `MaxCssWarnings`. Valid CSS FactsPDF does not implement (`position:absolute`, `:hover`, `@font-face`, `display:flex`) still fails in both modes, and declarations written directly inside `@media` keep failing because Chrome drops the following rule with them, and so does every limit. The page renders byte-identical to the same page with the dropped CSS removed. Invalidity is decided by superset grammars, Chrome's property list and the specifications' selector and at-rule names, checked against Chrome 158 (no vector the grammars reject is accepted by Chrome); what cannot be proven invalid fails as in strict mode ([contract](css-stylesheets.md#strict-and-non-strict-css), `NonStrictCssTests.cs`).
Strict mode stays the default: every CSS construct FactsPDF does not render exactly fails with its `FPDF` code. Non-strict mode (`Pdf.Write().WithStrict(false)`, CLI `--strict false` or `--strict=false`) drops CSS that is invalid per the CSS specifications exactly as a browser drops it, so a stylesheet written for browsers with a typo or a stray vendor prefix still renders: an unknown property (`colr:red`, `-moz-transform`) or at-rule (`@frobnicate`), a value its property cannot take (`color:bogus`, `padding:-4pt`, five `margin` values), an invalid selector list (the whole rule), CSS Syntax errors (bad strings, stray braces) and `var()` declarations invalid at computed-value time (which compute as `unset`). Each is reported as a `PdfWarning` with the code, message and location strict mode throws (`WithWarnings(handler)`; the CLI prints `warning FPDF1201: … Location: line 4, column 6.` and exits 0), in source order and bounded by `MaxCssWarnings`. A `style` element with a non-CSS `type` (`text/less`, `text/css; charset=utf-8`) is not a stylesheet in browsers, so non-strict mode ignores the whole element with a warning. Valid CSS FactsPDF does not implement (`position:absolute`, `@font-face`, `display:flex`) still fails in both modes, and every limit; declarations written directly inside `@media` are dropped together with the rule after them, as Chrome drops them. The page renders byte-identical to the same page with the dropped CSS removed. Invalidity is decided by superset grammars, Chrome's property list and the specifications' selector and at-rule names, checked against Chrome 158 (no vector the grammars reject is accepted by Chrome); what cannot be proven invalid fails as in strict mode ([contract](css-stylesheets.md#strict-and-non-strict-css), `NonStrictCssTests.cs`).

### Unused framework rules in non-strict mode

Non-strict mode no longer fails for valid CSS FactsPDF does not implement when it sits in a style rule that selects no element. Business templates that link Bootstrap or a Tailwind build carry more than a thousand such rules (floated grid columns, negative row margins, blurred shadows on components the page never uses), and each of them refused the whole document although none could change a printed pixel. The rule now fails only when one of its selectors matches an element, with the same code, message and location as before; a matched rule fails even when a later declaration would win the cascade. Strict mode, the default, still validates every declaration of every rule. No warning is reported for an accepted rule, and the page renders byte-identical to the same page without those declarations ([contract](css-stylesheets.md#strict-and-non-strict-css), `NonStrictCssTests.cs`).

### Horizontal margins on tables

A totals table pushed to the right with `margin-left:auto`, a table centred with `margin:0 auto` and a table indented by a fixed margin are now laid out instead of refused. Fixed margins narrow the room the table lays out in; an auto margin takes the room the table's used width leaves (all of it on one side, half on each for two), in a panel and in a cell of another table too. Fourteen samples (right, centred, fixed, collapsed borders, captions, nested, in a padded panel) match Chrome's positions and page pictures. A fixed margin beside a percentage table width, an inline-table and a flex or grid item still fail ([contract](css-stylesheets.md), `TableHorizontalMarginTests.cs`).

### Images sized by a percentage in tables and flex items

`<img style="width:100%; max-width:300px">` in a table cell, the header of the most copied HTML invoice template, and Bootstrap's `img-fluid` (`max-width:100%`) inside a flex column no longer fail with `FPDF1302`. The column or item is sized from the image's natural width and may shrink below it, and the image then takes its percentage of the result, as Chrome does. Inline svg elements with a percentage width follow the same rule. Details: [automatic column widths](tables.md#automatic-column-widths).

### Invoice templates with running headers, sized logos and short tables

Four changes for the same family of invoice and packing-slip templates, each compared with Chrome's print:

- **`content: element(header)` in a page-margin box.** These templates are written for print tools that move a `position:running()` element into the page margin. Chrome implements neither, so it leaves the element in the flow and drops the `content` declaration. Non-strict mode now does the same and reports the declaration as a warning; strict mode still fails `FPDF1202`.
- **Percentage coordinates in an inline `svg`.** `<rect width="100%" height="100%">`, `<circle cx="50%" cy="50%" r="20%">`, `<line x2="100%">` and `<ellipse>` resolve against the `viewBox` size, or against the size the `svg` is laid out at when it has no `viewBox`: horizontal values against the width, vertical values against the height, and a radius against the diagonal divided by the square root of two. A percentage in an `svg` without a `viewBox` inside a `clipPath` or under an opacity below 1 fails `FPDF1103`.
- **Margins on an image or `svg` that is a flex item.** `header svg{margin-right:.5cm}` in a `display:flex` row now moves the next item, `margin-left:auto` pushes the image to the far side, and a vertical margin makes the line taller. In a grid container such a margin still fails `FPDF1201`.
- **A short table that does not fit the rest of its page** is split between rows instead of moving whole to the next page (see [tables](tables.md)).

### Templates without a doctype (non-strict mode)

A template saved as a bare fragment, with no doctype and no `html` element, is read by a browser in quirks mode, exactly like a full document without a doctype. Non-strict mode now lays both out by the quirks line rules (strict mode keeps the standards rules for every input). One of those rules is new: a line that holds only images is as tall as the images, with no room for descenders under them, so a logo alone in a `div` no longer pushes the rest of the page down by the descent of the block's font. Text beside the image brings the usual line height back.

Four more quirks-mode rules apply to such a template, as in Chrome:

- A `table` does not take its text style from outside. Its font size starts over at `medium`, and its font weight, font style, font variant, line height, white space and text alignment start over at their initial values, so `body{font-size:10pt}` alone leaves the cells at 16px. A rule on the table or its cells still applies. The text colour is inherited from the table's parent (Chrome takes it from the `body`, which differs only when an element between the two sets a colour).
- A `height` on a `td` or `th` is the height of the cell's border box, whatever `box-sizing` says, so the padding and borders are not added to it.
- The default margin above a paragraph, heading, list, `blockquote`, `dl` or `pre` that opens the `body` or a cell is dropped, also through plain `div`s around it, and so is the default margin below a paragraph that ends a cell. `<td><p>Text</p></td>` is therefore as tall as `<td>Text</td>`. A margin the stylesheet sets, a margin behind padding or a border, and a margin after other content all stay.
- The `width` and `height` of a text `input` or a `textarea` are those of its border box, unless the stylesheet sets `box-sizing`, so its padding and borders are not added to them.

A doctype is found behind comments and an XML declaration, as a browser finds it. A document written as XML, which starts with an XML declaration or has the XHTML namespace on its `html` element, has no quirks mode and is laid out by the standards rules even without a doctype.

### Legacy doctypes read in no-quirks mode

Templates exported by older tools start with an HTML 4.01 Strict, XHTML 1.0 Strict or XHTML 1.1 doctype. A browser reads those in no-quirks mode, the mode FactsPDF lays out, so they are now accepted and print exactly as the HTML5 doctype prints. The mode is decided by the HTML Standard's algorithm (name, public and system identifiers, the quirks and limited-quirks lists); a doctype that selects quirks or limited-quirks mode still fails `FPDF1101`. All 24 tested doctypes were checked against Chromium's `document.compatMode` and the limited-quirks table-cell line height ([contract](css-stylesheets.md), `DoctypeTests.cs`).

### Framework boilerplate: screen-only queries, sticky tests, @charset and @-ms-viewport

A document that links Bootstrap no longer fails on the stylesheet's own boilerplate. Media queries and `@supports` conditions are three-valued, as the specifications define them: a feature or test FactsPDF cannot answer is unknown, and a condition that is decided without it is evaluated (`@media screen and (-webkit-min-device-pixel-ratio:0)` never applies when printing, whatever the ratio; `(color:red) or (display:ruby)` holds). A condition that depends on the unknown still fails `FPDF1204`; in non-strict mode its block is carried instead and fails only for a rule in it that selects an element, so `@supports ((position:-webkit-sticky) or (position:sticky)){.sticky-top{…}}` prints as nothing on a page without that class. `@charset "UTF-8";` inside a style element is accepted in both modes, and the viewport at-rules Chrome never implemented (`@-ms-viewport`, `@viewport`, `@-webkit-viewport`) are unknown at-rules: dropped with a warning in non-strict mode. Each verdict was checked against Chromium's `matchMedia`, `CSS.supports` and CSSOM ([contract](css-stylesheets.md#media-queries-supports-and-container), `MediaQueryTests.cs`, `SupportsRuleTests.cs`, `NonStrictCssTests.cs`).

### Print media queries, @supports and external stylesheets

Stylesheets written for the web now print the way Chrome prints them. `@media` (and the `media` attribute of `style` and stylesheet `link` elements) is evaluated as Chrome evaluates it when printing: `print` and `all` match and `screen` does not, `not`/`only`/`and`/`or` combine conditions, and `width`, `height`, `aspect-ratio` (with `min-`/`max-` and the range syntax `(400px <= width < 700px)`) and `orientation` read the page area, while `color`, `monochrome`, `color-index` and `grid` take a colour page's fixed values. A responsive `@media (max-width:600px)` block therefore applies on an A4 page exactly when Chrome applies it, and a `@media screen` block is skipped instead of failing. `@supports` answers as Chrome's grammar does (true for a declaration FactsPDF compiles, false for one the specifications prove invalid). `<link rel="stylesheet">` and `@import` (with `layer`, `supports()` and media) apply stylesheets the caller supplies by their exact href with `WithStylesheet(href, css)` or `--stylesheet href=path`; nothing is ever downloaded. An `@container` size query never holds, since no element is a size container (`container-type` is always `normal`), and its block is dropped as Chrome drops it. Media features whose print value is not modelled (`hover`, `resolution`, `prefers-*` …), undecidable `@supports` tests, `@container` style and scroll-state queries, stylesheets that were not supplied and import cycles fail `FPDF1204` ([media queries](css-stylesheets.md#media-queries-supports-and-container), [external stylesheets](css-stylesheets.md#external-stylesheets-and-import), `MediaQueryTests.cs`, `SupportsRuleTests.cs`, `ExternalStylesheetTests.cs`).

### Media features with @page, constant print features, picture sources and in-document links

Four gaps between FactsPDF and Chrome's print output are closed. Media queries that read the page
area (`width`, `height`, `aspect-ratio`, `orientation`) now work beside an `@page` size or margin:
the stylesheets are read again against the page area the `@page` rules leave, as Chrome's print
viewport is; a page size that depends on those queries, and `em` page margins on a non-initial root
font size, fail `FPDF1204`. The discrete features Chrome reports as constants when it prints are
modelled: `scripting: enabled`, `update: none`, `prefers-color-scheme: light`, `no-preference` for
`prefers-reduced-motion`, `prefers-contrast` and `prefers-reduced-transparency`, and
`forced-colors: none` ([media queries](css-stylesheets.md#media-queries-supports-and-container),
`MediaQueryTests.cs`). An `img` or `picture` draws the image Chrome selects when that needs no
device pixel ratio (one `srcset` candidate without a descriptor or with `1x`, PNG/JPEG source
types), and `usemap` is accepted as the no-op it is on paper ([srcset, picture and image
maps](images.md#srcset-picture-and-image-maps), `PictureSourceTests.cs`); before, a `source`
Chrome would draw was ignored. In-document `#name` links jump to named destinations at the target
block ([in-document links](css-stylesheets.md#scoped-inline-hyperlink-styling-source-only),
`FragmentLinkTests.cs`). A `style` element inside a paragraph or inline element now applies like
any other (`StylesheetTests.cs`).

### Print-only stylesheet rules for business reports (source-only)

Reusable report stylesheets can now wrap existing supported CSS in **`@media print { ... }`** or **`@media all { ... }`**. For example:

```html
<style>
  @media print {
    .invoice { padding:8pt; background:#edf4fa; border:2pt solid #315f82 }
    .invoice p { margin:0; color:#27618b; font-size:11pt }
  }
</style>
<section class="invoice"><p>Inspection completed</p></section>
```

Unlike parse-only CSS, these scoped rules participate in ordinary source order, specificity, inheritance and `!important`, and change **real PDF fonts, text layout, box paint and pagination**. No browser is needed. Full print media queries are now evaluated (see [Print media queries, @supports and external stylesheets](#print-media-queries-supports-and-external-stylesheets)); a block that does not match when printing is ignored, as Chrome ignores it.

The [44-record multi-page print report](../examples/report-print-media.html) is compared against a [separately written inline-style PDF oracle](../examples/report-print-media-oracle.html), with NUnit, supplied TrueType, managed CLI, Native AOT qpdf/Poppler and protected failure/retry checks. Bounded engine source [`70f37e7e`](https://github.com/KoalaFacts/FactsPDF/commit/70f37e7e881bade30851ecaa06528a27813f0403). This is not full CSS Media Queries, a public package, new private binary, human PDF approval or a customer licence.

## Colours

### Computed currentColor for brand-consistent reports (source-only)

Report templates can reuse one text colour for solid paint:
`color:currentColor` preserves the **computed inherited parent text ink**;
`background:currentColor` and `background-color:currentColor` paint the
**final computed colour on that element**. Existing border and decoration
`currentColor` values continue through the same opaque PDF ink path.
Stylesheet/inline cascade, `!important`, inheritance, real font metrics,
nested panels and page continuation are honoured.

The [48-entry inspection report](../examples/report-current-colour.html) and
[independently authored HEX control](../examples/report-current-colour-oracle.html)
must emit identical PDF bytes. Tests cover font roles, managed API/CLI,
pagination, text geometry and preserved output on invalid input. Native
Linux/Windows AOT probes additionally inspect qpdf/Poppler text/coordinates.
No alpha, system colours, `color:transparent`, gradients, URLs or general CSS
Color are implied. Implementation [`3dbcded4`](https://github.com/KoalaFacts/FactsPDF/commit/3dbcded4f5d39b16b79bbff7aac4132305659d4a).
This is source-only, not a revised private candidate, public package,
human PDF approval or permission to distribute.

### Standard opaque CSS named colours for printable reports (source-only)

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
`color:transparent`, system/theme colours, arbitrary `currentColor`,
alpha blending, gradients and unsupported selectors/elements still reject.
Implementation source [`c9138808`](https://github.com/KoalaFacts/FactsPDF/commit/c9138808d785986712f17e977fa2371854cb6aed).
Exact-head CI, independent review, private software, human reference approval
and customer permission remain separate; no public release is implied.

### Bounded percentage RGB colours for business reports (source-only)

Report templates may now use `rgb(20%,40%,60%)`, `rgb(10% 25% 50%)`
and `rgba(0%,50%,0%,1)` in the existing colour, background, border and
text-decoration paint slots. Exactly **three percentage channels** (0–100%,
fractional values allowed) are converted to 8-bit opaque PDF RGB; midpoint
conversion rounds to the nearest byte with ties up. The existing three
integer-channel forms still work. CSS specificity, `!important`, inheritance,
real PDF text/paint, pagination, resources and previous-output protection
use the same established engine paths.

Mixed percentage/integer channels, decimal *numeric* channels, transparency
(any alpha other than exactly `1` or `100%`), nesting, `calc()` and general
CSS Color remain unsupported;
unrecognized syntax rejects with `FPDF1202`, including unmatched rules.
This is not a general CSS Colors or alpha-compositing implementation.

[48-entry real paginated report](../examples/report-rgb-percent-colours.html) and
[independently authored HEX control](../examples/report-rgb-percent-colours-oracle.html)
target exact PDF byte, searchable body, page/position, managed API/CLI,
Linux/Windows Native AOT qpdf/Poppler and failure/recovery equivalence.
Implementation source [`6a79f3f6`](https://github.com/KoalaFacts/FactsPDF/commit/6a79f3f69f381f39a2cfb83bc2aa505e34c0af0d).
Actual CI, independent review, retained preview binary, human approval
and customer distribution are separate checks; no release is implied.

### Bounded opaque HSL report colours (source-only)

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
geometry and original-output recovery. No transparency (alpha other than
exactly `1` or `100%`), nesting, gradients or general CSS Color: unsupported values
fail `FPDF1202`. Implemented in source `ee5af1a67d8aa88fa23da281ea6ab23414f9ef22`; exact-head CI,
independent review, private software, human approval and customer
distribution remain separate.

### Modern colour functions

`lab()`, `lch()`, `oklab()`, `oklch()` and `color(srgb | srgb-linear | display-p3 | a98-rgb | prophoto-rgb | rec2020 | xyz | xyz-d50 | xyz-d65)` convert to sRGB as Chrome writes them into its PDF (XYZ with Bradford adaptation, channel-wise clipping to the sRGB gamut), with alpha (`ModernColorTests.cs`). They work in SVG `fill`, `stroke` and `color` attributes as well, and their channels may be calc()/min()/max()/clamp() of numbers and percentages.

### The full rgb(), hsl() and hwb() channel grammar

`rgb()`/`rgba()` and `hsl()`/`hsla()` read every channel form Chrome reads: the legacy comma form (rgb channels all numbers or all percentages, hsl saturation and lightness percentages) and the modern space form, where numbers and percentages mix freely, `none` is a missing channel or alpha (painted as zero) and hsl saturation and lightness may be plain numbers. Fractional channels round half up to a byte; out-of-range channels clamp (rgb to 0-255 or 0-100%, saturation and lightness to 0-100%); any finite hue is reduced modulo 360 degrees; calc(), min(), max() and clamp() of numbers and percentages fold into a channel or the alpha. `hwb()` is new: whiteness and blackness adding up to 100% or more give the grey w / (w + b), otherwise the pure hue scaled by 1 - w - b and lifted by w. The same forms reach SVG paint attributes and the validated UI colour properties (`caret-color` ...). Relative colour syntax (`from`), system colours and angles inside a math function fail `FPDF1202`; `light-dark()` uses its light branch (print prefers the light scheme), and `color-mix()` mixes two sRGB colours with optional percentages and premultiplied alpha; `rgb(1%,2,3)` (mixed legacy channels), `none` in the legacy form and a comma-separated `hwb()` are invalid in Chrome too. Tests: `CssColorChannelTests`.

### Aspect ratio, text justification, justification of blocks, text fill and value functions

- `aspect-ratio: <ratio>` (and `auto <ratio>`) on a block with auto height uses the used inline size as a preferred height: the content height is the width divided by the ratio, and taller content still grows the box. The ratio applies to the content box, or the border box under `box-sizing:border-box`; `inherit` works, while inline boxes accept and drop the property. With a height that is a length and an auto width the ratio gives the width instead (blocks, floats, absolutely positioned boxes and inline-blocks; a flex or grid item written so fails `FPDF1201`).
- `text-justify: none | inter-word | inter-character | distribute` works with `text-align:justify`: `none` leaves wrapped lines ragged, `inter-word`/`auto` stretch word spaces as before, and `inter-character`/`distribute` give every gap between typographic characters the same extra advance (implemented as per-glyph letter spacing so the PDF positions match Chrome).
- `justify-self: center | end` (also through `place-self`) now positions a normal-flow block-level box inside its containing block when its used width leaves free space; flex and grid items already used these longhands.
- `-webkit-text-fill-color` paints glyphs (and list markers) with a fill colour independent of `color`: decorations and borders keep `color`, `currentcolor` follows `color`, and the property inherits and supports CSS-wide keywords, `var()` and alpha colours.
- `env(name, fallback)` resolves Chrome’s desktop safe-area environment variables to `0px` and substitutes the fallback for other unknown variables; `symbols(cyclic | fixed "<symbol>")` in `list-style-type` prints the symbol with Chrome’s space suffix; `light-dark()` and `color-mix(in srgb, ...)` are supported in colour values as described under modern colour functions.
- `@scope (<selector>) { ... }` restricts inner rules to descendants of the scope root; `@property --name { syntax; inherits; initial-value }` makes `var(--name)` fall back to the registered initial value when the custom property is not declared; `@counter-style name { system: cyclic | fixed; symbols: "<string>"; suffix: "<string>"; }` turns a one-symbol custom counter style into the marker for `list-style` and `list-style-type`.
- `clip-path` clips a report panel, paragraph or heading (and flex/grid items) to a basic shape (`inset()`, `circle()`, `ellipse()`, `polygon()`, `path()`, `xywh()`, `shape()`) and/or geometry box (`border-box`, `padding-box`, `content-box`, `margin-box`, `fill-box`, `stroke-box`, `view-box`) with a real PDF clipping path over the box's background, border, text, markers and descendants. Inline text, list items, table cells, replaced elements and shapes on boxes spanning pages fail `FPDF1201`; `url()` references fail `FPDF1202`; rounded inset/xywh corners and circle radius keywords fail `FPDF1201`.
- `text-shadow` paints one or more offset copies of a text run's glyphs behind it (default colour `currentcolor`, optional colour before or after the lengths, inherited, `calc()`/`min()`/`max()`/`clamp()` lengths); `0 0` shadows and coloured same-position shadows reproduce Chrome's double-painted antialiasing. Nonzero blur radii and `inset` fail `FPDF1202`.
- `font-variant-caps: small-caps | all-small-caps | petite-caps | all-petite-caps | unicase | titling-caps` uses the font's own capitals when it has them (`smcp`, `c2sc`, `pcap`, `c2pc`) and otherwise synthesises Chrome's caps rendering: `small-caps`/`petite-caps` turn lowercase letters into uppercase glyphs (`ß` into `SS`) at 0.7 of the font size rounded to whole CSS pixels, `all-small-caps`/`all-petite-caps` scale the whole run (spaces included), `unicase` scales everything except lowercase letters, and `titling-caps` is a no-op on faces without a titling feature. Synthesised capitals of one size kern with each other, in `all-*` only capitals with capitals and lowercase letters with lowercase letters. The two capitals of a `ß` get `letter-spacing` once. A letter whose capital needs a combining mark (`ΐ`) uses its simple mapping. `font-variant` accepts these caps keywords with optional `common-ligatures` and resets caps for `normal`/`common-ligatures`.
- `-webkit-text-stroke`, `-webkit-text-stroke-width` and `-webkit-text-stroke-color` paint the glyph outline over the normal fill in a second stroke-only text pass (round miter limit 4, so large strokes do not throw spikes), inheriting width and colour. Widths accept lengths (`em`, `rem` and math functions included) and Chrome's `thin`/`medium`/`thick`, 1/48, 3/48 and 5/48 of the font size; the shorthand accepts width and/or colour and resets an omitted width to 0. Colour-only rules are therefore no-ops, as in Chrome.
- Outlines now paint `outline-style:auto` (Chrome's rounded white-underlay focus ring independent of `outline-width`), banded `groove`/`ridge`/`inset`/`outset` styles in `currentcolor` using Blink's light/dark shades, and outlines on inline boxes, list items, tables, images and the `@page` content area. Outline host and currentcolor restrictions were removed; `CssOutlineAutoAndHostsTests` pins the new paint.
- `text-emphasis-style`, `text-emphasis-color` and the `text-emphasis` shorthand draw Chrome's emphasis marks above every non-space typographic character at 0.5em: filled/open dot, circle, double-circle, triangle and sesame map to their Unicode marks, a string uses only its first scalar, and the shorthand accepts an optional colour while resetting an omitted colour to `currentcolor`. Marks follow inherited text colour or `text-emphasis-color`; a mark missing from the embedded face falls back to the font's own `.notdef` tofu instead of failing. Blink's emphasis overhang layout is reproduced: a line grows upwards by what a mark reaching 1.3em above the baseline lacks in room, counting the space under the text of the line before or, for a first line, its own top padding and the margin above it (with a second increment for a visible list marker).
- `::first-letter` and `::first-line` (double- or legacy single-colon) paint their `color`, font properties and `background-color` across the first typographic character or first line of a paragraph/heading; `::details-content` does the same for a details' content block. Backgrounds are real filled rectangles behind the run glyph box (font ascent/descent and advance width); other box properties on these style-only pseudo-elements fail `FPDF1201`.
- The individual transform properties `translate` and `scale` compose with `transform` in CSS order (translate, scale, then the transform list) and share its transform-origin, stacking context and paint-effect path. Plain lengths, percentages and numbers are accepted, `calc()` numbers resolve for `scale`, and identity values paint as absent.
- Report text decorations on embedded faces follow the lines Chrome prints, on whole CSS pixels: the automatic thickness is a tenth of the font size (at least 1px), the underline starts half its thickness (at least 1px) below the baseline, line-through is centred on a third of the rounded font ascent, and overline sits on top of that ascent. Built-in PDF core fonts use calibrated fallbacks (underline 0.05em below the baseline, line-through 0.395em above it, overline above the font ascent). `text-decoration-line` accepts all visible line combinations plus deprecated `blink` (ignored in print), `grammar-error` (light-grey 5pt wavy marker) and `spelling-error` (red wavy marker).
- Atomic inline boxes (`display:inline-block`, `inline-flex`, `inline-grid`) now apply their own opacity and transforms on the outer line page, so translated or scaled badges inside paragraphs render instead of failing `FPDF1302`. `text-emphasis` skips punctuation and space separators like Chrome, leaving comma/full-stop marks off the text.
### Opaque `rgb()` and `rgba(…,1)` colours (source-only)

Controlled report templates can use opaque `rgb(35, 68, 107)`, `rgb(35 68 107)` and `rgba(35,68,107,1)` for text, backgrounds and solid borders, and hex with a fully opaque alpha (`#23446bff`, `#abcf`) wherever hex is accepted (`OpaqueAlphaHexColorTests.cs`). These produce the same painted PDF as matching hex colours; gradients still fail explicitly.

### Translucent colours

A translucent colour such as `border-top:1px solid rgba(164, 176, 195, 0.2)` no
longer fails the page. `rgba()`/`hsla()` (comma alpha or `/ alpha`, a number or
a percentage), `#rgba`/`#rrggbbaa` and `transparent` paint everywhere FactsPDF
paints a colour: text, backgrounds, solid/dashed/dotted and rounded borders,
outlines, text decorations and list markers. Alpha is clamped to 0–1 and
rounded to one byte as Chrome rounds paint alpha; each translucent paint selects
a constant-alpha ExtGState (`/ca` fill, `/CA` stroke) that the page declares
once per alpha, so it composites over what is painted below it as in Chrome.
Alpha 1 keeps the opaque PDF bytes; alpha 0 paints nothing (`color:transparent`
and `outline-color:transparent` are accepted for that). Malformed
alpha (`none`, a unit) still fails `FPDF1202` (`TranslucentColourTests.cs`,
[exact contract](css-stylesheets.md#translucent-colours)). See [bounded CSS colours](css-stylesheets.md#current-source-opaque-rgb-colours-for-reports) and the [print report example](../examples/report-print-spacing.html).
For a fontless case-formatting example with a preserved proper-name span, see the
[report case labels](../examples/report-case-labels.html).

### Paint effects: opacity, transforms and box shadows

Report panels, paragraphs and headings now print `opacity`, `transform` with `transform-origin`, and
`box-shadow` as Chrome does instead of failing `FPDF1202`. A faded card (`opacity:.6`) is one PDF
transparency group, so its text and background fade together; a rotated stamp or a scaled seal
(`transform:rotate(-8deg)`, `scale(.8)`, any 2D function, and 3D functions flattened as Chrome
prints them) is one `cm` about its origin; a card shadow (`box-shadow:2pt 2pt #ccc`, `inset`,
spread, several layers) is painted exactly, and the soft shadow of a card or invoice box
(`box-shadow:0 0 10px rgba(0,0,0,.15)`) is blurred with the kernel Chrome's own PDF uses,
along rounded corners too, and so is the inner shadow of a field or well
(`box-shadow:inset 0 1px 1px rgba(0,0,0,.075)`). Like Chrome, a translucent or transformed box
is a stacking context that paints after the content around it. Inset shadows blurred by more than 60pt, effects on inline
text, list items and table parts, effects inside flex or grid items, perspective projections and
transformed boxes that span pages or leave the page area fail explicitly. An animation that fades
in (`@keyframes fade{from{opacity:0}}`) now prints its time-zero state, as Chrome does
([exact contract](css-stylesheets.md#paint-effects-opacity-transform-and-box-shadow),
`PaintEffectTests.cs`).

## Borders and rounded corners

### Computed em/rem borders on printable report boxes (candidate source)

Border widths now accept bounded nonnegative `em` and `rem` through the
existing physical and LTR logical width longhands, 1–4 value `border-width`,
and per-side / all-side border shorthands. `em` resolves from the final
computed font size of the painted element; `rem` uses the computed HTML root
(or configured initial size without `html`). The final points drive PDF
border strokes, content-box deductions, text placement, repeated fixed-track
table headers and page fragments. No border shorthand parsing without paint.

This extends the same supported border targets (ordinary report boxes,
bound images, fixed-column `table` and `td/th`), not structural `col`,
`tr` or inline elements. Percentages, negative lengths, `calc()` and
relative `outline-width`/corner radii remain rejected. Winning values that
compute beyond 14,400pt fail `FPDF1202`; impossible content geometry fails
`FPDF1302`, with prior output retained. See the actual HTML-to-PDF point
oracles and negative tests in `FontRelativeBorderWidthTests.cs`.

### Transparent border edges

`border-color: transparent` (longhands, the 1–4 value `border-color`
shorthand and the `border`/`border-*` shorthands) keeps the edge's width in
layout and paints nothing, so `border:4pt solid transparent` places content
exactly like `padding:4pt` and the background shows through the edge. A later
colour, or a `border` shorthand that omits the colour, makes the edge visible
again. Outlines still reject `transparent` (`FPDF1202`). See
`TransparentBorderColorTests.cs`. `border-style: hidden` on a border edge equals
`none` (no width, no paint; FactsPDF has no collapsing table borders), while
`outline-style: hidden` still fails `FPDF1202` (`HiddenBorderStyleTests.cs`).

### `background: none`

The `background` shorthand accepts a single `none` (any case), the common reset:
it clears an earlier fill exactly like `background: transparent`.
`background-color: none` still fails `FPDF1202` (`BackgroundShorthandTests.cs`).

### Linear gradients

`background: linear-gradient(135deg, #1e3a8a, #3b82f6)` and `background-image` paint one linear gradient
on panels, paragraphs, lists, tables, cells and inline boxes, as a vector shading with Chrome's
gradient line, stop rules and premultiplied fades to `transparent`. Radial, conic and repeating
gradients, several layers and gradients that do not fill their box still fail. See
[the contract](css-stylesheets.md#linear-gradient-backgrounds) (`LinearGradientTests.cs`).

### Background images

`background: url(logo.png) no-repeat right top / 120px` paints a supplied PNG, JPEG or GIF image, or a `data:`
URL, with every `background-size`, `background-position` and `background-repeat` value placed as Chrome
places it. SVG backgrounds and boxes that continue on another page still fail. See
[the contract](css-stylesheets.md#background-images) (`BackgroundImageTests.cs`).


### Report-panel outline paint (source-only)

Use `outline:2pt dotted #285d91;outline-offset:3pt` on an ordinary
`div/section/article/blockquote` outside list/table ancestry. The
`outline-width/style/color` longhands are independent cascade winners;
shorthand omission resets width/style/ink to medium/none/currentColor.
`!important` and CSS-wide `inherit/initial/unset` are supported.
The visible PDF stroke is outside the border box: it does not consume
layout width, shift searchable text or change page count. Side outlines
continue on page fragments, with top/bottom strokes only on first/last
fragments. Default/none preserves existing PDF bytes.

Widths are zero or 0.2–6pt; offsets 0–12pt. Both use physical
pt/px/mm/cm/in/pc/q only. Solid/dashed/dotted/none and opaque ink are
accepted; negative, percentage, alpha, gradient and rounded-corner outlines
reject, preserving output. Outside scoped panels no outline is ever painted,
so resets that remove one (`a{outline:none}`, `img{outline:0}`,
`outline-style:none|initial|unset`, any width, colour or offset) are dropped
and leave the PDF bytes unchanged; an outline style that could paint there
(`solid`, `dashed`, `dotted`, `inherit`) still fails `FPDF1201`
(`OutlineNoneResetTests.cs`). This is not full CSS Outline.

[44-record report](../examples/report-outlines.html),
[independent longhand oracle](../examples/report-outlines-oracle.html),
[NUnit/CLI/TrueType/negative tests](../tests/FactsPDF.Tests/ReportOutlineTests.cs),
and native AOT/qpdf/Poppler verification exercise the actual PDFs.
Core source `bc30878b275c6dc3f6fdf0fe2b33366277a4c30c`.


### LTR logical border component styling for business reports (source-only)

Use `border-inline-width:2pt 4pt`, `border-block-style:solid dashed`,
`border-inline-color:rebeccapurple #315f82`, or individual
`border-inline-start-width`, `border-inline-end-style`,
`border-block-start-color` and corresponding component sides.
These **18 bounded CSS property spellings** map LTR inline-start/end to
physical left/right and block-start/end to top/bottom. Paired components
take one or two values; single sides take one value. Every width,
solid/none/dashed/dotted style, and opaque colour uses the existing
validated physical-border rendering path. `inherit`, `initial` and
`unset` stand alone and apply per side; `!important`, physical
longhands, existing shorthands and source order cascade independently.

The [44-entry PDF report](../examples/report-logical-border-components.html)
and [separately authored physical-border oracle](../examples/report-logical-border-components-oracle.html)
test actual painted strokes, geometry, page breaks, text order, supplied
TrueType, API/CLI, Linux/Windows native qpdf/Poppler and protected
invalid-to-success recovery. Unknown values also reject in unmatched
stylesheet rules. RTL, vertical writing, new applicable elements, alpha,
logical corner radii and the full CSS Borders specification remain
unsupported. First implemented in source
[`99328f07`](https://github.com/KoalaFacts/FactsPDF/commit/99328f071395d5d7cc1eedad9138f05ee118fb0f);
this is not a new package, approved reference PDF or distribution grant.

### LTR logical borders for printable report cards (source-only)

Controlled horizontal left-to-right report layouts may use `border-inline`
and `border-block` for paired side strokes, or
`border-inline-start`, `border-inline-end`, `border-block-start` and
`border-block-end` for a single side. In this explicitly LTR model,
inline-start/end map to **left/right** and block-start/end to **top/bottom**.
Each accepts the same existing width/style/opaque colour terms as a physical
`border-left` or `border-top`, in any order, or one CSS-wide
`inherit`/`initial`/`unset` keyword. Omitted components reset to the
same physical border defaults; each affected width, style and colour
participates independently in the actual CSS cascade.

```html
<section style="padding:8pt;border-inline:2pt solid #315f82;
                border-block-end:1pt dashed rebeccapurple">
  <p style="margin:0">Service inspection complete</p>
</section>
```

The [44-entry paginated report](../examples/report-logical-borders.html) and
[explicit physical-side control](../examples/report-logical-borders-oracle.html)
exercise real PDF borders, content positions, page fragmentation, TrueType,
API/CLI, Linux/Windows native qpdf/Poppler and protected errors. No RTL,
vertical writing modes, logical border-width/style/color subproperties,
CSS Borders in general, arbitrary alpha, or additional applicable elements
are claimed. Source implementation [`6916ef5d`](https://github.com/KoalaFacts/FactsPDF/commit/6916ef5da96068c167690ef3a0b5f1c94d41f255).
This is not a newly distributed/private binary or human/customer approval.

### Current-source dashed and dotted report borders

Business report panels and existing decorated text, image and table boxes may
use `border:2pt dashed #28557a`, `border:2pt dotted #a3452e` or individual
`border-*-style` values. Dashed edges use bounded PDF dash strokes; dotted
edges use round-cap PDF strokes. Width, colour, padding, containing width and
page continuation use the existing box model; a side's dash pattern restarts
per page fragment, while only the first and last fragments paint their top
and bottom edges. Unstyled and solid-border reports retain their legacy PDF
bytes. Rounded borders are documented below.

See the [76-record real report](../examples/report-patterned-borders.html),
[scope and failure contract](css-stylesheets.md#current-source-bounded-patterned-report-borders),
and [Native AOT geometry/recovery evidence](../scripts/verify_native_feature_paths.py).

### Double, groove, ridge, inset and outset borders

`border-style` (and the side, logical and shorthand forms) accepts `double`, `groove`, `ridge`,
`inset` and `outset` on every element whose borders FactsPDF paints, inline boxes, list items and
separated table cells included. A box with such a side paints every side as a filled polygon
mitred at the corners, as Chrome does: `double` is two stripes of round(width / 3) whole pixels
(solid below 3px), `groove` and `ridge` two halves with the outer one (width + 1) / 2 pixels,
`inset` and `outset` one band dark on the top and left or on the bottom and right. The shades
follow Chrome's formula for every colour (measured for 26 colours in Chrome 158): Blink's
`Color::Dark()` and `Color::Light()`, with colours near black lightened first and colours near
white kept as their own lit shade; a `currentcolor` two-tone side prints `#9a9a9a`/`#eeeeee`.
Mixing with a dotted side and collapsed tables fail `FPDF1201`. See
[the contract](css-stylesheets.md#double-groove-ridge-inset-and-outset-borders) and
`BorderBandTests.cs`.
No public binary or customer distribution rights follow from this source change.

### Border widths, dashes, mitres and outlines as Chrome prints them

Border and outline widths are computed in whole CSS pixels as Chrome computes them (below 1px is
1px, anything else is floored: `1pt` prints 0.75pt wide, `2pt` 1.5pt), in layout and in paint, and
a positive `outline-offset` is floored the same way. Dashed sides are Chrome's fitted dashes
(three widths long with two-width gaps below 3px, two and one from 3px, the gap fitted so each
side starts and ends with a dash, solid when the side is too short) clipped to the side's mitred
polygon, so a dashed side can share a box with double, groove, ridge, inset and outset sides and
no dashed border fails for being thin or short. Solid sides of different colours meet along the
corner diagonals. Outlines take any width, negative whole-pixel offsets (stopping at the box's
centre), the `double`, `groove`, `ridge`, `inset`, `outset` and `auto` styles, paragraphs, headings, `pre`,
lists, tables, images, inline boxes and the `@page` area; an outline past the sheet's edge is cut
off by the page. `outline-style:auto` paints Chrome's fixed two-pixel rounded white halo and
currentcolour focus stroke around the box without depending on `outline-width`; banded outlines in
`currentcolor` use Blink's dark/light shades. Still failing:
`outline-style:hidden`, em/rem/percentage outline widths and offsets, outlines on boxes with
rounded corners and non-auto `@page` outline styles; dotted sides of a square box
keep their round dots. See
[width snapping](css-stylesheets.md#border-and-outline-width-snapping) and
`ChromeBorderGeometryTests.cs`.

### Rounded corners on any box, with any border

`border-radius` takes percentages and elliptical corners (`20pt / 10pt`), and rounds tables, cells,
captions, lists, list items and inline boxes as well as report panels. The border of a rounded box may have
sides of different widths, colours and styles, missing sides, and any style, `dashed` and `dotted`
included. The [corner-longhand report](../examples/report-corner-longhands.html) shows the four longhands.
As in Chrome, an inner radius longer than the inside of the box is not shrunk: the curve ends on the opposite
side. Still failing: a percentage radius on a box that spans pages, and a dashed or dotted border on such a
long inner radius (`FPDF1302`); a radius together with `outline`, with `overflow:hidden` or `clip` on a table
or cell, or on images, form controls and rules (`FPDF1201`). See
[the contract](css-stylesheets.md#current-source-rounded-business-report-cards-2026-11-01) and
`RoundedBorderTests.cs`.

### Rounded commercial report cards (source-only)

`border-radius:12pt 9pt 6pt 3pt` now paints four independent PDF corner curves
for ordinary report panels (one-to-four physical shorthand values). The existing
single-radius output remains byte-identical. Text, pagination, border protection
and unsupported-value errors remain scoped. The [54-card single-radius report](../examples/report-rounded-panels.html),
[50-card four-corner report](../examples/report-asymmetric-rounded-panels.html)
and [independent physical-unit oracle](../examples/report-asymmetric-rounded-panels-oracle.html) are scoped,
not browser CSS conformance. See [precise value and failure rules](css-stylesheets.md#current-source-rounded-business-report-cards-2026-11-01).
No new installable preview, human reference approval or customer grant is implied.

## Text, fonts and typography

### Font families, generic families and @font-face

CSS `font-family` now selects real faces. Register faces with `Faces` (by the family names in their name tables) or `Family` (by a name you choose), map `serif`, `sans-serif`, `monospace` and the other generic families to them with `Generic`, and bind the fonts an `@font-face` `src: url(...)` names with `WithFontResource` (CLI `--font-face`, `--font-family`, `--font-generic`, `--font-resource`). Within a family the CSS Fonts 4 matching algorithm picks the face by stretch, style and weight, so `font-weight` accepts any number from 1 to 1000 with the nine-step lookup, `bolder`/`lighter` follow the CSS table, `font-style: oblique` and `font-stretch` work, and the `font` shorthand sets all of them. `@font-face` takes `url()` resources, base64 `data:` URLs and `local()`, honours `format()` hints and weight, style and stretch ranges, and loads a face only when text uses it. Fonts load from TTF, WOFF, WOFF2 and TrueType collections. Where a family (or the default chains) lacks the bold or italic face a page asks for, FactsPDF synthesizes it as Chrome does: bold strokes the outline with the fill (PDF text render mode 2) at Skia's fake-bold width, italic skews the text matrix by a quarter, the text stays searchable and `font-synthesis` can forbid either. An unbound `@font-face` source fails `FPDF1508`, and `unicode-range`, metric overrides, CFF2-outline and color fonts fail explicitly ([font families and @font-face](font-styles.md#font-families-and-font-face), `FontFamilyMatchingTests`, `FontFaceRuleTests`, `FontContainerTests`).

### Combined underline, overline and strike-through in actual PDFs (source-only)

Revision registers and quotes can paint **one, two or three distinct** text
decoration lines in the same measured, searchable PDF text run:

```css
.revised { text-decoration: underline overline solid #285d91 1pt; }
.superseded { text-decoration-line: underline line-through overline; }
```

The shorthand accepts the existing opaque colour, solid/dashed/dotted
stroke and 0.2–12pt resolved thickness; `text-underline-offset` moves only
the underline. Ordinary cascade, `!important`, CSS-wide keywords, TrueType,
flat table text and page-local fragments apply. Standalone `none` is valid;
duplicate lines, `none` mixed with visible lines, `blink`, `wavy`, alpha
and browser descendant-decoration propagation reject explicitly. Each real
PDF path counts toward `MaxDisplayCommands`; failed conversion preserves
the prior PDF. The [44-item quote](../examples/report-combined-text-decorations.html) and
[independently authored longhand control](../examples/report-combined-text-decorations-oracle.html) are byte-compared by
[PDF/TrueType/CLI/negative NUnit](../tests/FactsPDF.Tests/CombinedTextDecorationReportTests.cs).
Source [`2d18399e`](https://github.com/KoalaFacts/FactsPDF/commit/2d18399e25c65267431f0decc7fe716dde82688a).
This is a bounded drawing subset, not complete CSS Text Decoration.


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
fragments continue through existing layout and paint. It does not add
multiple decoration lines, CSS underline-position or browser propagation.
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
widths, combined decoration lines or general browser propagation.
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


### Semantic inline change marks and fine print (source only)

`<code>`, `<kbd>` and `<samp>` render as inline text in the supplied regular
font (no monospace face), and `<var>`, `<cite>` and `<dfn>` as italic inline
text that needs an italic font chain (`PhrasingElementTests.cs`); `<time datetime>` and
`<data value>` render as plain inline text, their attribute kept as metadata only
(`TimeDataElementTests.cs`); `<abbr title>` draws a dotted underline and `<abbr>`
without a title is plain text (`AbbrElementTests.cs`). `<q>` wraps its inline text
in curly double quotes (curly single quotes when nested), in the `q`'s own text
style; normal text without a supplied font gets the ASCII `"` and `'`
(`QuoteElementTests.cs`). `<bdi>` renders like `<span>`; FactsPDF lays out every
run left to right, so it isolates nothing (`BdiElementTests.cs`).

### Inline boxes: padding, borders, background, margins and vertical-align on inline text

Inline elements are laid out as inline boxes: horizontal padding, borders and margins take room
in the line, the background and borders paint around the text on each line the element spans
(no border where it continues), vertical padding and borders never change the line height, and
`vertical-align` (`sub`, `super`, lengths, percentages, `middle`, `text-top`, `text-bottom`,
`top`, `bottom`) shifts the text and grows the line box as Chrome does. `sub`, `sup` and `mark`
are supported with the user-agent sheet's styles. Source-only: the layout is covered by
`InlineBoxModelTests.cs`; Chrome comparisons run in the integration pass. Width and height on an
inline box are ignored; `outline` and flex-item children with these properties
still fail `FPDF1201`.

The HTML `dir="ltr"` attribute (any ASCII case) is accepted on every element and, outside right-to-left content,
changes nothing: the PDF is byte-identical to the page without it.
Email and document builders put it on `html`, `body`, tables and paragraphs. For `dir="rtl"` see
[Right-to-left paragraphs, blocks and tables](#right-to-left-paragraphs-blocks-and-tables);
`dir="auto"` and an empty `dir` still fail `FPDF1103`, and `[dir]` attribute selectors still fail
`FPDF1203` (`DirLtrAttributeTests.cs`).

An attribute name is any run of characters HTML allows (not white space, controls, quotes, `<`, `>`, `/` or `=`; only ASCII letters are lower-cased), so `data-*` attributes with dots or non-ASCII letters (`data-a.b`, `data-café`) tokenize and are ignored like any `data-*`, and `title`, `id`, `class`, `lang` and `data-*` are accepted on every supported element (`AttributeNameTests.cs`). A repeated attribute keeps its first value, as the HTML parser does (the repeated `style` is ignored). A `title` attribute prints nothing: Chrome draws no tooltip and no text for it in a PDF, and `abbr[title]` keeps its dotted underline.

, as HTML treats template contents as an inert
fragment that never renders: the PDF is byte-identical to the page without the element, in the
head, in containers, lists and tables, and nested. Style elements and style attributes inside it
are not compiled, and elements FactsPDF does not otherwise support may appear there. The contents
must still tokenize: an invalid character reference in an attribute fails as it would elsewhere. The end tag is required (`FPDF1101`), the contents still count
toward `MaxElements` (`FPDF1002`), and a
must still tokenize. The end tag is required (`FPDF1101`), a template inside `title`
fails `FPDF1101`, the contents still count toward `MaxElements` (`FPDF1002`), and a
declarative shadow root (`shadowrootmode`), which browsers do render, fails `FPDF1103`
(`TemplateElementTests.cs`).

`<script>` is dropped with its data and attributes, since FactsPDF runs no scripts and HTML never
renders the element: the PDF is byte-identical to the page without it, in the head, containers,
paragraphs, lists and tables. Script data ends where a browser's tokenizer ends it: at the first
`</script` followed by a delimiter (a self-closing slash on `script` is ignored), except that after
`<!--` a `<script` starts the double-escaped state in which `</script>` only leaves that state and
`-->` returns to plain data, so markup and styles inside it never apply and `src` is never loaded
(Chrome 158 prints the same pages for every escaped form in `ScriptElementTests.cs`). Its
attributes must still tokenize. The end tag is required (`FPDF1101`), a script inside `colgroup`
(where HTML would close the column group and shift the columns) fails `FPDF1101`, and scripts count
toward `MaxElements` (`FPDF1002`). `noscript` is still unsupported.
paragraphs, lists and tables. Script data ends at the first `</script` followed by a delimiter, as
in browsers (which also ignore a self-closing slash on `script`), so markup and styles inside it
never apply and `src` is never loaded; its attributes must still tokenize. The end tag is required
(`FPDF1101`), a script inside `title` or `colgroup` (where HTML would close the column group and
shift the columns) fails `FPDF1101`, scripts count toward `MaxElements` (`FPDF1002`), and data where `<!--` is
followed by `<script` (the double-escaped form, where a browser would not end the element at
`</script>`) fails `FPDF1101` instead of guessing (`ScriptElementTests.cs`). `noscript` is dropped the
same way (see the next section).

### Form controls: button, text fields, checkboxes, radio buttons, select, textarea, meter and progress (source only)

`button`, `input` and `input type=hidden` print as Chrome's native controls instead of failing `FPDF1102`.
A control is an atomic inline box: a vector rounded rectangle (inset 0.5px, radius 2px) filled and stroked
1px #767676, with the label, value or placeholder as ordinary text on top, sitting on the text baseline.
Chrome's metrics: buttons and controls inherit `sans-serif` (and `textarea` `monospace`) from the user-agent
stylesheet, a push button is 16px wider than its text, a text field's
content box is `size * round(avg) + (max - round(avg))` wide using `OS/2` `xAvgCharWidth` (`size` 20 by default, an invalid value falls back to 20), and both are 6px taller than one
`line-height:normal` line. Button fill is #efefef, text-field fill white with an opaque #767676 stroke, a placeholder #757575.
Supported: `button` with text only, `input` types text, email, url, tel (and no or an unknown-empty type), number, submit, reset, button, hidden,
checkbox and radio, with `value`, `placeholder`, `size`, `name`, `checked`, `readonly` (a read-only field paints like an
editable one), `disabled` on text-like fields and buttons, `min`, `max`, `step` and the other attributes that change nothing on paper.
A `number` field with both `min` and `max`, and no `step=any`, is as wide as the longest number that they and the step allow,
plus the 15px of its spin buttons; any other one has the default width. A disabled text field or push button paints Chrome's dimmed native parts (a #a9a9a9 20% backdrop, a white
60% face and a 30.2% #767676 border; disabled button labels are #101010 at 30.2% alpha and disabled field text #545454).
An author `background` or `color` on a text-like field paints Chrome's beveled classic field: the author background covers the
border box under a 2px border (#212121 top and left, #cacaca bottom and right); on a disabled field that border is composited
at 30.2% alpha. Fails explicitly:
other input types (`FPDF1103`), elements inside a button (`FPDF1101`), a disabled checkbox or radio, a control inside a `fieldset disabled`,
a disabled select or textarea and two checked radio buttons with one name (`FPDF1103`), an empty button label,
author styling on a disabled control, a percentage height or vertical padding, `appearance:base` that can reach a control, `accent-color` with a checked checkbox or radio button, and any control on a dark `color-scheme` page (`FPDF1201`),
a value wider than the field (`FPDF1302`), no supplied font for a control with text (`FPDF1301`), and a meter or progress bar as a flex or grid item (`FPDF1201`).
`selectedcontent`, `option`/`optgroup` outside a `select` or `datalist` and `ruby`/`rt`/`rp` still fail
`FPDF1102`, each with a message naming what Chrome paints (`FormControlTests.cs`).

**Author styling.** A button, text field, select or textarea that author CSS sizes, spaces, borders or paints, or that is a
flex or grid item, is laid out as an ordinary box over Chrome's user-agent values, so margins, percentage widths, rounded
corners, shadows and gradients work as on a `div`. An author background, border or `border-radius`, or `appearance:none`,
drops the native look: the sides the author leaves alone paint a 2px outset (button) or inset (text field) border or a 1px
#767676 one (select, textarea), and the background Chrome gives it on the chosen platform: a button is #efefef (#f0f0f0 on
Windows), a select #efefef on Linux and white elsewhere, a field or textarea white. Sizes, padding and margins alone keep the native look at the new size. A button and a select
are border-box, a text field and a textarea content-box. A select adds its 16px arrow box to the author's padding; with
`appearance:none` it has neither the box nor the chevron. `resize:none` removes a textarea's grip. A styled textarea wraps
its text. A checkbox or radio button takes margins, `width` and `height` and keeps its native part, and with
`appearance:none` it is an empty box that paints only what the author gives it. Refused (`FPDF1201`):
`::before` or `::after` with content on a button, checkbox or radio button; `text-overflow:ellipsis`, `aspect-ratio` and
`justify-self:stretch` on a control; an outline around the native look; and a checkbox or radio button that stretches as a
grid item. Text that Chrome would clip or scroll inside a control is refused too (`FPDF1302`). See `StyledControlTests.cs`.

Checkboxes and radio buttons are Chrome's 13px native parts (NativeThemeBase `PaintCheckbox` and `PaintRadio`) drawn as
vector paths, not glyphs, inside the user-agent margins (checkbox `3px 3px 3px 4px`, radio `3px 3px 0 5px`), with the
bottom of the part on the text baseline. Unchecked: a white background inset 0.2px under a 1px #767676 stroke inset 0.5px,
radius 2px for the checkbox and a circle for the radio. A checked checkbox fills the background with the accent #0075ff,
drops the border and strokes a white check mark (from 20%/50% down to 40%/70%, up to 80%/20% of the part, 2.08px wide);
a checked radio button strokes its border in the accent and fills an accent dot inset 20%. A `vertical-align` length or
percentage now raises a control's own baseline (its text baseline, or the bottom of a checkbox part) rather than its
bottom edge. The form-state pseudo-classes follow the markup (`:checked`, `:enabled`, `:disabled`, `:required`, `:optional`,
`:read-write`, `:placeholder-shown`, `:default` on checkable controls) and basic constraint validation: `:valid`/`:invalid`
for required-empty, email and URL syntax, and number range/step, and `:in-range`/`:out-of-range` for number inputs with
`min`/`max`. Controls barred from validation (disabled or readonly) match neither `:valid` nor `:invalid`. Aggregate
form/fieldset validation, `:default` on a submit button and `:indeterminate` still fail `FPDF1203` where they could match.
`::placeholder` and `::-webkit-input-placeholder` take `color` and `background-color` on the shown hint: the colour styles
the hint text and the background paints the control's content box (`FormStateSelectorTests.cs`, `FormControlTests.cs`).

A closed (drop-down) `select`, `textarea`, `meter` and `progress` print as Chrome 158 printed them in the C18 reference
pack (headless `--print-to-pdf`, the DejaVu Sans file the tests use); the paths are drawn in CSS px inside each control's
box with Chrome's coordinates relative to the control's origin (`SelectTextareaGaugeTests.cs`):

- **select** (13.3333px like the other controls): `ceil(widest option) + 22` px wide (1px border, 4px start padding,
  Chrome's 16px arrow box) and one `line-height:normal` line plus 4px tall; a white rounded rectangle (inset 0.5px,
  radius 2px) stroked 1px in opaque #767676, and a 2px chevron in the text colour from
  `(W-13, floor(H/2)-2)` 4px down and up again, 8px wide. The shown option is the last one with `selected`, otherwise
  the first that is not disabled; its label (the `label` attribute or the collapsed text) starts 5px in on the select's
  baseline. An empty select (no option, or only text directly inside it, which Chrome's "in select" mode ignores)
  draws the same control 22px wide; unknown start/end tags inside a select are ignored and text inside an option
  keeps concatenating across them, as in Chrome. Fails: `multiple` or `size` above 1 (a list box, whose scrollbar
  arrows Chrome draws with a system font), `disabled` or only disabled options, `optgroup` and `hr` inside
  (`FPDF1103`), option fonts, letter or word spacing or `text-transform` (they change Chrome's width; a universal
  `font-family` is accepted) (`FPDF1201`).
- **textarea** (13.3333px, `font-family:monospace` from the user-agent sheet, which like `pre` keeps the supplied font):
  `cols * avg` (ceiled to whole px) plus the 15px scrollbar gutter, plus 1px border and 2px padding a side, by `rows`
  lines (20 and 2 by default); painted like the select (1px opaque #767676 border) with Chrome's resize grip (two black
  and two white 1px diagonals at 0.6 alpha, 3px from the bottom-right corner). The text keeps its spaces and line breaks
  (the newline right after the start tag is dropped; `textarea` is RCDATA, so markup inside is text); text starts 3px
  in and the box's baseline is its bottom margin edge; an empty textarea shows its `placeholder` in #757575. Fails:
  more lines than `rows`
  (a scrollbar) and a line wider than `cols` (it would wrap) (`FPDF1302`), tabs, `disabled` and `cols`/`rows` above 1000
  (`FPDF1103`), `:placeholder-shown` on a textarea with a placeholder (`FPDF1203`).
- **meter** and **progress**, at the measured 16px font size: 5em and 10em by 1em boxes aligned by the user-agent
  `vertical-align:-0.2em`, each with an 8px bar centred in it. meter: an #efefef track (radius 4px), a 1px #767676 ring at
  77/255 alpha around the inner track inset 1px (radius 3px) and the value bar `floor(ratio * 78)` px wide, clipped to the
  inner track: #107c10 in the optimum region, #ffb900 suboptimal, #d83b01 even less good, by `low`, `high` and `optimum`
  (HTML's number rules and clamping). progress: the #efefef track, the accent #0075ff value `floor(ratio * 160)` px wide
  clipped to it and a 1px #767676 border at 128/255 alpha inset 0.5px (radius 3.5px); without `value` it prints Chrome's
  first indeterminate frame, a 32px accent pill 4px in. Their children are fallback content and are not rendered. Fails:
  another font size (Chrome's bar height there is not measured yet), author box styling, `accent-color` with a progress
  bar and the dark scheme (`FPDF1201`), `:indeterminate` on a progress bar (`FPDF1203`). Chrome snaps the value bar's end
  to a whole pixel of the page, so where a control starts at another sub-pixel offset than the measured one the bar can
  differ by up to 1px.

### More HTML elements, printed as Chrome prints them (source only)

Each element below was `FPDF1102` before. Every behaviour was probed in headless Chrome
(print-to-PDF, scripting enabled, DejaVu faces) and the tests pin it; whatever a page's resource,
script or a player would change fails explicitly instead of printing something else.

- **Custom elements** (`x-card`, any valid custom element name: a lower-case letter, a hyphen, no
  reserved name) are `HTMLElement`s with no user-agent style, so they lay out as inline spans, take
  any attribute (and attribute selectors, `x-card[variant=big]`), and become a block like `div` when
  author CSS sets `display:block`, `flex` or `grid` (a stylesheet rule or a `style` attribute),
  or disappear with their subtree for `display:none`; `display:inline-block`, `inline-flex` and
  `inline-grid` make it an atomic inline box. A block custom element inside a paragraph still
  fails (`FPDF1101`). A name without a hyphen is an
  unknown element and still fails `FPDF1102` (`CustomAndInlineElementTests.cs`).
- **`label`, `output`, `map`, `picture` and `bdo`** are inline like `span` (`for`, `form`, `name` change
  nothing); `bdo` takes `dir="ltr"` only, outside right-to-left content (an override is not
  implemented: `dir="rtl"` fails `FPDF1201`). `picture` draws the `img` inside it: FactsPDF has no `srcset`,
  `type` or `media` selection, so `source` (`src`, `srcset`, `sizes`, `type`, `width`, `height`) is accepted
  and ignored and the fallback `img`, bound like any `img`, is the picture; a `source` `media` condition
  fails `FPDF1103`. `source`, `track` and `area` are `display:none` and draw nothing; an author
  `display` that shows one (Chrome builds an empty block box for it) draws that empty block when it
  stands between blocks and fails `FPDF1101` inside inline content, a list or a table, like any block
  there (an `embed` has no box whatever its display).
- **`slot`** has no shadow tree here, so it is `display:contents`: its text stays in the line around
  it and its blocks join the block around it. A box property or a text decoration on it fails
  `FPDF1201` (a `display:contents` element has no box to paint), as does a slot directly in a flex or
  grid container.
- **`form`** is a block like `div` (no margin); its submission attributes change nothing and a nested
  `form` start tag is ignored with its attributes, as the HTML parser ignores it (its content stays in
  the outer form, and the first `</form>` closes the outer form).
- **`wbr`** is a soft wrap opportunity with no glyph: the line breaker reads it as U+200B (also
  accepted literally) and may wrap after it, so `AAAA<wbr>BBBB` wraps where a long word cannot fit and
  stays on one line otherwise. Inside `white-space:nowrap` or `pre` text it fails `FPDF1201` (Chrome still
  wraps there, which this line breaker does not model).
- **`noscript`** is never printed: with scripting enabled the parser reads its content as raw text and the
  user-agent sheet gives it `display:none !important`, so it is dropped with its content exactly like
  `script` (end tag required, counted against `MaxElements`). **`datalist`**, a closed **`dialog`** and an
  **`audio`** without `controls` are `display:none` too: the subtree is skipped unread (an unsupported
  element inside does not fail, the elements still count toward `MaxElements`). An author `display`
  that shows a `dialog` or `datalist` fails `FPDF1201`, `dialog[open]` (positioned absolutely and centred)
  fails `FPDF1103`, and `audio[controls]` (a player is painted) fails `FPDF1103`. `option` and
  `optgroup` are accepted inside `datalist` only; elsewhere in `select` they are refused as above.
  **`noembed`, `noframes` and a standalone `rp`** are `display:none` in Chrome's user-agent sheet and dropped with
  their subtree like `datalist` (raw text for the first two, as with scripting enabled).
- **`details` and `summary`**: `details` is a block and its first `summary` a list item whose
  `list-style: inside disclosure-closed` marker is a triangle (right-pointing while closed, down-pointing
  with `open`, 1.059em wide on the baseline, in the summary's text colour; `list-style:none` removes
  it, other marker types and `list-style-position:outside` fail `FPDF1201`). A closed details prints its
  summary only; an open one prints the rest after it, and a second `summary` is a plain block. The
  first `summary` child is shown first wherever it is written (text and elements before it are content
  after it, and text on both sides joins); a details without a `summary` child shows the default
  summary of its user-agent shadow tree, Chrome's en-US label "Details" after the marker, which author
  rules never match and which inherits from the details. `details::before` precedes the summary and
  `details::after` follows the content block; both show while the details is closed. `::details-content`
  applies its colour, font properties and background colour to the content child after the summary
  (other box properties fail `FPDF1201`).
- **`fieldset`** (margins, padding and border colour come from the user-agent sheet, `UserAgentStyleSheet.cs`; the groove bands are drawn by the paint code) is a block with a 2px `groove` border in `ThreeDFace` (#f0f0f0, outer band darker),
  2px side margins and `0.35em 0.75em 0.625em` padding of the fieldset's own font size; author borders
  and padding replace them. The first `legend` child of a `fieldset` is drawn across the top border as Chrome
  draws it (`FieldsetLegend.cs`, `FieldsetLegendTests.cs`): it is as wide as its content (or its own `width`), stands
  at the start of the fieldset's content box (auto side margins centre it or push it to the end; without them a computed
  `text-align` of `center` or `right`, also inherited, centres its border box in the content box or puts it at the right
  edge, while `start`, `end`, `justify` and the `-webkit-` keywords leave it at the start), the fieldset's border
  box starts at the legend's middle so that the top border is centred on it, the border is not painted behind the
  legend's border box, and the content starts below the legend, its bottom margin and the fieldset's top padding. The
  legend's top margin does nothing, a legend that is not the first child is still drawn first, and a second legend is
  ordinary content. Such a fieldset is laid out as one unit: where it does not fit the rest of the page it fails
  (`FPDF1302`), and a list item with a marker cannot start with it (`FPDF1201`, as for a flex or grid container, whose
  lines the marker cannot reach). It takes margins, lengths of padding, borders and a
  background; a width, a float, `position`, `overflow`, columns, percentage padding, a flex or grid display, a dashed
  or dotted top border, and on the legend a height, a float, `position` or a negative bottom margin fail (`FPDF1201`).
  A `legend` outside a `fieldset` prints as a block with Chrome's 2px left and right padding.
- **`canvas`, `video` and `iframe`** are replaced boxes with nothing to draw: a `canvas` is as large as its
  `width` and `height` attributes (300 by 150 CSS px by default) and keeps that ratio when CSS gives one
  dimension; `video` and `iframe` take `width` and `height` (px or percent) as CSS hints, each
  independent and defaulting to 300px and 150px; an `iframe` also has its `inset` border (2px, #eee and
  its darker shade whatever the text colour, `frameborder="0"` or `border:0` removes it); an author
  `border-color` on that inset border is shaded as Chrome shades an `inset` border. Their children are never rendered. A `video` with
  `controls`, `src`, `poster` or a `source`, an `iframe` with `src` or `scrolling` or a `srcdoc` holding HTML
  markup, and a `canvas` size that is not a positive integer fail `FPDF1103`; an `iframe` whose `srcdoc` is plain
  text prints that text in a fresh inner document (default black font, 16px size and 8px body margin) inside its
  border. FactsPDF runs no scripts, so a canvas a script would draw prints blank. An **`embed`** without `src` prints nothing (with `src` or `type`:
  `FPDF1103`), and an **`object`** prints its fallback content inline (with `data`, `type` or `usemap`:
  `FPDF1103`, since FactsPDF never loads the resource).
- **`center`, `dir`, `listing`, `plaintext`, `xmp`, `strike` and `tt`** print as Chrome's user-agent sheet styles
  them: `center` is a block whose text is centred; `dir` is a list block with `ul` margins and padding (loose text
  inside any list is an anonymous block without a marker, and inline children are allowed); `listing`, `plaintext`
  and `xmp` are blocks in monospace with `white-space:pre` and 1em block margins (`plaintext` consumes the rest of
  the input as literal text; `xmp` is RAWTEXT up to `</xmp>`); `strike` is `line-through` and `tt` is monospace.
- **Presentational attributes and `popover`:** `border="N"` on `img` maps to a solid N-pixel border in the current text colour as a presentational hint below author CSS; `bgcolor` and `text` on `body` map to `background-color` and `color` hints (named colours, #rgb/#rrggbb, and Chromium's quirky six-character legacy hex parse, where `text="compat"` is #c000a0); `noshade` on `hr` replaces its two-tone border with a flat gray 1px solid rule and gray background; `popover` on any printable element hides it with its subtree until opened, like `hidden`. A bare `a` without `href` is plain inline text. `cellpadding="N"` on a table is a presentational hint giving every `td`/`th` N pixels of padding below author CSS; a table row shorter than the first row's columns is padded with anonymous empty cells (so `colspan` rows followed by fewer cells lay out as Chrome fills them), while a row with extra cells beyond the table's columns, RTL `dir` and `srcset` resource selection remain unsupported. A `marquee` element prints Chrome's blank inline-block line (22px including its baseline strut) with its animated text hidden as Chrome hides it when printing.
- **Legacy attributes that change the page** are presentational hints below author CSS, as Chrome maps them:
  `bgcolor` (tables, row groups, rows, cells, `body`), `valign` `top`/`middle`/`bottom` (row groups, rows, cells),
  `nowrap` (cells), `bordercolor` (`table`, which also makes the borders of its `border` attribute solid), `color`,
  `face` and `size` (`font`), `leftmargin`, `marginwidth`, `topmargin` and `marginheight` (`body`), and `align` as
  `text-align` on any element without its own meaning for it. Colours follow HTML's legacy colour rules
  (`bgcolor=ccc` is `#0c0c0c`). **Attributes without a meaning on their element** (`scope`, `abbr` and `headers` on a
  cell, `summary` on a table, `width` on a `div`) print nothing and are accepted. `rules`, `frame` and `background` on
  a table, `color` on `hr`, `wrap` on `pre` and floating tables (`align=left`) still fail.
- **Table rules Bootstrap 5 sets.** `box-shadow` on the first `thead` paints around its rows and below the cells, and
  repeats with the header; `inset` layers and shadows on other rows and row groups fail (`FPDF1201`).
  `text-align:-webkit-match-parent` takes the side the parent's alignment resolves to.
- **Tables wider than the page.** A table whose width or columns need more room than its block overflows it to the
  right, and the page prints scaled down, at most 1.5 times; what is still outside the page area is cut, as in
  Chrome. In a right-to-left block such a table fails (`FPDF1302`). Content a clipping box cuts does not scale the page.
- **An `img` without a source** is accepted when it is hidden (`hidden`, `display:none`).
- **`ruby`, `rt` and `rtc`** still fail `FPDF1102`: Chrome draws `rt` as a half-size annotation above the base
  text and grows the line box and the ruby's width to fit it, which needs inline layout with
  per-segment ascent and width that the line breaker does not have.

The iframe's `inset` keeps its default tones unless an author colour is given; the fieldset's `groove` is drawn by the
same mitred bands as an author `border-style: groove` (see the double, groove, ridge, inset and
outset borders note)
(`CustomAndInlineElementTests.cs`, `WordBreakElementTests.cs`, `HiddenElementTests.cs`,
`ReplacedBoxElementTests.cs`, `DetailsSummaryFieldsetTests.cs`, and the Chrome probes in
`tests/fixtures/ua-defaults`).

`<title>` is the PDF Title: the first title element of the page (in the head, or one the parser
leaves in the body; an svg `title` is the graphic's own element) gives `/Title` the text Chrome
writes for `document.title` (character references decoded, control characters read as spaces, runs
of spaces collapsed, white space stripped), unless the caller sets `Title` (`WithMetadata`,
`--title`). A page with no title text writes no `/Title`; Chrome then writes the source file name,
which FactsPDF never sees. The text is RCDATA, so markup inside it is literal text and `</title`
ends it; an unclosed title fails `FPDF1101`. The title is never printed on the page
(`TitleElementTests.cs`).

`<meta>` is accepted in the head and in the body, where a browser also keeps it and renders none of
it: `charset` and `http-equiv=content-type` naming UTF-8 (any WHATWG label), and every other
`name`, `property`, `content`, `http-equiv` or `itemprop` that a static render never reads
(viewport, description, author, generator, Open Graph `og:*`, `X-UA-Compatible`, microdata), so the
PDF is byte-identical to the page without it. `name=color-scheme` follows Chrome's print
resolution (the content is the CSS `color-scheme` grammar; the name matches ASCII
case-insensitively and is not trimmed): every value that allows light, is `normal` or is invalid
prints exactly like the page without it, and a value that names `dark` and not `light` prints on the
dark scheme (below); the first valid meta wins, as in Chrome. `http-equiv=refresh` with a delay of a
second or more (`content=5`, `content='30; url=...'`) fires only after the page is printed and one whose
content does not start with a delay is ignored by a browser, so both change nothing; a zero delay
(`content=0`, `content='.5'`) navigates away before printing and fails `FPDF1103`. An enforced
`Content-Security-Policy` changes nothing when its directives govern only what a static render never
loads (`script-src`, `connect-src`, `frame-src`, `object-src`, `form-action`, `upgrade-insecure-requests`,
unknown names ...); one with `default-src`, `style-src` (and `-elem`/`-attr`), `img-src`, `font-src` or
`base-uri` can block the page's own styles, images, fonts or base URL and fails `FPDF1103`, as does a
charset FactsPDF does not decode (`MetaNameContentTests.cs`).

**Dark colour scheme.** A root `color-scheme` that resolves to dark (`html{color-scheme:dark}`,
`:root{...}`, the html `style` attribute, or the first valid meta; the root declaration beats the meta, and
print prefers light so `light dark` stays light) prints as Chrome does: a #121212 canvas over each page content area
unless the root paints its own, the default text colour CanvasText (white, also what `color:initial` and
a default border take) and links in LinkText `#9e9eff`; author colours are untouched. It was silently
dropped before. A dark scheme on any other element (`body`, `div`, `html.x`, a selector list holding
one), `var()` in `color-scheme` and a dark scheme combined with page numbers, header or footer text, page
furniture or `@page` margin boxes (fixed black text) fail explicitly (`FPDF1202`, `FPDF1206`)
(`DarkColorSchemeTests.cs`; twelve Chrome 158 probes print alike).

A `style` attribute is accepted on every element FactsPDF accepts, including the display:none metadata
elements of head (`head`, `title`, `meta`, `link`, `base`): its declarations are validated like any
others and change nothing, as nothing of head prints; only a `display` that would show `head` (or a body
`title` or `meta`) fails `FPDF1103`. A `br` takes any style and breaks the line exactly like a plain one
(Chrome 158: font, line-height, margin, padding, border, alignment, `display:block` change nothing);
`display:none` on a `br`, inline or from a stylesheet, removes the break
(`HeadAndVoidElementStyleTests.cs`).

`<link>` in the head is accepted when every `rel` type only names a related resource or a
connection hint: `icon` (and `shortcut`, `apple-touch-icon`, `mask-icon`), `manifest`,
`canonical`, `alternate`, `author`, `license`, `help`, `search`, `next`, `prev`, `me`, `pingback`,
`amphtml`, `preconnect`, `dns-prefetch`, `prefetch`, `preload` and `modulepreload`. Nothing is
fetched or painted, so the PDF is byte-identical to the page without it. `rel=stylesheet`
(including `alternate stylesheet`), anywhere in the page, fails `FPDF1204` like `@import` (inside a table, the table's structure
check fails first with `FPDF1101`), since
external resources are never loaded and ignoring a stylesheet would change the render; unknown
types and a missing or empty `rel`,
`media` and `style` fail `FPDF1103`; a link outside the head fails `FPDF1101`; links count toward
`MaxElements` (`LinkMetadataTests.cs`).

One `<base>` in the head, such as the `<base href="/">` that server-side frameworks emit, is
accepted and changes nothing: the PDF is byte-identical to the page without it. `base` only sets
the URL that relative URLs resolve against and the default link target, and FactsPDF resolves no
relative URL (an `a` `href` must already be absolute HTTPS or mailto, and images are named
resources), so its `href` is never read and takes any value, including an empty one. `target`
follows the `a` rule (`_blank`, `_self`, `_parent`, `_top` or a name). A relative `a` `href`
still fails `FPDF1103` exactly as without a `base`. A `base` with neither `href` nor `target`,
other attributes such as `media`, `style` and `hidden`, and an empty or other underscore `target`
fail `FPDF1103`; a second `base`, a `base` outside the head and a `</base>` end tag fail
`FPDF1101`; a `base` counts toward `MaxElements` (`BaseElementTests.cs`).

`<header>`, `<footer>`, `<main>`, `<nav>`, `<aside>`, `<hgroup>` and `<search>` render exactly like
`<div>`: block containers with the same CSS, nesting and pagination. An HTML
`<header>` or `<footer>` is an ordinary block in the flow, not repeated on every
page; that is what `PageFurniture` / `--page-furniture` does
(`SectioningElementTests.cs`).

`<figure>` renders exactly like `<blockquote>` (the HTML default sheet gives
both the same margins; like `blockquote` it may not sit in a list or table), and
`<figcaption>` exactly like `<div>`, so a figure with an image and a caption
renders as an indented block (`FigureElementTests.cs`).

`<address>` renders like `<div>` with italic text, as the HTML default sheet
styles it; like `<em>` it needs an italic font chain, and CSS
`font-style:normal` resets it (`AddressElementTests.cs`).

`<dl>`, `<dt>` and `<dd>` render as block containers like `<div>`: `dl` with
the default 1em top and bottom margins and `dd` with a 40px start indent
(Chrome's), both overridable by CSS. The `</dt>` and `</dd>` end tags
must be written, and like `blockquote`, `dl` and `dd` may not sit in a list or
table (`DescriptionListElementTests.cs`).

In an invoice, updated quote or service register, `<small>` renders a
secondary note at 5/6 of its computed parent font size; `<u>` and
`<ins>` underline, while `<s>` and `<del>` strike through changed text.
These reuse actual measured PDF glyphs, TrueType font chains and decoration
strokes, including wrapping and pagination. Supported CSS font sizing,
colours, decoration styles, specificity and `!important` can override
the presentation of each tag. A removed line remains searchable PDF text;
the strike is *not* redaction.

These five tags are inline-only, with explicit closing tags and existing
depth/element budgets. Unsupported `datetime` or `cite` on `del`/`ins`,
block descendants, CSS lengths or malformed markup fail using the existing
output-preserving diagnostics. There are no native change annotations, PDF
history/timestamps or automatic fonts.

A [44-change work order](../examples/report-inline-changes.html)
and [explicit CSS/span oracle](../examples/report-inline-changes-oracle.html)
exercise actual PDF byte parity, positioned glyphs, paint and pages.
`SemanticInlineReportTests.cs` also tests supplied TrueType,
CSS override and failure recovery; the Native AOT stylesheet verifier
checks qpdf/Poppler and protected output. Implementation source
`a1300f3943efcf92426836b963e72d28b078e192`; this does not establish
independent code review, public/private new binary delivery, human page
approval or commercial distribution rights.


### Background clip, object fit, table layout, hyphens, counters, `all` and named pages

Eight properties that were rejected now print as Chrome prints them, each with its remaining
failures explicit (full contracts in [CSS stylesheets](css-stylesheets.md#property-scope)):

- `background-clip: padding-box | content-box` clips a report panel's, paragraph's, heading's or inline
  box's background colour to that edge, with rounded corners and line/page fragments handled; the
  `background` shorthand resets it. `background-repeat`, `-position` and `-size`
  change nothing without a gradient and are accepted everywhere. `text`, `border-area`,
  list items, tables and cells still fail.
- `object-fit` and `object-position` place an `img`'s pixels in its content box, clipped to it
  (including non-zero length `object-position` offsets under `object-fit: fill`).
- `table-layout: fixed` takes the columns from the table width, `col` widths and first row
  ([tables](tables.md#table-layout-fixed)).
- `hyphens: manual | none` with `&shy;` (now a named character reference) break words at soft
  hyphens and print a hyphen; `auto` fails because Chrome needs run-time dictionaries.
- `counter-reset`, `counter-increment`, `counter-set` and `counter()`/`counters()` in `::before` and
  `::after` content, with Chrome's scoping and the implicit `list-item` counter.
- `all` expands at its position into every modelled property; `revert` works everywhere, the other
  keywords wherever the element's `display` stays what it is.
- `page: auto | <custom-ident>` forces a page break whenever a block's page name changes from the page already being filled (before a named block and before the following auto sibling); named `@page name {}` geometry still fails `FPDF1204`.

### The font shorthand

`font` is the most common way report stylesheets set typography: `font:12pt F`, `font:bold italic 14px/2 F`, `font:16px/20px F` followed by `font-weight:bold`, `font:inherit` on a form control or a table cell. It expands into the longhands at the declaration's own place in the cascade (same specificity, `!important` and origin), and each part is compiled by the code of that longhand, so the PDF bytes equal those of the longhand declarations. What `font` does not mention is reset, as in Chrome: `font-weight:bold` followed by `font:12pt F` is regular again, `line-height:40pt` followed by `font:12pt F` is `normal` again, and a later `font-weight:bold` still wins over an earlier `font`. A CSS-wide keyword applies to every longhand it covers.

`font-stretch` and `font-family` take part in font matching ([font families](#font-families-generic-families-and-font-face)); `font-variant` maps its supported caps keyword (and `common-ligatures` alongside it) onto `font-variant-caps`; other font-variant features are unsupported, and so are the `font-size-adjust` and `font-variant-*` longhands the shorthand also resets; `font-kerning`, which the shorthand also resets, returns to `auto` (kerning on). Values the renderer cannot draw fail as the longhand does, at the offending token: `small-caps`, a negative `oblique` angle, a zero size. System font keywords (`caption`, `icon`, `menu`, `message-box`, `small-caption`, `status-bar`) name the platform UI font, which FactsPDF never discovers, and fail `FPDF1202`. A shorthand that is invalid per the specifications (no size or family, a repeated keyword, a trailing comma) fails `FPDF1202` in strict mode and is dropped with a warning in non-strict mode. `font` inside a page-margin box is still `FPDF1201`; `line-height:normal` is still the fixed 1.2. Contract: [css-stylesheets.md](css-stylesheets.md#property-scope), tests: [`FontShorthandTests`](../tests/FactsPDF.Tests/FontShorthandTests.cs).

### Relative bold/light styling for report text (source-only)

Use `font-weight:bolder` or `font-weight:lighter` in existing paragraphs, headings and spans to select the explicitly configured **bold** or **normal** TrueType role. For example, a bold inspection card can contain a lighter detail line and a bold status. The PDF really changes font metrics, embedded faces, text wrapping and pagination. This two-role model does not interpolate CSS 100–900 weights or discover fonts: a missing bold face is synthesized from the normal one as Chrome does ([synthesized styles](font-styles.md#synthesized-bold-and-italic)), and only a document with no supplied font fails with `FPDF1507`.

[48-entry report](../examples/report-relative-font-weights.html) · [Independent explicit-role control](../examples/report-relative-font-weights-oracle.html) · [Exact scope](css-stylesheets.md#bounded-bolderlighter-font-roles-for-report-typography-source-only). Source `e94987af`; no new installable candidate or customer distribution rights.

### Familiar font-size keywords for report text (source-only)

For controlled report text, `font-size:xx-small/x-small/small/medium/large/x-large/xx-large`
uses the documented fixed 7.2/9/10/12/14.4/18/24pt scale.
`smaller` and `larger` compute from the parent font at 5/6 and 6/5.
This works through existing cascade, `!important`, inherited text and
actual PDF glyphs, wrapping and pagination, not merely CSS parsing.
Unsupported values and zero reject with
`FPDF1202` (a relative size below 1pt paints at its computed size, as in Chrome) and protect the previous PDF (see [the ranges](#font-size-line-height-and-word-spacing-ranges-as-in-chrome)). The `font` shorthand expands into
these longhands (see [the font shorthand](#the-font-shorthand)); no
browser system-font selection is implied.

The [40-entry paginated report](../examples/report-font-size-keywords.html),
[independent point-size oracle](../examples/report-font-size-keywords-oracle.html),
NUnit and Native AOT/qpdf/Poppler checks cover this source-only feature at
[`b95f1bd3`](https://github.com/KoalaFacts/FactsPDF/commit/b95f1bd3c5d8275bff21f399c9cf59a2d413c024).
No updated private binary, public release, human reference approval or
customer licence is implied. [Exact limits](css-stylesheets.md#bounded-font-size-keywords-for-printable-business-reports-source-only).

### Numeric `font-weight` 100–900 (source-only)

**Current source typography:** report templates may use numeric `font-weight`
in exact hundred steps from `100` to `900`. Values `100`–`500` select the
caller-supplied normal font chain and `600`–`900` the caller-supplied bold
chain, including inline labels, CSS selectors and cascade. Real font advances
affect PDF line wrapping and pagination. Missing bold resources are synthesized
from the normal chain as Chrome does; FactsPDF does not interpolate variable weights. See the
[64-entry example](../examples/report-numeric-font-weights.html) and
[font role contract](font-styles.md). This source addition is not a new
public NuGet binary or stable CSS Fonts implementation.

### Computed `line-height` (source-only)

Controlled report typography can use `line-height:150%`, `line-height:1.5em`, `line-height:18pt` or print units such as `0.25in`. Percent/em compute an absolute line height against the element's own computed font size; that fixed height is inherited unchanged even when nested text changes font size. Unitless `line-height:1.5` remains a multiplier inherited by children. These values affect real line boxes and pagination and reject invalid input before replacing output. See [line-height contract](css-stylesheets.md#current-source-computed-report-line-height).

### Root-relative `rem` typography (source-only)

On current source, business report templates can opt into `font-size:1.2rem` and `line-height:1.5rem`. `rem` uses the `<html>` element's computed font size, or the writer's base font size (`WithFonts(f => f.Size(…))`, default 12pt) when no `html` element exists. On `html` itself, `font-size:rem` resolves against the initial configured font size to avoid a self-reference; `line-height:rem` uses its newly computed root size. Font sizes resolve to 1–144pt; fixed line heights resolve to 0.1–1440pt and inherit as points. This feeds actual glyph layout, wrapping and pagination (not merely syntax acceptance). This typography feature is separate from the newer scoped `rem` lengths for ordinary report box width/min-max/padding; `rem` margins are now limited to paragraphs/headings outside table cells; borders and image/table/column sizing still reject `rem`; only bounded text-indent/letter-spacing/word-spacing now accept it. See the [root-relative contract](css-stylesheets.md#current-source-root-relative-report-typography) and [runnable multi-page example](../examples/report-root-relative-typography.html); these source changes are not the previously retained installable candidate.

### Font-relative text spacing (source-only)

Source-built business report templates can scale **text spacing**
with typography: `text-indent:0.4em`, `letter-spacing:0.1em`
and `word-spacing:0.15rem`. Each length uses its element's final font
or the computed `html` root, then changes actual glyph positioning,
first-line wrapping and pagination. Letter/word advances remain bounded
to 0–24pt after computation; percentage letter/word spacing, negative
values, inline text indentation and general browser CSS remain unsupported.
See [the contract](css-stylesheets.md#current-source-font-relative-report-text-spacing)
and [72-entry example](../examples/report-relative-text-spacing.html).
This source feature does not update retained private installable software.

### First-line `text-indent` (source-only)

For report explanatory paragraphs and headings, opt-in `text-indent:18pt`, `text-indent:0.25in` or `text-indent:15%` insets **only the first logical line** within the actual content width; later wrapped lines, explicit `<br>` lines and subsequent pages are not re-indented. The paragraph box/background keeps its original position. Percentages resolve against its actual content width. Nonnegative `pt/px/mm/cm/in/%` or zero are supported; overlarge insets or first words that cannot fit reject with `FPDF1302` without overwriting the destination. Inline spans and table-cell paragraphs cannot declare it directly. Document roots and ordinary report containers may now declare it for inheritance, including into flat fixed-column cell paragraphs; negative/hanging indents and `calc()` are unsupported. This is a scoped PDF text layout capability, not full CSS Text conformance.

### Bounded `letter-spacing` (source-only)

Report headings, labels and inline text can use a bounded, nonnegative
`letter-spacing:0.75pt` or equivalent `px/mm/cm/in` print length. This changes
real PDF glyph advances, line breaks, horizontal alignment and text-decoration
widths, including with explicitly bound Chinese TrueType glyphs. `normal` and
zero retain legacy PDF bytes. Negative spacing, percentages, `calc()`
and spacing over 24pt are rejected, rather than silently dropped. See the
[scoped tracking contract](css-stylesheets.md#current-source-bounded-letter-spacing).

### Soft-wrapped `text-align:justify` (source-only)

Controlled report prose can opt into `text-align:justify` to distribute the measured remaining width among collapsed U+0020 spaces on **automatically wrapped** lines. The final line, explicit `<br>` lines, single-line/nowrap text and lines without retained word spaces remain ragged; no RTL, CJK inter-character or full CSS Text claim is made. Both Courier and explicit TrueType paths use real PDF `TJ` displacement. See [bounded justification](css-stylesheets.md#current-source-soft-wrapped-report-justification).

### Bounded `word-spacing` (source-only)

Controlled report prose can opt into `word-spacing:0.01in` (equivalent to `0.72pt`) at collapsed word spaces. This changes actual PDF word positions, line wrapping, alignment and pagination; the `normal`/zero path preserves legacy PDF bytes. The renderer uses PDF `TJ` displacement for Courier and embedded CID TrueType, not byte-specific `Tw`. Any length is supported, negative included, as in Chrome (see [the ranges](#font-size-line-height-and-word-spacing-ranges-as-in-chrome)). See [word-spacing boundaries](css-stylesheets.md#current-source-bounded-word-spacing).

### Current-source LTR text alignment for report labels

Common report templates can now write `text-align:start` or
`text-align:end` on paragraphs, headings and inherited ordinary
containers. In the engine's **left-to-right horizontal** text model,
these correspond respectively to `left` and `right`: the actual PDF
glyph X coordinates, font measurement, first-line indentation, wrapping and
cross-page continuation follow the existing physical-alignment renderer.

This applies through embedded stylesheets, inline declarations, normal
cascade and inheritance; it does **not** add RTL, `direction` other than `ltr`, HTML `dir` other than `ltr`,
vertical writing, inline-span start/end alignment or full CSS Text behavior.
Unsupported values and directions fail without replacing an existing PDF.
Compare the [46-entry printable report](../examples/report-logical-text-align.html)
with its [physical alignment oracle](../examples/report-logical-text-align-oracle.html)
and the [exact CSS contract](css-stylesheets.md#current-source-ltr-text-align-startend).
This is current source only, not an updated package or distribution grant.

### Monospace text size, CFF fonts and variable fonts

Code samples print at Chrome's size: once `monospace` is mapped to a registered family, `pre`, `code`, `kbd`, `samp` and any element whose family list is exactly `monospace` take Chrome's 13px monospace default (13px medium, 14px large, 26px `code` in a 32px heading, back to 16px for a serif span inside `pre`), where they used to fail `FPDF1202` unless their size was absolute. OpenType fonts with CFF outlines (`.otf`, plain or CID-keyed, also as WOFF/WOFF2 or in a collection) now load, measure and print like TrueType fonts and embed whole as `FontFile3`. Variable TrueType fonts print their default instance wherever Chrome draws it; text Chrome would draw at another `wght`, `wdth`, `slnt`/`ital` or `opsz` value fails `FPDF1502` ([font families and @font-face](font-styles.md#font-families-and-font-face), `FontFamilyMatchingTests`, `CffAndVariableFontTests`).

This is current source only, not an updated package or distribution grant.

### Unicode text-transform

`text-transform` now converts all Unicode letters as Chrome does: full case mappings with their expansions (`straße` prints `STRASSE`), Greek final sigma, the Turkish and Azerbaijani dotted and dotless i for `lang=tr`/`az`, and `capitalize` at Unicode word starts (`don't` prints `Don't`). Mappings that would need combining marks and Greek-language accent removal fail `FPDF1305` ([text-transform contract](css-stylesheets.md#current-source-ascii-report-text-transform), `TextTransformTests`).

### Current-source ASCII capitalized report labels

`text-transform:capitalize` now formats English service-register labels as
actual PDF glyphs before font selection, wrapping and pagination. Only the
first lowercase ASCII letter in each ASCII letters/digits token is capitalized;
punctuation starts another token while styled inline spans do not. Mixed-case
remainder stays unchanged. (Superseded: see [Unicode text-transform](#unicode-text-transform).) See the
[54-entry report](../examples/report-capitalized-register.html),
[independently authored literal-case PDF oracle](../examples/report-capitalized-register-oracle.html)
and [bounded CSS contract](css-stylesheets.md#current-source-ascii-report-text-transform).
This source capability is not a rebuilt binary or a public NuGet release.

### Coloured and patterned text decorations (source-only)

For inspection findings, revised quotes and status notes, `text-decoration:overline dashed blue` or `text-decoration:underline dotted #ff0000` paints a real clipped vector line at the font-measured text position. You can also set `text-decoration-color` and `text-decoration-style` individually. The `-webkit-text-decoration` shorthand and its `-line`, `-color` and `-style` longhands (Bootstrap 4 writes `-webkit-text-decoration:underline dotted` on `abbr`) are aliases sharing the standard cascade slots, values and errors (`LegacyPrefixAliasTests.cs`); their CSS-wide cascade and `currentcolor` follow the existing styling rules. The unstyled and legacy solid paths preserve existing bytes. One line only; no double, wavy, multi-line, alpha/transparency, variable thickness or browser-wide propagation. See the [source example](../examples/report-text-decoration-paint.html), [PDF implementation tests](../tests/FactsPDF.Tests/TextDecorationPaintTests.cs), and [bounded CSS contract](css-stylesheets.md#current-source-colored-and-patterned-report-text-decorations). This is current source, not a newly distributed binary or customer licence.

## White space and line wrapping

### Inherited report text flow (source-only)

The existing bounded `overflow-wrap:normal|break-word|anywhere`, `word-break:normal|break-all|break-word`
and nonnegative `text-indent` values can now be declared on `html`, `body`
or ordinary report `div`/`section`/`article`/`blockquote` containers.
Their computed values inherit into descendant paragraphs and headings and
control actual PDF word wrapping, first-line X coordinates and pagination.
An inherited `text-indent` also positions a flat paragraph inside a fixed-column
table cell, including left/centre/right alignment; it does not permit a
direct `text-indent` declaration on the table or its cell paragraph.
Inline elements, list/table structural declarations, unsupported values and
complex text shaping remain outside scope. See the
[bounded inherited CSS contract](css-stylesheets.md#current-source-inherited-report-text-flow).

### Inherited report white-space from document and panels (source-only)

A supported `white-space:normal|nowrap|pre-line|pre-wrap|pre` declaration on
`html`, `body`, `div`, `section`, `article` or `blockquote` now passes its
computed text-whitespace mode to nested report paragraphs and headings.
For example, `section.invoice-notes { white-space:pre-line }` preserves authored
newlines in descendant `p` text without restyling each paragraph. The
renderer uses the same measured line breaking, glyph placement, page
fragmentation and failure modes as an explicit declaration on each child.
A child's winning declaration or `initial` overrides the inherited mode;
`inherit` and `unset` on the container follow CSS text inheritance.
The [PDF equivalence and multi-page NUnit checks](../tests/FactsPDF.Tests/InheritedWhiteSpaceReportTests.cs)
compare inherited and explicitly styled reports and protect prior output
on invalid CSS. Inline `span`, table structural elements, list containers
and unsupported text modes still cannot declare this property. This is a
bounded inheritance extension, not arbitrary CSS Text support.

### Current-source multiline report notes

For controlled invoices, inspections and customer notes, explicit paragraphs and
headings can use `white-space:pre-line` to **retain authored line breaks** from
LF, CRLF, CR and form-feed while continuing to collapse ordinary spaces/tabs.
Lines still soft-wrap to the measured PDF content width and continue across pages;
the final source segment break is discarded. An explicit `<br>` remains a break.
Scoped stylesheet/inline CSS, cascade and explicit p-in-table-cell width work,
but inline/span and table-structural declarations, `break-spaces`, RTL/shaping and
unrestricted CSS Text do not. For unwrapped source lines, use the separate
bounded `<pre>` or `white-space:pre` report mode. Use the separate bounded `pre-wrap` mode when
an authored report must retain visible U+0020 space advances.

The [72-record report](../examples/report-pre-line-notes.html) has an
[independently authored explicit-break oracle](../examples/report-pre-line-notes-oracle.html).
Source and Native AOT PDF text, position, pagination and output restoration
are checked by `WhiteSpacePreLineTests` and `verify_native_feature_paths.py`.
This source feature is not a released package or evaluation grant.

### Current-source preserved-space multiline report notes

Explicit business-report paragraphs and headings can now use
`white-space:pre-wrap` to keep **every authored ASCII space** (including
leading, repeated and trailing spaces) and CRLF/CR/LF/form-feed line breaks.
The spaces are measured PDF glyphs: they affect word positions, automatic
wrapping, paragraph alignment, table-cell line occupancy and pagination.

```html
<p style="white-space:pre-wrap">REF001  ASSET   CHECK
  OWNER:  AB</p>
```

The source-only boundary is deliberate: no tab stops or other control
whitespace (explicit `FPDF1305`), no `break-spaces` or span/container
white-space declarations, RTL or full CSS Text. The separate `pre` mode
preserves these spaces and authored breaks but forbids all automatic wrapping. An unbreakable word or
single unfit space errors with `FPDF1302`, preserving an existing PDF.
CSS cascade, `!important` and CSS-wide reset values use the same
paragraph-style path as `pre-line`; ordinary `normal` and `nowrap` PDFs
remain unchanged.

See the [72-record authored report](../examples/report-preserved-space-notes.html),
[independently authored collapsed-space control](../examples/report-preserved-space-notes-oracle.html)
and [scoped contract](css-stylesheets.md#current-source-preserved-space-report-notes).
Source NUnit and Linux/Windows Native AOT/Poppler evidence check the actual
glyph positions, line breaks, pagination and failed-output restoration.
No released binary, NuGet package or customer grant follows from this change.

### Current-source preformatted report audit blocks

For inspection logs, reconciliations and aligned audit notes, an explicitly
closed `<pre>…</pre>` block or `white-space:pre` on an existing `p`/heading
preserves **every authored U+0020 space** and CRLF/CR/LF/form-feed newline,
without soft-wrapping a line. This is real PDF glyph positioning and pagination,
not an HTML tag accepted without rendering. An explicitly styled inline span
may colour part of a line; `<br>` remains a manual break. The engine uses the
caller's chosen font chain (or built-in Courier when no font is supplied) and
does not silently substitute a browser-style monospace face.

```html
<pre>REF001   OK
REF002   NEEDS REVIEW
TOTAL    002</pre>
```

Long lines that do not fit the resolved content width fail `FPDF1302` rather
than wrapping, shrinking or clipping. Tabs and other control whitespace fail
`FPDF1305`; no tab stops, general CSS Text, nested blocks, or `pre` within
lists/tables are implemented. `<pre>` is an ordinary standalone block, not
a full HTML5 preformatted/semantic renderer. Stylesheets, `!important`,
`inherit`/`initial`/`unset`, page breaks, true font metrics and protected
output still use the established paragraph pipeline. This is source code only,
not a new installable binary or distribution grant.

See the [72-row audit report](../examples/report-preformatted-audit.html),
[independent pre-wrap PDF oracle](../examples/report-preformatted-audit-oracle.html),
[CSS/HTML contract](css-stylesheets.md#current-source-preformatted-audit-blocks),
and source/Native AOT tests.

### `white-space:nowrap` report labels (source-only)

Controlled identifiers or approval labels can use `white-space:nowrap` on `<p>` and headings; multiline inspection notes can use `white-space:pre-line` instead. Spaces still collapse, explicit `<br>` works, and content too wide for the measured line fails with `FPDF1302` without replacing the output. `normal` is byte-identical to the default; `pre` is separately supported as a bounded unwrapped preservation mode, while `break-spaces` and arbitrary inline white-space spans remain unsupported. See [bounded white-space](css-stylesheets.md#current-source-nonwrapping-report-labels) and [multiline notes](css-stylesheets.md#current-source-multiline-report-notes).

### `overflow-wrap:break-word` for long identifiers (source-only)

Long unbroken invoice and approval identifiers can use `overflow-wrap:break-word` on explicit report paragraphs/headings, including flat paragraphs inside fixed-column table cells. The measured PDF layout keeps ordinary words whole when they fit a fresh line, but splits an oversized token at supported glyph boundaries and continues across pages. `white-space:nowrap` takes precedence; inline declarations and an unfit individual glyph reject without modifying a previous PDF. The legacy `word-wrap` name is an alias with the same values, cascade slot and applicability (`WordWrapAliasTests.cs`). `overflow-wrap:anywhere` (and `word-wrap:anywhere`, which Chromium, Firefox and WebKit all accept) is accepted wherever `break-word` is, so a report stylesheet's `.ledger td { overflow-wrap: anywhere; }` renders: CSS Text 3 makes the two differ only in min-content sizing, which FactsPDF never computes (fixed table columns, explicit or containing-block widths), so the PDF is byte-identical to `break-word` in paragraphs, headings, inherited containers, list items, table cells and multi-page ledgers (`OverflowWrapAnywhereTests.cs`). This bounded source-only feature is not full browser CSS Text or automatic hyphenation. See the [contract](css-stylesheets.md#current-source-bounded-emergency-wrapping-for-report-identifiers), [32-entry report](../examples/report-overflow-wrap.html), and [independent manual-break oracle](../examples/report-overflow-wrap-oracle.html).

### Full-width invoice identifier wrapping (source-only)

For tightly spaced reference numbers, use `word-break:break-all` on a whole
`p` or `h1`–`h6` (including a flat `p` inside a fixed-column table cell).
Unlike `overflow-wrap:break-word`, which moves a fitting word whole to the
next line, `break-all` fills the remaining available PDF line using real font
glyph advances; the rest of the identifier continues in source order. CSS
cascade, `!important`, `normal`, explicit `inherit/initial/unset` and
existing `white-space:nowrap` rules apply. It is a bounded simple-glyph
renderer, **not** Unicode grapheme segmentation or a browser CSS Text engine.

The [48-record report](../examples/report-word-break-identifiers.html) and
[separately authored explicit-break control](../examples/report-word-break-identifiers-oracle.html)
exercise source NUnit and real Linux/Windows Native AOT PDF-byte, page-text and
failure-recovery gates. `word-break:break-word` wraps exactly like
`overflow-wrap:break-word` whatever `overflow-wrap` says (`WordBreakTests.cs`).
Unsupported `keep-all`, inline spans, arbitrary container declarations, complex shaping
and width too small for one glyph fail without replacing the previous PDF.
[Exact CSS contract](css-stylesheets.md#current-source-word-break-for-invoice-identifiers).
Source implementation is ac6cec7000b308b403dd95abcd14441240b1f791; this does not update the retained private
`0.1.0-preview.1` candidate, grant customer rights or constitute human PDF approval.

## Lengths, margins and spacing

### Pica and quarter-millimetre CSS for printed reports (source-only)

Use `width:14pc`, `padding:4q`, `border:4q solid #23456a`,
`margin:1pc 0` and `font-size:1pc` in controlled HTML report templates
(one `pc` = 12pt, four `q` = 1mm). Existing bounded CSS properties
render these print lengths in actual PDF text, geometry and pagination.
Invalid values and unsupported elements fail under the original rules
without replacing a previous PDF. See the
[40-entry report](../examples/report-print-pica-q.html), [independent
physical PDF oracle](../examples/report-print-pica-q-oracle.html), and
[exact scope](css-stylesheets.md#physical-pica-and-quarter-millimetre-css-print-units-source-only).

No new CSS property names, full CSS Values/Paged Media, `calc`, CLI
paper-size/`--margin` pc/q flags or distributable preview are implied.
Source commit `ca3aef91e20792782edb49004369dfbf1e9712b3`; the retained candidate has an older SHA.

### Root-relative `rem` and element-relative `em` box lengths (source-only)

For source-built business report boxes, `width:13rem`, `max-width:14rem`,
`min-width:10rem`, and `padding:0.5rem` now resolve against the
computed `html` root font size, or the writer's base font size if there is no
`html` element. The resulting point lengths drive actual box/content widths,
text wrap, centring, borders/backgrounds and page continuation. `rem`
is limited to ordinary blocks, paragraphs and headings for these properties;
image/table/column lengths and border `rem` still reject; bounded text-indent/letter-spacing/word-spacing and paragraph/heading margins accept `rem`.
Unsupported values and unsafe geometry preserve previous output bytes.
The separate **element-relative `em` layout** is also available in source-built controlled reports:
`width:12em`, `min-width:8em`, `max-width:14em`, `padding:0.25em` and
paragraph/heading `margin:0.2em 0.5em` resolve against the **element's own
computed font-size after cascade**, unlike `rem` (the `html` root).
They change real PDF line wrapping, painted boxes and page breaks; negative
or overwide geometry rejects before replacing output. Inline/table/image/col
box lengths, table-cell `em` margins, border/text-spacing `em`, `calc()` and
general container margins remain unsupported. The
[32-entry `em` report](../examples/report-em-layout.html) has a separately authored
[point-value oracle](../examples/report-em-layout-oracle.html) and targeted tests;
this is not part of the retained installable candidate.
See the [root-relative box contract](css-stylesheets.md#current-source-root-relative-report-box-lengths)
and [69-record report](../examples/report-rem-box-lengths.html) with its
[independent absolute-point oracle](../examples/report-rem-box-lengths-oracle.html).
This feature is source-only and not part of the retained installable preview.

### Root-relative paragraph and heading margins (source-only)

Scoped report paragraphs/headings also accept `margin:0.25rem 0.5rem`,
`margin-top:0.5rem` and 1–4 side shorthand values. The computed `html`
root (or the writer's base font size as fallback) drives real PDF vertical gaps,
horizontal text/paint position, wrapping and pagination. Horizontal `auto`
still combines with supported lengths. Negative margins, vertical `auto`,
`calc()`, nonzero body/html margins, list/table/image/inline margins and table-cell `rem`/`em` margins
remain rejected (a zero margin on `<html>`/`<body>` and a zero padding on `<html>` change nothing and are dropped, so `html,body{margin:0;padding:0}` renders, `RootZeroInsetTests.cs`; zero margins and padding and a transparent background on inline text are dropped likewise, `InlineZeroBoxResetTests.cs`, and so are zero margins on `li` and table rows, groups, columns and cells, `TablePartMarginTests.cs`, and zero margins on `ul`/`ol`/`table`/`br` and zero padding on table rows, groups, columns and `br`, `UnusedZeroInsetTests.cs`); bounded paragraph/heading vertical `%` is described below; `div`/`section`/`article` panels have a separate bounded exception. See [the scoped margin contract](css-stylesheets.md#current-source-root-relative-paragraph-margins),
the [32-entry report](../examples/report-rem-margins.html) and its separately
authored [fixed-point oracle](../examples/report-rem-margins-oracle.html).
Unfit output preserves the prior destination. This is source-only.

### Paragraph and heading percentage outside margins (source candidate)

Ordinary `p`, `pre` and `h1`–`h6` outside lists and tables accept
nonnegative vertical `margin-top`/`margin-bottom` percentages via physical,
four-side `margin` and LTR `margin-block` syntax. Values resolve from the
**containing block's content width**, not page height, and alter real PDF
vertical placement, painted backgrounds and borders, heading keep and
multi-page text. `!important`, per-side cascade, CSS-wide reset and explicit
`inherit` from a percentage-margined report panel share the same computation.
Negative/vertical `auto`, `calc()`, list/table percentages and unplaceable
margin geometry still reject, preserving the previous output bytes; there is
no RTL/Paged Media support. Source implementation
`0f6c58655d651ee934cfb2c95272dde54f4c477e`; [exact contract](css-stylesheets.md#current-source-paragraph-percentage-vertical-margins)
and `ParagraphPercentageVerticalMarginTests.cs` provide HTML-to-PDF evidence.
Exact-head CI, genuinely independent review, main merge and any public package
remain separate.

### Current-source logical report spacing (LTR only)

Controlled left-to-right business reports can now use
`margin-inline`, `margin-block`, `padding-inline` and
`padding-block` with one or two values, as alternatives to the corresponding
physical longhands. For example, `margin-inline:auto` centres an explicitly
sized panel, while `padding-inline:8pt 12pt` adds measurable left/right
insets and `margin-block:6pt 9pt` creates real vertical gaps. The same ordinary report boxes also support **eight individual LTR logical
side longhands**: `margin-inline-start`/`margin-inline-end`,
`margin-block-start`/`margin-block-end`,
`padding-inline-start`/`padding-inline-end`, and
`padding-block-start`/`padding-block-end`. For example,
`margin-inline-start:auto;margin-inline-end:auto` centres a fixed-width
report card; `padding-inline-start:6pt` changes the actual first glyph X;
and `margin-block-end:8pt` adds real space below a paragraph or card.
Each longhand takes **exactly one** value and participates independently in
normal physical-side cascade, `!important`, `inherit/initial/unset`,
print and font-relative lengths, box painting, page continuation and strict
failure restoration. Under horizontal left-to-right flow, the logical sizing
properties (`inline-size`, `block-size`, `min-inline-size`, `max-inline-size`,
`min-block-size`, `max-block-size`), corner radii (`border-start-start-radius`,
`border-start-end-radius`, `border-end-start-radius`, `border-end-end-radius`)
and overflow axes (`overflow-inline`, `overflow-block`) also map directly to
their physical longhands (`CssLogicalAndAlignmentShorthandTests.cs`). A 40-reference paginated report has a separately
written physical-side [PDF oracle](../examples/report-logical-longhands-oracle.html)
for the [logical-side example](../examples/report-logical-longhands.html).

This is **LTR normal-flow mapping only**: inline-start = left, inline-end =
right, block-start = top, block-end = bottom. `direction` other than `ltr`, RTL/vertical writing
modes, negative values, other logical properties,
`calc()` and unsupported elements remain outside scope. Body/list/table/
image/inline margins remain rejected, as with their physical longhands.
See the [CSS contract](css-stylesheets.md#current-source-ltr-logical-report-spacing)
and [real report + physical-longhand oracle](../examples/report-logical-spacing.html).
This source change does not update the historical private binary candidate.

## Report panels and box sizing

### Relative positioning, box offsets, z-index and clear (W19)

`position:relative` with `top`/`right`/`bottom`/`left`, `inset` and the logical insets now prints
as Chrome prints it on paragraphs, headings, report panels and `body` outside lists, tables and
flex or grid items: the box is laid out where it stands and everything it paints moves by its
offset (left wins over right, top over bottom; left and right percentages use the containing
block width), the flow around it unchanged. `z-index` takes `auto` or an integer; offsets and
`z-index` on a static box change nothing (byte-identical PDF). `clear` and `br clear` are
accepted and lay out as `none`, since `float` accepts only `none`. A positioned box whose paint
would overlap other content in an order the one-layer PDF page cannot reproduce, a negative
`z-index` over painted content, a nonzero offset on a box that spans pages or leaves the page
area, a percentage `top`/`bottom` and `relative` on other elements fail `FPDF1201`;
`sticky` still fails `FPDF1202`. Floats are not laid out yet. Contract:
[Relative positioning](css-stylesheets.md#relative-positioning); tests:
[RelativePositioningTests](../tests/FactsPDF.Tests/RelativePositioningTests.cs).

### Centred panels and percentage panel margins (source-only)

Controlled `div`, `section` and `article` report panels can now be
centred using bounded horizontal `margin:0 auto`, including constrained
`max-width`, nested decorated boxes and page fragments. Report panels also accept bounded nonnegative vertical percentage margins
relative to their containing content width; ordinary paragraphs/headings
also accept bounded vertical percentages against their containing content width outside lists/tables. The [50-entry percentage-margin report](../examples/report-percentage-panel-margins.html)
and [independent point-length oracle](../examples/report-percentage-panel-margins-oracle.html)
verify actual nested PDF panel spacing, text, paint and continuation pages.
Paragraph/heading percentages and explicit inheritance of a percentage panel margin are now supported in a separate bounded paragraph feature. This earlier panel source change
(`0518b51d7a34457798c748db6753c4270ce20996`) does not relabel previously retained software or authorise
customer release. See the
[panel-margin CSS scope](css-stylesheets.md#current-source-centred-report-panels),
[50-entry example](../examples/report-panel-margins.html) and
[independent point oracle](../examples/report-panel-margins-oracle.html).
This is source-only functionality, not a new installable candidate or
public release.

### Vertical margins on report panels (source-only)

For printed business reports, `div`, `section` and `article` now
support nonnegative top/bottom margins alongside horizontal `margin:0 auto`.
For example, `margin:12pt auto 7pt` centres a painted card and leaves
12pt above and 7pt below its **outside** border, including nested/multipage
PDF content. The margins collapse with their neighbours as in CSS 2 (see
[block margin collapsing](css-stylesheets.md#current-source-block-margin-collapsing-and-list-and-table-margins)).
See the [50-entry sample](../examples/report-panel-vertical-margins.html),
[independent fixed-spacer oracle](../examples/report-panel-vertical-margins-oracle.html)
and [bounded CSS contract](css-stylesheets.md#current-source-real-vertical-report-panel-margins).
Body, images and inline margins remain unsupported; lists and tables take vertical margins (below).
No new installable candidate or human PDF approval is implied.

### Block margin collapsing and list and table margins (source candidate)

Vertical margins now collapse on every block box the way Chrome prints them: adjacent
siblings (so two tables with 20pt margins sit 20pt apart), a parent and its first or
last child when no padding or border separates them, and empty blocks passing through.
`margin:20pt 0` on a `table` and margins on `ul`, `ol`, `menu` and `li` work (lengths,
`em`/`rem`, CSS-wide keywords); `ul`, `ol` and `menu` take Chrome's 1em above and below, none
when nested. A padded or bordered parent keeps its margins apart from its children's, and a margin
that collapses out of a painted parent is not painted inside it. Margins adjoining an unforced page
break are truncated; the `margin-top` after `break-before:page` / `break-after:page` is kept.
Table cells, flex items and grid items keep their children's margins inside, and cell
paragraphs now take padding. Parity with `main` changes for pages with panels (kind
`block-margin-collapse`) and with lists (`list-default-margin`). A percentage vertical margin
on a list or table and a nonzero horizontal table margin fail `FPDF1201`. See
[block margin collapsing](css-stylesheets.md#current-source-block-margin-collapsing-and-list-and-table-margins).

### Lists in table cells, tables beside and inside lists, and table width limits (source-only)

Real report templates put lists in cells (`<td><ul class="x"><li><b>Label</b><span>Value</span></li>…</ul></td>`
with `li{display:flex;justify-content:space-between}`), a table beside a block in a flex or grid
row, a table after text in a list item or after an open `<p>`, and `min-width`/`max-width` on a
table. All four now print as Chrome prints them (within 0.75pt on synthetic probes, strict and
non-strict mode alike): a cell with a list is laid out as one block fragment, so markers, list
and item margins (collapsing inside the cell, never out of it), flex rows, automatic column
widths and row heights follow the ordinary block, list and flex rules; a table is a flex or grid
item sized by its width and content, stretching its body rows when the line is taller; a table
start tag closes an open `p`, splits inline elements around it and may stand in a list item;
and `min-width`/`max-width` limit the table's used width (`min-width` wins). An author
`padding-left` on a list, zero included, now replaces the marker gutter as it does in Chrome, so
`*{margin:0;padding:0}` resets leave the items at the container's left edge. Explicit failures
remain where Chrome cannot be matched: a row with a list that must split across pages (a row
with a list moves whole, like any row), a marked list item that starts with a table, a
`max-width` below the explicit column widths of a table, and a table inside a heading or
`pre` (a table directly in a cell is [nested](tables.md#tables-in-cells)). See [lists in cells](tables.md#lists-in-cells),
[table width constraints](tables.md#table-width-constraints) and
[tables as flex and grid items](tables.md#tables-as-flex-and-grid-items).

### Tables in table cells, footer-only tables and free-text link targets (source-only)

Real report templates nest a table in a colspan cell (`<td colspan="3"><table><tr
style="background-color:transparent"><td style="width:160px">…</td>…</tr></table></td>`),
print invoice totals as a table of only a `tfoot`, and put free text in `a href`. All three now
print as Chrome prints them (within 0.75pt on synthetic probes; the `j1`–`j4` oracle fixtures within
0.15pt): the inner table is cell content laid out with automatic widths in the cell's content width,
the outer row grows to fit and moves whole to the next page like a row with a list; a table may
consist of a `tfoot` alone, of a `thead` and a `tfoot` without `tbody`, and a `tfoot` before the
`tbody` is laid out after it; and in non-strict mode an `href` that is not an absolute HTTPS or
mailto URL draws its text as a link without any annotation and reports `FPDF1103` as a warning
(strict mode keeps the failure). Explicit failures remain where Chrome cannot be matched: tables
nested more than eight levels (`FPDF1003`), a table anywhere but directly in a `td`/`th`
(`FPDF1101`), an inner table wider than the outer cell can give (`FPDF1302`; Chrome overflows), a
row whose nested table must split across pages (`FPDF1302`), a second `tfoot`, a second `tbody`,
a `thead` after the `tbody` or alone (`FPDF1101`). Not matched silently: Chrome splits an outer row
between the inner table's rows and repeats a `tfoot` on every page of a continued table; FactsPDF
moves the row whole and draws the footer once. See [tables in cells](tables.md#tables-in-cells) and
[structure](tables.md#structure-and-placement).

### `min-width` / `max-width` constraints (source-only)

For source-built business reports, `min-width` and `max-width` now constrain
real used block widths, including `width:auto` panels and horizontal auto
margins. For example, `max-width:146mm` caps a report panel, while
`min-width:82mm;max-width:90mm` bounds an invoice-reference box.
`box-sizing:border-box` (also spelled `-webkit-box-sizing` / `-moz-box-sizing`,
legacy aliases sharing its cascade slot, `BoxSizingPrefixAliasTests.cs`; likewise
`-webkit-`/`-moz-border-radius`, `-box-shadow`, `-webkit-`/`-moz-`/`-ms-`/`-o-transform`,
`-webkit-filter`, `-clip-path` and `-backdrop-filter`, `LegacyPrefixAliasTests.cs`)
applies constraints to the padded/bordered outer box; the default `content-box` constrains the content width instead.
`<html>`, inline text and `<br>` also accept `box-sizing` (no width or height applies there), so
`*{box-sizing:border-box}` and `html{box-sizing:border-box}*{box-sizing:inherit}` reach every
block. On a `<table>`, `border-box` makes an explicit width include its padding and borders;
columns, groups, rows, cells and cell paragraphs accept it with no effect (`BorderBoxSizingTests.cs`). Supported
lengths are nonnegative `pt/px/mm/cm/in/%` or zero; `min-width:auto`
and `max-width:none` remove the constraint. Actual over-constrained geometry
is rejected without replacing prior output. This is only ordinary report
blocks/paragraphs/headings; table and inline sizing stay separate; image constraints use their own bounded, aspect-ratio-preserving layout.
See [CSS scope](css-stylesheets.md#current-source-bounded-report-minmax-widths)
and the [runnable report](../examples/report-width-constraints.html).

### Block box sizing and overflow (wave C11)

`width:min-content|max-content|fit-content|stretch` (and the `-webkit-` spellings) size block boxes from
their content or fill their containing block; `height`, `min-height` and `max-height` take percentages of a
definite containing block height (the page area at the root), `max-height` caps every block box and
`min-height:auto` is accepted; `td`/`th`/`tr` `height` sets the row's minimum height; rounded boxes clip to
their inner radius and `overflow-clip-margin` moves the clip edge of an `overflow:clip` axis. Declarations
Chrome ignores on table parts (row and cell min/max heights, row widths, row and column overflow) are
accepted and change nothing. Measured against Chrome 158 (the c11 reference pack); see the
[contract](css-stylesheets.md#block-box-sizing-and-overflow-wave-c11) and `BlockBoxModelCloseOutTests.cs`.
The fixed-height and minimum-height notes below predate this wave: their exclusions of percentages,
`max-height`, lists and paragraphs no longer apply.

### Fixed-height report cards (source-only)

Invoices, inspection reports and status summaries can now use `height:85pt`
on ordinary `div/section/article/blockquote` panels outside tables and lists.
Unlike a syntax-only declaration, it reserves **actual PDF panel height**,
paints the background and borders through that height and moves following
text accordingly. `box-sizing:content-box` adds vertical padding/borders;
`border-box` includes them. CSS cascade, computed `em/rem` and the
independent `min-height` lower bound apply.

The [40-card report](../examples/report-fixed-height-cards.html) and its
[minimum-height physical PDF oracle](../examples/report-fixed-height-cards-oracle.html)
exercise actual Native AOT PDF text, page geometry and protected failures.
Fixed cards must fit on one page **with all their content**: overflow
explicitly fails `FPDF1302` instead of silently clipping or overlapping
the next section. No percentages, `calc()`, `max-height`, list/table/inline
targets or general CSS Sizing. This is current source only at
`9f141fbc33bb2c4a3764b12c6c8c52b8c2bd00bc`, not the older private
preview, an approved reference page or a customer grant.
[Exact CSS contract](css-stylesheets.md#current-source-fixed-height-report-panels).

### Minimum-height inspection cards (source-only)

A controlled business report panel can reserve a visible minimum area using
`min-height:90pt` (also `px/mm/cm/in`, scoped `em/rem` and exact zero).
`div`, `section`, `article` and `blockquote` outside lists and tables
paint their backgrounds/borders over the **actual** minimum height; later text
starts after that box. `box-sizing:border-box` counts vertical padding and
borders inside the specified minimum, while the default `content-box` adds
them. CSS cascade and existing pagination/resource checks apply, and invalid
or unplaceable input preserves the original PDF.

See [the bounded CSS and failure contract](css-stylesheets.md#current-source-minimum-height-report-panels),
[a ready-to-run inspection example](../examples/report-min-height-cards.html)
and [the native PDF / physical spacer oracle](../examples/report-min-height-cards-native.html).
This is not general CSS `height`/`max-height`, percentages, tables, lists,
flex/grid, arbitrary sizing, a new released binary or customer authorization.
A separate, strictly one-page fixed-`height` panel subset is documented above.

## Images

### GIF images

A GIF, bound like any other image or written as a `data:` URL, prints as Chrome prints it: the first frame
of an animation, with its transparent colour kept. A file whose first frame is damaged fails `FPDF1601`.
See [the contract](images.md#gif-files) (`GifResourceTests.cs`).

### Images written inline as data: URLs

`<img src="data:image/png;base64,…">`, `data:image/jpeg;base64,…` and `data:image/gif;base64,…` now render like the same image bound with `WithImage`: each distinct URL is decoded once through the bounded image loader and counts against `MaxImageResources` and `MaxTotalImageBytes` together with the bound images. Other media types, parameters, percent-encoded bodies and unpadded base64 fail `FPDF1103` ([data URLs](images.md#data-urls), `LinkTargetAndDataImageTests.cs`).

### Inline images and svgs on the line, as in Chrome

A logo header (`<header><svg …></svg></header>`) was about 4px shorter than in Chrome: FactsPDF laid every `img` and `svg` out as a block, while Chrome puts a default (`display:inline`) image on a line box whose strut leaves the text's descender space below it. An `img` or `svg` is now an atomic inline in its paragraph's line boxes: its bottom sits on the baseline, the line keeps the strut, `vertical-align` (`baseline`, `middle`, `top`, `bottom`, `text-top`, `text-bottom`, lengths and percentages) moves it, it wraps as one unit with a wrap opportunity on each side, it can sit between words in a paragraph, `span`, link (whose annotation covers its box) or list item, and a line holding a tall image moves to the next page as a unit. Padding, borders and a background paint with it; margins fail `FPDF1201`. `display:block` (and `display:inline-block`, which is the same as inline for an image) is accepted on `img` and `svg`, and `display:block` keeps the old block layout byte for byte. Pages whose images were default-inline now have the gap below them, like Chrome ([inline images in line boxes](images.md#inline-images-in-line-boxes), `InlineReplacedElementTests.cs`).

### Lines that only just fit

Chrome adds up a line in layout units of 1/64 pixel: the text of each style is rounded up, images and box edges down, and the line may be one unit wider than its box. FactsPDF now counts the same way, for breaking lines and for boxes sized by their text, so a line that only just fits breaks at the same word (`LineBreakLayoutUnitTests.cs`).

### Centred pictures in paragraphs

Rich text editors centre a picture with `<p><img style="display:block;margin:0 auto"></p>`. The paragraph now holds the image as a block, with its text above and below on lines of its own, as in Chrome ([blocks inside inline elements](css-stylesheets.md#blocks-inside-inline-elements), `BlockInInlineTests.cs`). In the same change `text-indent` stopped moving text that follows a block inside the same element.

### Margins of inline images, and rounded images

A margin on an inline `img` or `svg` failed the document, and so did `border-radius` on any image. A line now places
the image by its margin box, so side margins move the text, a bottom margin raises the image, `vertical-align` aligns
the margin edges, and wrapping and content-sized boxes count the margins. `border-radius` cuts the picture along the
inner curve of its border and padding, with `object-fit` too. `box-shadow` paints on any image, and `opacity` on a JPEG
or PNG image without other paint. Negative margins and an `outline` around rounded corners still fail. Details: [images.md](images.md#inline-images-in-line-boxes).

Evidence: `InlineReplacedElementTests.cs`; about 60 authored cases rasterised beside Chrome 159.

### Transparency in inline SVG

`fill-opacity`, `stroke-opacity`, translucent colours and `opacity` in an inline `svg` used to fail (or, for a translucent colour after translucent colours reached CSS, paint opaque). They now paint with the same PDF constant-alpha states as the rest of FactsPDF; a fill and stroke of different alpha paint as two paths. Group `opacity` is painted by multiplying it into each paint's alpha, which is exact only when the group's paints do not overlap, so overlapping paints or a shape that both fills and strokes under `opacity` below 1 fail `FPDF1103` ([inline SVG transparency](images.md#inline-svg)).

### Inline SVG logos as vector paths

Report templates embed the company logo as an inline `svg`. It is now drawn as PDF vector paths (never rasterised) in a block box sized from its `width`/`height` attributes, `viewBox` and CSS, with `g`, `defs`, a one-shape `clipPath`, `path` with the full path data grammar (arcs and quadratics become cubic Béziers), `rect`, `circle`, `ellipse`, `line`, `polyline`, `polygon`, transforms, and inherited `fill`/`stroke` paint in any opaque CSS colour, `currentColor` or `var()`. A `clip-path="url(#id)"` naming an id that no element has clips nothing, as in Chrome. Transparency, dashes, gradients, `text`, `use` and other content fail explicitly (`FPDF1102`/`FPDF1103`); svg content counts toward `MaxDisplayCommands`. A synthetic comparison page differs from Chrome 158 in 0.02% of its ink pixels ([inline SVG](images.md#inline-svg), `InlineSvgTests.cs`).

### Computed `em/rem` image geometry in business reports (candidate)

A bound JPEG/PNG logo or evidence photo may size its PDF image matrix with
`width:8em`, `max-width:6rem`, `height:2em`,
`min-height:3rem` and `padding:0.25em`. `em` uses the image's final
computed font size; `rem` uses the HTML root. The same geometry works for
standalone and direct fixed-column cell images with the existing cascade,
`!important`, `box-sizing`, text-following placement and page movement.
The [new source test](../tests/FactsPDF.Tests/FontRelativeImageSizingTests.cs)
compares actual PDF bytes with independent physical-length oracles and
checks protected output on invalid combinations. Earlier physical-only image
notes below document their original milestone scope. Still excluded:
image height percentages, negative lengths, `calc`, object-fit, automatic
external loading, table structural relative sizing and image splitting.

### Bounded image height limits for report logos and photos (source-only)

Explicitly bound JPEG/PNG images now accept nonnegative physical
`max-height` and `min-height` in `pt/px/mm/cm/in`, or `max-height:none`
and `min-height:initial` to remove a constraint. With `height:auto`,
the **actual PDF image matrix** preserves native pixel aspect ratio when a
vertical limit changes height; with an explicit physical `height`, the
width axis remains independently authored. `min-height` wins contradictory
`max-height`, and `box-sizing:border-box` includes vertical
padding/borders exactly once. Applicable to standalone images and direct
fixed-column table-cell items; no network resources, percentage/em/rem
height limits, `calc`, `object-fit`, arbitrary aspect-ratio fitting
or silently violated horizontal constraints. Impossible dimensions
fail `FPDF1201/1202/1302` while preserving existing PDFs.

The [36-record height-constrained report](../examples/report-image-height-limits.html)
and [separately authored physical matrix control](../examples/report-image-height-limits-oracle.html)
exercise multiple PDF pages, searchable text, PNG resources, Linux/Windows
Native AOT, qpdf/Poppler geometry, and failure recovery. This is a current
**source** capability under review; it is not a rebuilt private candidate,
human-approved page or customer licence.
[Exact boundary](images.md#bounded-image-height-limits).

### Explicit physical image heights for logos and report photos (source-only)

Explicitly bound JPEG/PNG images now support `height:36pt` for standalone
images and direct fixed-column `td/th` image items. With automatic width,
the used PDF image width follows the source image's intrinsic pixel ratio.
Specifying both width and height independently controls the PDF image matrix.
`box-sizing:border-box` deducts vertical padding and borders once, and
existing min/max-width only constrains the width axis when height is fixed.

The [36-record report](../examples/report-image-heights.html) and
[independently authored physical-width oracle](../examples/report-image-heights-oracle.html)
are exercised through NUnit and Linux/Windows Native AOT/qpdf/Poppler PDF
geometry, searchable text and recovery gates. No percentages, image em/rem,
object-fit, implicit auto-shrink or network loading. Unsupported or unplaceable
dimensions fail without replacing a previous PDF. This is current **source**
at `7afae6b56ba8ddbaad2f434cfb4a9d35f8b7a2dd`, not a rebuilt private preview, human approval or customer grant.
[Precise image contract](images.md#explicit-physical-image-heights).

### Bounded image sizing for report logos and evidence photos (source-only)

Explicitly bound JPEG/PNG images can now use `max-width:100%` and
`min-width` (bounded nonnegative print lengths/percentages), with
`box-sizing:border-box` for image padding and borders. Actual PDF image
matrices scale to the used **content** width while preserving the source
aspect ratio; direct images in fixed-column cells use the true cell width,
including `colspan`. The existing CSS cascade and explicit
`inherit/initial/unset` apply. No unrequested automatic shrinking,
`height`, `object-fit`, network fetch, `calc()`, image `em/rem`,
transforms, or fractional page splits. Unplaceable images fail before
replacing an existing output.

The [36-record inspection report](../examples/report-responsive-images.html),
[independently authored fixed-width control](../examples/report-responsive-images-oracle.html),
NUnit image/row tests and Linux/Windows Native AOT/qpdf/Poppler gate verify
real PDF bytes, searchability, pagination and protected error recovery.
[Precise image contract](images.md#responsive-standalone-and-cell-image-widths).
Engine source `b6bebe8e3b97f13190148c6f53bed49ec2678ede`;
new private software, human reference approval, CI and customer rights are separate.

## Tables and lists

### Border-spacing, row groups, repeated footers and wide tables (C12)

Tables accept the legacy `cellspacing` attribute as a presentational hint for both axes, and `cellpadding` maps to that many pixels of padding on every `td` and `th` of the table (each nested table keeps its own). Author CSS
can override both, including in cascade layers. See [table spacing](tables.md#border-spacing-and-empty-cells)
and the [attribute render cases](../tests/compat/attr.json).

Tables now print with Chrome's user-agent `border-spacing:2px`: in the separated border model every
cell stands 1.5pt from its neighbours and from the table's padding, above every row and below the
last, which earlier versions left out of every default table. `border-spacing` takes one or two
non-negative lengths, truncated to whole CSS pixels as Chrome does, and the collapsing model ignores
it; columns written to sum to the table width shrink to make room as in Chrome, and percentage columns
share the width less the spacing. A long table drops the spacing above the first row of each
continuation fragment. Any number of `thead`, `tbody` and `tfoot` groups may appear in any order (the
first `thead` is the header, the first `tfoot` the footer, others are body groups), the header may
have several rows and they all repeat, and the footer repeats at the foot of every fragment as in
Chrome's print unless header and footer take more than a quarter of the page or the `tfoot` is
`display:table-row-group`. `caption-side:bottom` places the caption below the table (after the last
fragment), `empty-cells:hide` leaves empty cells unpainted, and tables take up to 1000 columns.
`rowspan` spans rows as in Chrome, also across page breaks ([cells that span rows](tables.md#cells-that-span-rows)).
Still failing: a repeated footer in a collapsed table, and a bottom caption
that does not fit below its table's last row (`FPDF1302`). Details: [border-spacing and empty
cells](tables.md#border-spacing-and-empty-cells), [long tables](tables.md#long-descriptions-across-pages),
[captions](tables.md#captions); tests: `TableSpacingAndGroupsTests.cs`.

### Flow content in list items, descriptions and table cells; display:none everywhere; hr anywhere

Any flow block (`div`, `section`, `article`, `aside`, `nav`, `main`, `header`, `footer`, `hgroup`,
`search`, `figure`, `figcaption`, `blockquote`, `address`, `dl`/`dt`/`dd`, `h1`–`h6`, `pre`, `hr`,
lists and tables) may stand inside a `li`, a `dd` and a `td` or `th`, nested as deep as the element
and depth limits allow, and lays out with the ordinary block layout as Chrome prints it: margins
collapse per CSS 2 among the blocks of an item or a cell, an outside list marker sits on the first
line found inside the item (past a leading rule), and a cell is a formatting-context root whose
height comes from its block content. Text and inline elements around a block in a cell form their
own lines. A table may now stand inside the block content of a cell (a `div` or list item in a `td`).

`display:none` and the `hidden` attribute remove every element with a box or inline content: blocks
and paragraphs in lists and cells, `li`, lists, inline elements (`span`, `a`, `q`, ...), `br`, `img`,
`svg`, form controls, `hr` and `table`. The text around a removed element joins as if it were absent,
a hidden `li` is not numbered, and hidden content is still validated. `display:block` on a block is
accepted anywhere.

`hr` stands in list items, description lists and table cells, closes an open `p` as the HTML parser
does, takes `height` and `min-height` for its content box and gets Chrome's `margin-inline:auto`, so
a rule with a `width` is centred.

Still failing: a block inside a paragraph, heading or `pre` (`FPDF1101`; a block inside an inline
element splits it, see [inline formatting](#inline-block-and-blocks-inside-inline-elements)),
an `hr` in a heading or `pre` (`FPDF1101`), block content in a `caption`
(`FPDF1101`), a table row whose block cell must split across pages (`FPDF1302`, the row moves whole
when it fits), a marked list item whose only content is a rule (`FPDF1201`), `display:none` on table
rows, row groups, cells, captions, columns, `html` and `body` (`FPDF1201`) and `hidden` there
(`FPDF1103`). Pinned by `FlowContentAnywhereTests`. Details: [tables](tables.md#block-content-in-cells),
[lists](lists.md), [display suppression](css-stylesheets.md#current-source-bounded-report-display-suppression).

### List markers, counter styles, `::marker`, `attr()` and quotes as Chrome prints them

Every ordered list moved: an outside marker box now holds the marker with its suffix space (`"1. "`),
rounded up to Chrome's 1/64 px unit, and ends at the item's border-box left edge, so at 10pt DejaVu the
full stop ends 3.2pt before the text as in Chrome (before: half an em, 2.1pt further left); discs,
circles and squares use Blink's whole-pixel symbol geometry, and inside markers take their box (or
symbol + 1px + 1em) on the first line. An item holding only a nested list hangs its marker on the nested
first line, the item's `text-transform` no longer reaches its marker, and lists nest past two levels
(the third unordered level is `square`). `list-style-type` adds `decimal-leading-zero`, `lower-greek`,
the Armenian and Georgian styles, `cjk-decimal`, the earthly branch and heavenly stem, the kana styles
and strings, and out-of-range ordinals print in the style's fallback (roman 4000 prints `4000.`); `start`
and `value` take zero and negative integers, `value` works in `ul`/`menu`, and a list item's
`counter-increment`/`counter-set` of `list-item` renumbers it. `::marker` sets the marker's colour, font,
spacing and content; `content` adds `attr()` and `open-quote`/`close-quote`/`no-open-quote`/
`no-close-quote`, which share their depth with `q`; and `quotes` now picks the marks. Still failing:
`list-style-image`, `content:url()`, multi-symbol `@counter-style` systems, the CJK informal/formal systems, armenian from
10000, `counter-reset` of `list-item`, quotes:auto outside English. Pinned by
`ListMarkerChromeGeometryTests`, `ReportListControlsTests`, `QuoteElementTests` and `CssCounterTests`.
Details: [lists](lists.md#markers-counter-styles-and-marker-as-chrome-prints-them-c13).

### Menu lists

`<menu>` renders exactly like `<ul>`: disc markers, the marker gutter,
nesting (mixable with `ul`/`ol`), `list-style` and the CSS
cascade, and pagination; every invalid shape fails with the same code as the
`ul` spelling (`MenuElementTests.cs`). It adds no toolbar-menu semantics.

### Automatic table column widths

A table without a `colgroup`, or whose `col` elements all lack a width, now
sizes its columns from its cells' min-content and max-content widths the way
browsers do, instead of failing: a table without a width shrinks to its
content, a wider or explicit width is shared out by each column's content
range, and long text wraps inside its column. The first row sets the column
count; `colspan` cells widen the columns they cover as in browsers. Measured
cell edges and widths match Chrome 158 within 0.15pt on 26
synthetic fixtures with the same font (`TableAutoLayoutTests.cs`,
`scripts/table-auto-layout-oracle.ts`). `col` widths in a partly sized
`colgroup` and `td`/`th` `width` in print lengths or percentages join in as in
Chrome: fixed widths constrain their column, percentages take their share.
Percentage cell padding takes no part in sizing the columns: it is a share of the
finished table. Percentage image sizes in such tables fail `FPDF1302`;
`table-layout` still fails `FPDF1201`; fixed-column tables are unchanged. See
[automatic column widths](tables.md#automatic-column-widths).

### Table captions, collapsed borders and centred th

`th` cells are centred by default, as Chrome's user-agent stylesheet centres them, unless
their parent's computed `text-align` is set (an author `text-align` on a `tr`, row group,
`table` or ancestor is inherited instead). A `caption` as the table's first child renders
above the table at its width, centred by default, with its own padding, borders and background,
and stays with the table's first page fragment. `border-collapse:collapse` resolves shared
borders with the CSS 2.1 rules Chrome uses (hidden, width, style, then cell over row, row group
and table), lays cells out with half of each border, paints the winning borders centred on the
grid lines and lets row and row group borders take part, so zebra rules look as in Chrome; a
page break paints half of the broken line on each fragment. `caption-side:bottom`, caption
margins and width, `col` borders and collapsed rows that must split across pages still fail
(`TableCaptionCollapseTests.cs`). See [captions](tables.md#captions) and
[collapsed borders](tables.md#collapsed-borders).

### Label/value rows and row backgrounds

Any table row may mix `th` and `td` cells, so a body row can pair a bold label
`th` with its value (`<tr><th>Invoice number</th><td>INV 2041</td></tr>`).
`background-color` on `tr`, `thead`, `tbody` and `tfoot` paints under every cell of
the row or group without a background of its own, where Chrome paints it; the
header keeps its background on every page. Row and group padding still fail, and their
borders fail outside collapsed-border tables (`TableRowDetailsTests.cs`).

### Table footer rows

A `<tfoot>` directly after the `tbody` holds one or more ordinary `td` rows,
such as an invoice's total. They render exactly like the same rows appended
to the `tbody`: once, after the body rows, with the same cascade, inheritance
(`tfoot{color:…}`, `tfoot td{…}`) and pagination. They are not repeated on
each page fragment, so `tfoot{display:table-row-group}` is accepted and changes
nothing while `tfoot{display:table-footer-group}` fails `FPDF1202`. `th` cells and a `tfoot` before the `tbody` fail with
`FPDF1101` (`TableFooterElementTests.cs`).

### Font-relative padding for fixed-column invoice cells (candidate)

Fixed-track `td`/`th` can now resolve bounded `em` padding from
their own final font size and `rem` from the HTML root font size. These
values reach measured cell content widths, real PDF text placement, painted
cell boxes, repeated headers and multi-page reports. Physical/logical
padding shorthand and side longhands share the existing cascade and
`!important` rules. See the [24-line invoice](../examples/report-cell-relative-padding.html),
[physical-point control](../examples/report-cell-relative-padding-oracle.html)
and [PDF equality, font, pagination, and output-protection tests](../tests/FactsPDF.Tests/TableCellRelativePaddingTests.cs).
Table/col/row box lengths, independent paragraph insets, negative lengths,
`calc()` and impossible track geometry remain unsupported. Not a shipped
package or full CSS table layout.


### Table cell `vertical-align` (source-only)

For business tables with multiline descriptions, `td`/`th` now accept `vertical-align:top`, `middle` or `bottom` to position a shorter cell's text or image within the complete painted row. A `vertical-align` on `tr`, `thead`, `tbody` or `tfoot` reaches the cells by inheritance, as in Chrome, unless the cell or a closer row part sets its own. Whole rows and intact repeated headers work across pages. Rows needing independent cell-by-cell continuation reject `middle`/`bottom` instead of pretending to align; inline baseline alignment and general CSS table layout remain unsupported. Outside cells the initial value `vertical-align:baseline` (as written by CSS resets) is validated and dropped, since inline text already sits on its baseline; on a cell it still fails `FPDF1202`. See the [40-row report](../examples/report-table-vertical-align.html), [physical-padding oracle](../examples/report-table-vertical-align-oracle.html) and [table contract](tables.md#vertical-alignment-in-whole-table-rows).

### Current-source list marker placement in business registers

The existing ordered/unordered report lists can now place measured numeric, alphabetic, Roman or vector bullet markers `inside` the first line rather than in the default outside gutter. Both `list-style-position` longhand and a restricted one- or two-term `list-style` shorthand participate in real CSS cascade and generate actual searchable PDF text/vector marks. An inside marker reserves its measured first-line advance, while subsequent wrapped lines regain the content edge; pagination retains a single marker per item. The old default outside-list PDF path remains byte-identical.

Examples: `examples/report-list-marker-inside.html`, `examples/report-list-marker-inside-oracle.html` (separately authored longhands) and `examples/report-list-marker-outside-control.html`. Focused managed/layout/failure tests are in `ListMarkerPositionTests.cs`, and Native AOT/qpdf/Poppler evidence is in `verify_native_feature_paths.py`. Only supported `ol/ul/li` contexts, known marker kinds, and `inside/outside` are accepted; no URL images, CSS counters, RTL or generic list formatting.

### Current-source selectable report-list markers

Business reports may set `list-style-type` on an existing `ol`, `ul`
or individual `li` to render actual numbered or unnumbered PDF lists.
For example:

```html
<style>
  ol.inspections { list-style-type: lower-alpha; }
  ol.actions { list-style-type: upper-roman; }
</style>
<ol class="inspections"><li>Inspect equipment</li><li>Record outcome</li></ol>
<ol class="actions"><li>Assign owner</li><li>Schedule follow-up</li></ol>
```

Supported kinds: `disc`, `circle`, `square`, `decimal`, `lower-alpha`,
`upper-alpha`, `lower-roman`, `upper-roman`, `none`. Ordered lists normally remain
decimal and unordered lists remain vector discs, preserving old PDF bytes.
`circle` paints a transparent-centre stroked ring; `square` paints a filled
vector square in the item colour. Both honour the measured list gutter,
first-line marker placement, page continuation and display-command limits.
Alphabetic labels progress `a`…`z`…`aa` and Roman labels use standard
subtractive notation through 3999. Text markers use caller-supplied fonts,
measured per-list gutters, and one marker on the first line even across
pages. `none` removes the marker, not the item's text; it retains the
existing list layout indentation. CSS cascade, `!important`, and
`inherit/initial/unset` apply; nested lists retain their own defaults
unless explicitly overridden. Unsupported marker kinds, lists over two
levels, placement on non-list elements and unavailable marker glyphs fail
explicitly, preserving the existing PDF destination.

[74-entry paginated facilities report](../examples/report-list-marker-styles.html),
[80-entry circle/square multi-page report](../examples/report-list-vector-shapes.html),
[bounded CSS contract](css-stylesheets.md#current-source-bounded-list-marker-types),
[full list mechanics](lists.md). This is a source-only capability:
**no preview binary, NuGet publication, commercial grant or human PDF
approval** follows from this change.

### HTML `type` on ordered clauses

Legal and contract templates write `<ol type="1"><li>Clause<ol type="a"><li>Sub-clause</li></ol></li></ol>`.
`type` on `ol` (`1`, `a`, `A`, `i`, `I`, case-sensitive), `ul` (`disc`, `circle`,
`square`, `none`) and `li` (either set) is a presentational hint for
`list-style-type`: byte-identical to the matching `list-style-type` on that
element, and any author `list-style-type` or `list-style` on it wins. Other
values and other elements fail `FPDF1103` ([contract](lists.md#html-type-attribute),
`ListTypeAttributeTests.cs`).

### Current-source report list continuation and numbering

Ordered business report actions can continue from `<ol start="21">`,
count down via `<ol reversed>`, or reset an item with `<li value="43">`
inside `ol`. A one-token shorthand such as `list-style:upper-roman`
or `list-style:square` uses the same real PDF text/vector marker,
CSS cascade, font measurement and pagination as `list-style-type`.
Unstyled lists retain byte-identical PDF output.

This is a **bounded subset**: only ASCII positive ordinals 1–999999,
only direct `ol > li` value overrides, and one existing marker kind or
CSS-wide keyword per `list-style`. No arbitrary CSS Lists semantics,
inside/position/images/counters, negative ordinals or
list-item `value` on `ul`; invalid inputs fail without overwriting
a destination. See the
[77-entry pagination example](../examples/report-list-continuations.html)
and [exact list contract](lists.md#current-source-ordered-list-sequencing-and-bounded-shorthand).
This is current source, **not** a new retained binary, public NuGet or
customer distribution grant.

## Report elements

### Clickable HTTPS and mailto report references (source-only)

Controlled reports may place `<a href="https://example.com/order/42">Track the
order</a>` or `<a href="mailto:sales@example.com">Email sales</a>` inside
existing inline text contexts, including flat table cells. FactsPDF writes
actual PDF `/Link` URI annotations on the already laid-out glyph runs, with
page-local rectangles following wrapping and pagination; the text remains
selectable/searchable. By default anchor text is blue and underlined; scoped
CSS colour, font and `text-decoration` rules (including `!important`) work
through the existing cascade. Each linked run counts toward the display
command limit. No network requests are made while generating the PDF.

A valid `href` is required and limited to an absolute ASCII HTTPS URI with a
host and no embedded credentials, or a single plain unquoted ASCII `mailto:` mailbox with dot-separated
DNS-style labels (not a quoted mailbox, address literal, path or port), without
query parameters. URL length is limited to 2048 characters, percent escapes
must be well formed. An invalid/relative/HTTP/file/JavaScript URL or missing
`href` fails `FPDF1103` without replacing an existing PDF, except in non-strict
mode (`--strict=false`, `WithStrict(false)`), where an `href` that is not such a
URL (free text, a relative path, a fragment, `http:`, `javascript:`, `file:`) still
draws its text exactly as an ordinary link looks (blue, underlined, byte-identical
to that text in a `span`), writes **no** link annotation and reports the same
`FPDF1103` as a warning at the `<a>`; no unsafe target is ever written to the PDF
(`LinkHrefFallbackTests.cs`). An `a` without any `href` is not a link: it renders
its content as ordinary inline text (no blue underline, no annotation) in both
modes. Nested anchors,
block descendants and general DOM navigation fail. `target` (`_blank`, `_self`,
`_parent`, `_top` or a name) and hyperlink `rel` types (`noopener`, `noreferrer`,
`nofollow`, `external`, `sponsored`, `ugc` …) are validated and ignored, since a
PDF link always opens outside the document; an empty or other underscore `target`
and an empty or unknown `rel` fail `FPDF1103` (`AnchorTargetRelTests.cs`). A `<base>` in the
head with an absolute `http`/`https` `href` makes relative `href`s (paths, queries,
fragments) resolve against it as Chrome resolves them; a relative base, which would resolve
against the unknown document URL, does not (`BaseElementTests.cs`). Absolute `http` and `https`
URLs, fragments included, are accepted when written exactly as Chrome serializes them
(`http://example.com/a#b`, not `http://Example.com` or `http://example.com:80/`), so the PDF
holds the same URI Chrome writes (`LinkTargetAndDataImageTests.cs`). In-document links
(`#name`, or the base URL with a fragment) jump to a named destination at the top-left corner of
the target block's border box, as Chrome writes them; see
[in-document links](css-stylesheets.md#scoped-inline-hyperlink-styling-source-only)
(`FragmentLinkTests.cs`). `download` and full HTML anchor semantics are not implemented. Links are external PDF actions, not embedded
content or a claim that target addresses are trusted.

[Business order sample](../examples/report-clickable-orders.html),
[real PDF/CLI/TrueType/NUnit cases](../tests/FactsPDF.Tests/ReportHyperlinksTests.cs)
and [Linux/Windows Native AOT verifier](../scripts/verify_stylesheets.py).
Implementation source `9a19096a69f323bda3c7678c590a96b19ad98864`;
exact-head checks, independent review, human approval, private software and
commercial distribution rights remain separate.


### Current-source business-report quotations

The standard `<blockquote>…</blockquote>` element now creates a **real**
inset PDF report panel, with default outside margins of **8pt vertically
and 24pt horizontally**. Quoted paragraphs and inline emphasis inherit the
existing font styles, while measured text, optional solid borders, backgrounds,
padding and page continuation use the same renderer as `div` report panels.
For example:

```html
<blockquote style="border-left:2pt solid #28557a;padding:7pt">
  <p>Inspection evidence: all nominated checks were completed.</p>
</blockquote>
```

This is a bounded quote **layout** feature, not citation metadata
or browser-complete `blockquote` semantics (the [tagged PDF](tagged-pdf.md) writes a `BlockQuote` structure element). `cite` attributes, nesting inside
lists/tables/inline elements, negative vertical margins (and percentage vertical margins on paragraphs),
CSS `height`, arbitrary/per-corner rounded geometry and arbitrary HTML are
unsupported and explicitly rejected. The quote is source-only: it does not
update the retained preview binaries or grant customer distribution rights.
[Real 44-item quote report](../examples/report-blockquotes.html),
[independently authored div oracle](../examples/report-blockquotes-oracle.html) and
[exact CSS/HTML contract](css-stylesheets.md#current-source-bounded-quoted-report-panels).

### Current-source horizontal report dividers

A standalone HTML `<hr>` now paints a real **1pt current-text-colour rule**
with 8pt outside spacing above and below. `<hr />` is
equivalent. Templates may customise the separator through the existing
bounded `width`, `min-width`, `max-width`, `margin` (nonnegative
vertical lengths and horizontal `auto`), `padding`, `box-sizing`,
`color`, `background` and solid `border` declarations. The rule
follows its containing width and moves intact to the next page when needed.
`font-size` affects only supported rule-local `em` box lengths.

This is a **void block separator**, not unrestricted HTML or CSS: no
content, table/paragraph/list/inline nesting, arbitrary `height`,
pseudo-elements, arbitrary/patterned rounded borders or resource URLs.
Unsupported declarations fail explicitly and preserve an existing output.
See the [scoped CSS contract](css-stylesheets.md#current-source-html-horizontal-report-rules),
[44-entry report](../examples/report-horizontal-rules.html), and the
[independently authored painted-box oracle](../examples/report-horizontal-rules-oracle.html).
This source feature is not a public NuGet/CLI release or a new private binary.

### Current-source grid columns

Label/value lists written as
`display:grid;grid-template-columns:1fr auto;gap:12pt;align-items:start`
render: auto-placed items fill fixed, percentage, `fr` and `auto`
columns row by row, with the auto column as wide as its widest value and the
`fr` column taking the rest. Pages break between rows. See the
[grid contract](css-stylesheets.md#current-source-grid-columns).

`grid-gap`, `grid-row-gap` and `grid-column-gap` are the CSS Grid names of `gap`, `row-gap` and `column-gap`: they share the
properties' values, cascade and errors in flex, grid and multi-column containers.

### Grid templates, placement and areas

Dashboard and card layouts written for the web now print as Chrome prints them:
`grid-template-columns:repeat(auto-fill,minmax(80pt,1fr))` card walls,
`grid-template-areas:'head head' 'side main'` page skeletons with
`grid-area:head`, `grid-column:1/-1` headers, `span 2` tiles,
`grid-auto-flow:dense` packing, `grid-template-rows:30pt 1fr` with a `height`,
named lines, `fit-content()`, `min-content`/`max-content`, `grid-auto-rows`
and the `grid`/`grid-template` shorthands. Tracks are sized by the full CSS
Grid track sizing algorithm, spanning items included; a row that does not fit
the page is split between pages as Chrome splits it. `subgrid`, `masonry` and
`inline-grid` still fail. See the
[grid contract](css-stylesheets.md#current-source-grid-columns).

### Multi-column text

Newsletters, glossaries and address lists written with `column-count:2`,
`column-width:12em` or `columns` print in balanced columns with the normal 1em
gap (respecting paragraph `orphans`/`widows` when balancing), `column-rule`
lines, `column-span:all` headings across the columns and `column-fill:auto`
(filling columns sequentially without trailing bottom-margin padding when
unconstrained); a long column text fills each page and balances the last under
`balance`. Nested multi-column containers, forced page breaks inside columns and
overflow columns fail `FPDF1201`. Box outlines paint after sibling backgrounds,
TrueType `overline` tracks font ascent, default-family `font-stretch` matches
against the mapped `serif` family when it shares the regular chain's lead font,
and unitless math on `font-size-adjust`/`zoom` rejects `FPDF1202` in
strict and non-strict mode (`scale` now resolves number results). See the [multi-column contract](css-stylesheets.md#multi-column-layout).

### Flex rows split between pages and overflowing flex lines

A flex row whose items do not all fit the rest of the page is now split between
pages as Chrome splits it, each item continuing at the top of the next page and
stretched item boxes reaching every slice's end, instead of failing `FPDF1302`;
an item taller than a page is split the same way. Items that cannot shrink
overflow their line, placed by `justify-content` and `align-items` as in Chrome
(`safe` positions fall back to start). See the
[flex contract](css-stylesheets.md#current-source-flex-containers).

### Current-source `::before` and `::after` generated content

Label prefixes and divider lines written with generated content now render:
`.note::before{content:"Note: ";font-weight:bold}` puts bold text before a
paragraph, and `.divider::before,.divider::after{content:"";flex-grow:1;height:1px;border-top:1px solid #edeff3}`
draws growing lines either side of a centred flex title. Badges, bullets and separators written as inline text
with padding, borders, margins or a background, or with `display:inline-block`, are laid out as a `span` is. Strings (joined,
escapes decoded) become inline text, or a block box in a flex container or
with `display:block`; `counter()`, `attr()`, `url()` and quotes fail
`FPDF1202`. Against Chrome print output the divider lines differ by at most
0.37pt. See the
[generated content contract](css-stylesheets.md#current-source-before-and-after-generated-content).

### Current-source single-line flex rows

Report header bars, label/value rows and toolbars written with
`display:flex` now render: `.flex{display:flex;justify-content:space-between}`
with text and logo blocks, `ul.list-info li{display:flex;justify-content:space-between;column-gap:10pt}`
with a label and a value `span`, and inline
`style="display:flex;align-items:flex-start"` rows. Items are sized from their
real glyph widths and laid out with `flex-grow`, `flex-shrink`, `flex-basis`,
`justify-content`, `align-items`/`align-self` (including `baseline` and
stretched boxes and images), gaps, `auto` margins and `order`. A row stays
whole on one page: rows of short items move to the next page, and rows a
browser would split fail `FPDF1302`. Multi-line and column containers are
covered in the next note. Against Chrome print output with the same
fonts, word origins differ by at most 0.28pt horizontally. See the
[flex contract](css-stylesheets.md#current-source-flex-containers).

### Current-source wrapping, column and reverse flex containers

Card grids, tag clouds, stacked sidebars and right-aligned toolbars written
with flexbox now render: `.cards{display:flex;flex-wrap:wrap;gap:8pt}`,
`.sidebar{display:flex;flex-direction:column;min-height:200pt}` with a
`flex-grow:1` body, and `flex-direction:row-reverse` button rows. Every
`flex-direction` and `flex-wrap` value is laid out by the CSS flexbox
algorithm (and the legacy `-webkit-*` flex, alignment, corner-radius, background-layer,
`transform-style` and `perspective` aliases, plus `place-content`/`place-items`/`place-self`
shorthands, share the standard cascade slots and layout; `place-self` also centres or end-aligns a normal-flow block-level box through `justify-self`): line breaking with the column gap, per-line flexible lengths,
`align-content` over a container's free height, `row-gap` between lines and
column items, `justify-content` and `align-items`/`align-self` measured from
the main and cross start of the direction (with `start`, `end`, `left` and
`right` kept to the physical edges), `first baseline`, `last baseline`,
`anchor-center` and `safe`/`unsafe` positions. Column items take their
content height, grow into a `height` or `min-height` and shrink no further
than their content. The lines of an automatic-height wrapping row, and the
items of an automatic-height column, may be split between pages as a browser
splits them; containers whose visual order differs from document order stay
together or fail `FPDF1302`. Text stays in document order for Tagged PDF.
`inline-flex`, images and tables in column containers and stretched items in
multi-line column containers still fail. See the
[flex contract](css-stylesheets.md#current-source-flex-containers).

### Current-source print-only report sections (bounded display)

Use `display:none` to omit a draft, internal note, or unused ordinary
report block from the generated PDF **without leaving blank space**;
`display:block` preserves the ordinary block layout. Embedded stylesheets,
inline rules, specificity, source order and `!important` participate in the
same CSS cascade.

```html
<style>.internal-only { display: none; }</style>
<section class="internal-only"><p>Draft for internal approval</p></section>
<section><p>Customer-facing report</p></section>
```

Supported targets are every element with a box or inline content of its own:
paragraphs, headings, `pre`, report panels, lists and `li`, inline elements,
`br`, `img`, `svg`, form controls, `hr` and `table`, in lists and table cells as
well as in ordinary flow (text around a removed element joins, a removed `li` is
not numbered). A hidden block and its complete
validated subtree never reach PDF glyph layout, margin/padding geometry,
pagination or painted backgrounds/borders. Invalid HTML/CSS, absent resources
and input budgets are **still checked inside hidden markup**; this is not
a validator bypass. The HTML `hidden` attribute (empty or `hidden`) on the same
elements is the user-agent rule `[hidden]{display:none}`, so it removes the element
unless author CSS sets `display:block`; `until-found`, and `hidden` or `display:none`
on table parts, `html` and `body`, fail explicitly (`HiddenAttributeTests.cs`,
`FlowContentAnywhereTests.cs`). Table parts accept the display
value that names what they already render and change nothing:
`thead{display:table-header-group}`, `tbody`/`tfoot{display:table-row-group}`,
`tr{display:table-row}` and `td,th{display:table-cell}`;
`tfoot{display:table-footer-group}` (a footer repeated on every fragment) and
any other pairing still fail `FPDF1202` (`TablePartDisplayTests.cs`). `display:flex` lays out
[single-line flex rows](#current-source-single-line-flex-rows). CSS-wide display keywords,
inline/grid layout and JavaScript display switches are not supported; `@media`
rules switch display as Chrome evaluates them in print.

See [exact source contract](css-stylesheets.md#current-source-bounded-report-display-suppression),
[40-entry example](../examples/report-display-visibility.html), and
[visible-only PDF oracle](../examples/report-display-visibility-oracle.html).
Source implementation is not a published NuGet binary or customer licence.

## Pages, pagination and document properties

### Paper, margins and running footers from CSS `@page`

The print area on an axis with CSS `@page` margins now uses Chromium's
whole-pixel placement and area sizing. A 20pt top or left CSS margin places
content at 27 CSS pixels (20.25pt). The PDF keeps its requested paper size,
and margins set solely through the writer retain point precision. See the
[page geometry contract](css-stylesheets.md#css-page-paper-margins-and-margin-boxes).

Templates written for Chrome print can keep their `@page` rule, at top level
or inside `@media print`/`all`:

```css
@media print {
  @page {
    size: A4 landscape;
    margin: 20mm 15mm 25mm 30mm;
    @top-left { content: 'Inspection report'; color: #336699; }
    @bottom-center { content: counter(page) ' / ' counter(pages); font-size: 0.8em; }
  }
}
```

`size` takes the page-size keywords (A5, A4, A3, B5, B4, JIS-B5, JIS-B4,
letter, legal, ledger) with or without `portrait`/`landscape`, an orientation
alone, or one or two physical lengths. `margin` and its four longhands set
each side, so margins can differ per side; the body moves, wraps and paginates
inside them. All 16 top, bottom, left, right and corner margin boxes take strings,
`counter(page)`, `counter(pages)` or `none`. `color`, `line-height` and the font properties
(`font`, `font-family`, `font-size`, `font-weight`, `font-style`) work in a margin box and in `@page`
itself, with registered and `@font-face` families and `var()`, and inherit from the html element to the
page to the box as in Chrome. Each box is placed in its margin as Chrome places it; a later
`@page { @bottom-center { content: none } }` removes an earlier footer.

An explicit writer or CLI page size or margin must agree with `@page`, and
margin boxes cannot be combined with `--page-furniture`, `--page-numbers`,
`--header-text`, `--footer-text` or their API equivalents: `FPDF1206`.

A base `@page` rule also accepts `background-color` and `padding` with its
physical and logical longhands/shorthands. `background-color` paints the whole
page sheet behind the root background (including the page margins), and
`inherit` takes the html element's background colour. Nonnegative physical-
length padding is added inside the page margins, shifting content like
Chromium's page box; it cannot be combined with margin boxes or writer page
furniture (`FPDF1201`). Page selectors (`:first`), named pages and other
`@page` at-rules fail `FPDF1204`; remaining unsupported properties `FPDF1201`;
other values `FPDF1202`. Page sizes,
margins and footer placement are within 0.8pt of Chrome printing the same page
([contract, precedence and the measured differences](css-stylesheets.md#css-page-paper-margins-and-margin-boxes),
`CssPageRuleTests.cs`).

### A4/Letter and landscape pages from the CLI (source-only)

The source CLI can also render genuinely different physical paper sizes and
orientations. A4 portrait (595.28 × 841.89 PDF points) remains the default,
so existing commands keep exactly their previous page geometry:

```sh
dotnet run --project src/FactsPDF.Cli -c Release -- examples/quick-start.html wide-report.pdf --page-size a4 --landscape
dotnet run --project src/FactsPDF.Cli -c Release -- examples/quick-start.html us-letter.pdf --page-size letter
```

`--page-size` accepts `a4` or `letter` (case-insensitive); `--landscape`
swaps the physical width and height for either size. It updates the actual
PDF MediaBox, text wrapping, page breaks and page furniture coordinates; it
does **not** scale an already-rendered page or implement CSS `@page`.
The .NET API sets the same geometry with
`WithPage(p => p.Letter().Landscape())` or `p.Size(width, height, unit)`. Source implementation began at `bb34436538b8a02f1ace0878be1f97eb5bbff77d`;
this is not part of the older retained private preview or a public binary.

### Print on custom physical paper (source-only)

Reports that need A5, US Legal, stationery or other defined stock can supply
**both** `--page-width` and `--page-height` in `pt/px/mm/cm/in`.
The CLI passes the actual point dimensions to the existing PDF renderer before
text wrapping, image positioning, pagination and page furniture are computed:

```sh
dotnet run --project src/FactsPDF.Cli -- examples/first-document.html a5-report.pdf --page-width 148mm --page-height 210mm --margin 12mm
```

Each physical dimension must be finite, 72–14400pt (1–200 inches) and fit the
uniform selected margin. Supply the pair together, without `--page-size` or
`--landscape`; to rotate custom paper, swap the two dimensions explicitly.
Missing, conflicting, repeated or out-of-range arguments exit 2, without
overwriting an existing customer PDF. Existing A4 portrait defaults, Letter,
landscape and `--margin` behaviour are unchanged. This is not CSS `@page`,
printer bleed or paper auto-detection. See `CliCustomPaperTests.cs` and the
Linux/Windows Native AOT Poppler/qpdf checks in
`scripts/verify_native_feature_paths.py`. Introduced in source
`271d05350f363857cf2a6d44f1ea40e876f8573c`; not in the previously
retained private preview or any public binary.

### Choose a physical report margin in the CLI (source-only)

The CLI accepts `--margin 15mm` (or `0`, `pt`, `px`, `cm`, `in`) alongside
`--page-size a4|letter` and `--landscape`. It sets **all four physical page
margins** before actual PDF text wrapping, pagination, images and page
furniture are laid out. The default remains 36pt on every side, preserving
the existing PDF bytes when no new flag is provided. For example:

```sh
dotnet run --project src/FactsPDF.Cli -- examples/first-document.html report.pdf --page-size a4 --margin 15mm
```

Lengths are invariant-culture, nonnegative and strictly less than half the
shorter selected page dimension. Unsupported, repeated or impossible
arguments fail with exit code 2; file output uses the existing atomic
replacement guard. This is not CSS `@page`, different margins per side,
printer bleed, an automatic paper fit or a released CLI. See
`CliPageMarginTests.cs` and the real Linux/Windows Native AOT
`verify_native_feature_paths.py` Poppler/qpdf geometry and text gates.

### Tagged PDF and PDF/UA-1

Every PDF is a Tagged PDF by default (`WithTaggedPdf(false)` and CLI `--untagged` write the untagged PDF of earlier
releases, byte for byte). The HTML elements become a structure tree (`Document`, `Div`, `Sect`, `Art`, `Aside`,
`BlockQuote`, `P`, `H1`–`H6`, `L`/`LI`/`Lbl`/`LBody`, `Table`/`THead`/`TBody`/`TFoot`/`TR`/`TH`/`TD` with `Scope` and
`ColSpan`, `Caption`, `Link` with an object reference to its annotation, `Quote`, `Code`, `Strong`/`Em` through the
`RoleMap`, and `Figure` with `Alt`), every text run, list marker and image is marked content of its element, backgrounds,
borders, text decorations, decorative images (`alt=""`) and page furniture are artifacts, and the document language
(`<html lang>`) and title (`--title`, else the `<title>` element) are written with `DisplayDocTitle` and XMP. A document
with a document language and title, every font embedded, alt text on every figure and well-nested headings identifies
itself as PDF/UA-1 (`PdfWriteResult.PdfUa`) and passes veraPDF's PDF/UA-1 profile. The mapping, the claim rules and the
differences from Chrome are in the [Tagged PDF contract](tagged-pdf.md); `scripts/verify_tagged_pdf.py` and the
`FactsPDF tagged PDF evidence` workflow run veraPDF over the examples. Tagging adds the structure objects to the output
(about 135 bytes per paragraph) and no allocation beyond them: structure and marked-content tables are pooled arrays.

### Optional searchable PDF document properties (source-only)

For invoices and inspection reports, set real PDF document information using
`--title`, `--author`, `--subject` and `--keywords`, or the matching
`WithMetadata(m => …)` writer settings. This is **PDF Info metadata**, not text
printed on the page or a CSS feature (only the `<title>` default below comes from the HTML):
printed on the page or a CSS feature. A [tagged PDF](tagged-pdf.md) (the default) takes
its title from the `title` element when `--title` is not given; the other fields are
never extracted from HTML:

```sh
dotnet run --project src/FactsPDF.Cli -- examples/first-document.html report.pdf --title "Facilities inspection — 澳新" --author "Koala Facts" --subject "Quarterly status" --keywords "inspection, report"
```

Each optional field is 1–1024 UTF-16 units, nonblank, single-line and
well-formed Unicode. The PDF stores each field with a UTF-16BE BOM,
including Chinese and supplementary characters. Without any fields, the
legacy PDF is byte-identical; no timestamps or machine identity are added.
Missing, repeated or malformed CLI fields fail with exit code 2 and
preserve an existing file. **PDF recipients can view these properties:
never put confidential data or credentials in them.**

Source NUnit verifies exact API/CLI PDF bytes, the two serialization
paths, PNG, text pages, bounded errors and recovery; Linux/Windows Native
AOT checks additionally use Poppler `pdfinfo`, qpdf and original body
geometry. Without a `Title` field the page's `<title>` is the PDF Title (see the `<title>` note above). Not XMP, PDF/UA tagging, an updated
private candidate, a public release or customer rights.

### Print-ready report section page boundaries (source-only)

Use `break-before:page` and `break-after:page` on normal
`div/section/article/blockquote` report panels outside tables/lists.
Legacy print templates may use `page-break-before:always` and
`page-break-after:always` (also `auto`) as equivalent aliases on the same
scoped panels and explicit paragraphs/headings. Real PDF pages and painted
panel fragments move together, including nesting, first-page handling,
`!important` and explicit CSS-wide reset/inheritance.

The [three-page facilities report](../examples/report-section-page-breaks.html)
and [independently authored modern-break control](../examples/report-section-page-breaks-oracle.html)
are checked as actual Native AOT PDFs, not accepted syntax alone.
`break-after:avoid` remains **heading-only**, not a section keep-together;
left/right, RTL, tables/lists and general CSS Paged Media are unsupported.
`break-inside:avoid` is documented separately and does not change these
forced-boundary semantics. Source:
`67566764419232585632d8ea6f2106aeeeff2f70`.
[Precise CSS scope](css-stylesheets.md#current-source-print-section-page-boundaries).

### Keep a block together with break-inside:avoid

`break-inside:avoid` (or legacy `page-break-inside:avoid`) on a panel,
paragraph, heading, list, list item or table keeps the box on one page like
Chrome: when it is not the first thing on its page and does not fit the rest
of it, the whole box moves to the next page (its top margin is truncated at
that break); a box that fits stays and the page is byte-identical to the page
without the declaration. The box may hold any block content: a heading and a
table, a paragraph and a list, nested panels, images, flex and grid rows. A box
taller than a page still moves to the next page when it does not start one and
then breaks normally, with orphans and widows and repeated table headers; a box
that already starts a page never moves, and a forced `break-before` or
`break-after` inside is honoured where it falls. Nested boxes decide for
themselves. `tr` and `thead` accept it too, as in
`.report-table tr{break-inside:avoid}`: rows that fit a fresh page fragment
with the repeated header already move whole and the header never splits, so the
page is byte-identical to the page without it. A kept row that must split
(taller than a fresh fragment, or a first row split only for the table's top
decoration) starts on a fresh page, or moves the table there, and then
continues at line boundaries, on the same pages as Chrome prints it; a kept
last row split only for the table's bottom padding/border fails `FPDF1302`
(Chrome paints that decoration past the page bottom).

Still failing explicitly: a flex or grid container with the declaration,
inline elements, `tbody`, `tfoot`, `td`, `th` and anything inside a table
cell (`FPDF1201`), values such as `avoid-page` (`FPDF1202`). A
`break-after:avoid` heading directly before a kept box does not move with it
(put the heading inside the box). `TableRowBreakInsideTests.cs`,
`BreakInsideAvoidTests.cs` (Chrome's printed page splits),
[exact CSS contract](css-stylesheets.md#break-inside-avoid),
[printable card](../examples/report-keep-together.html) and
[independently authored forced-page control](../examples/report-keep-together-oracle.html).

### Orphans and widows

`p, h2, h3 { orphans: 3; widows: 3; }` keeps at least three lines of a
paragraph at the bottom of a page and three at the top of the next, placed as
Chrome places them: a paragraph that cannot leave its orphans moves whole to
the next page (with its panel's leading decoration, or with its
`break-after:avoid` heading), the break otherwise moves earlier for the
widows, and orphans win when a paragraph is too short for both. Any block
accepts the inherited positive integer; lists move a too-short item with its
marker, and cell paragraphs of table rows that split across pages keep theirs
too (a cell paragraph that cannot keep its orphans moves within its cell or
breaks before the row). Without a declaration every paragraph uses CSS's
initial `orphans:2;widows:2`, so a page that used to end with a paragraph's
first line, or start with its last line, now breaks as Chrome prints it;
`orphans:1;widows:1` restores the old breaks. Non-positive or non-integer
values fail `FPDF1202`
([exact contract](css-stylesheets.md#orphans-and-widows), `OrphansWidowsTests.cs`).

## .NET SDK

### Fluent, immutable writer (source-only)

Configure a writer once and reuse it for every document:

```csharp
var pdf = Pdf.Write()
    .WithFonts(f => f.Regular(PdfFont.FromFile("Latin.ttf"), PdfFont.FromFile("Chinese.ttf")).Subset())
    .WithImage("logo", PdfImage.FromFile("logo.png"))
    .WithPage(p => p.A4().Margin(15, PdfUnit.Millimetre))
    .WithPageFurniture(f => f.FooterRight("Page {page} of {pages}"));

byte[] bytes = pdf.ToBytes(html);
await pdf.ToStreamAsync(html, response.Body);
pdf.ToFile(html, "report.pdf");
```

Each `With` method returns a new writer, so one configured writer is safe to
share across threads and requests. Invalid arguments fail immediately with an
`ArgumentException` naming the parameter. Every output renders the complete PDF
in memory before writing, so unsupported input writes nothing; `ToFile` and
`ToFileAsync` also replace the destination only once the new file is complete.
`ToStreamAsync` works with streams that reject synchronous writes, such as an
ASP.NET Core response body, and `ToBufferWriter` writes into an
`IBufferWriter<byte>` such as a `PipeWriter`. Fonts and images load with
`FromFile`, `FromBytes` or `FromStream`; only the files you name are read.
See the [API guide](development.md#library-api). Source implemented at
`b81fdb12c6207a0f815227491876ac8ce2a40407`; it replaces the earlier
`PdfConverter.Convert`/`PdfOptions` entry point and is not part of the older
retained private preview.

### .NET 8, 9, 10 and 11 apps (source-only)

The library targets `net8.0`, `net9.0`, `net10.0` and `net11.0`, so apps on each
version get a matching build; the test suite runs on all four and the CLI stays on `net10.0`. The same source compiles on
every target: on `net8.0` two span helpers stand in for members that arrived in
.NET 9, with identical results (`SpanCompatibilityTests`). Output is
byte-identical for the same input, options and .NET runtime version; different
.NET versions may produce different bytes (for example in compressed streams:
fonts, images, page content, because each ships its own zlib) with the same
rendered content, so byte parity and hash pins are authoritative on `net10.0`
only. See
[Run from source](development.md#run-from-source).

## Diagnostics

### Line and column for CLI errors (source-only)

When a rejected template's diagnostic carries a source offset, the CLI prints
the position after the `FPDF` line, so authors can go straight to the cause:

```text
FPDF1202: Report display supports only block and none.
Location: line 3, column 19.
```

The offset usually points at the offending CSS value or element. Lines end at
LF (Unix), CRLF (Windows) or a lone CR (classic Mac), each counted once, and
columns count characters, so CJK text and emoji count as one column each. No
input text is echoed. Diagnostics without an offset (font or image loading,
resource limits other than the page limit) are unchanged; `FPDF1303` points at
the paragraph, list item, heading, panel, image or table that needed the page
past `MaxPages`, and the existing resource `Hint:` line still
follows. The library exposes the same value as `FactsPdfException.SourceOffset`.
Source implemented at `306012538553815967d0e364ef95842648c446bb`; it is not part
of the older retained private preview or a public binary.

### Page breaks and page selectors (wave C15)

`left`, `right`, `recto` and `verso` break like `page` (Chrome 158 prints no blank page), `avoid-page` is `avoid`, and
the column values break nothing outside multi-column. `break-before:avoid` and `break-after:avoid` work between any
blocks outside tables: when the page would break at the boundary, the unit before it moves to the next page, as Chrome
takes the last earlier break. Lists, list items and table rows take forced breaks (the next page repeats the header);
a cell's forced break is its row's and `break-inside:avoid` on a cell keeps its row; flex and grid containers take
`break-inside:avoid`. `@page :first`, `:left` and `:right` choose the margin boxes of a page; `:blank` never matches.
Unpainted blocks wider than the page now shrink it like painted ones. Details:
[Break values, lists, rows and avoid](css-stylesheets.md#break-values-lists-rows-and-avoid) and
[CSS @page](css-stylesheets.md#css-page-paper-margins-and-margin-boxes).

### Overflow, clipping and Chrome's line breaking (source implementation)

Lines now break at the Unicode line breaking opportunities Chrome uses (UAX #14 with Chrome's tailoring: hyphen before a
digit, slashes, `?`, CJK kinsoku, `keep-all`, `break-all`, `line-break`), `white-space` takes every value including
`break-spaces` and applies to `span`, tabs follow `tab-size` (advancing past any stop
within half a space width as in Blink, and accepting math functions), and text, boxes and images wider than their box overflow it
instead of failing `FPDF1302`; content wider than the page prints scaled down (at most 1.5 times) as in Chrome.
`overflow:hidden|clip` clips to the padding box with a PDF clip path, `text-overflow:ellipsis` ends overflowing nowrap lines,
and `visibility:hidden|collapse` keeps the layout and paints nothing. Table cells clip too, on every page they span, and a
list marker stays outside the clipped box it hangs on. `overflow:scroll` and an overflowing `auto` outside cells fail
`FPDF1201` because Chrome prints scrollbars. Details: [Overflow, clipping and line breaking](css-stylesheets.md#overflow-clipping-and-line-breaking).

## Arabic and Hebrew words in left-to-right text

Arabic (with the Persian and Urdu letters of U+0620 to U+06FF, and the presentation form characters) and Hebrew words
print inside left-to-right paragraphs as Chrome prints them. Before, any such letter failed `FPDF1305`. The code is in
`src/FactsPDF/Text/Bidi.cs`, `src/FactsPDF/TextShaping.cs` and `TextLines.VisualOrder`.

- **Order:** the Unicode Bidirectional Algorithm (UAX #9) for a left-to-right paragraph, over the whole paragraph and
  then line by line: right-to-left words swap places, numbers inside them keep reading left to right, and brackets
  follow the text they hold and turn around in right-to-left text. A `br` starts the ordering again.
- **Joining:** Arabic letters take their `isol`, `init`, `medi` and `fina` forms and the font's ligatures (lam-alef), in
  HarfBuzz's stages. Colours, links and underlines may change between words. U+200C parts letters.
- **PDF output:** a right-to-left run is written from its last glyph, as Chrome writes it; each glyph's ToUnicode entry
  is the letters it shows, a ligature's in reading order.
- **Refusals (`FPDF1305`):** vowel marks and other
  combining marks, and a letter the font itself classes as a mark (U+0674 in Arial, Times New Roman and Tahoma); U+200D beside an Arabic letter; a style, font or box edge that changes inside a joined word; an inline box
  whose text the ordering takes apart, and an inline image or inline-block between right-to-left words; `letter-spacing`, `text-emphasis`,
  `text-overflow:ellipsis` and soft hyphens on such text; a line break inside a joined word; mirrored characters other than ( ) [ ] { } < > « » ‹ › ≤ ≥;
  a font without the joining features or layout tables; and what the font asks for beyond
  [the shaping below](#kerning-and-default-ligatures).

Evidence: `RightToLeftTextTests.cs`; every letter alone, first, in the middle and last in its word, numbers, dates,
brackets, wrapped and justified lines compared with Chrome 159 in DejaVu Sans, Arial, Times New Roman and Tahoma. Segoe UI
positions some letters with a lookup FactsPDF does not implement, so text with them fails.

## The align attribute and the center element

`center`, and `align` on `div`, `p`, `td`, `th`, `tr` and row groups, place the blocks and tables inside them as well as
the text, as Chrome does with `text-align:-webkit-left`, `-webkit-center` and `-webkit-right` (which CSS may now name
too). Before, only the text moved and a table inside `center` stayed at the left. The value inherits until a `text-align`
replaces it; an auto margin or `justify-self` on the inner block wins; a `table` element starts afresh, so its cells are
not centred by the element around the table. `align="middle"` is `center`. On headings `align` moves text only.

`hr align` places a rule narrower than its container, and `table align="center"` centres the table by auto margins.
`align="left"` and `align="right"` on a table make it a float and still fail `FPDF1103`.

Evidence: `LegacyAlignTests.cs`; 16 authored cases rasterised beside Chrome 159.

## Absolutely positioned boxes

`position:absolute` and `position:fixed` place blocks, lists and tables in the padding box of the nearest positioned or
transformed ancestor, or in the page area, as Chrome does. Before, both failed. The box is measured and laid out as a
fragment in `src/FactsPDF/AbsoluteLayout.cs` once its containing block is closed, and painted after the page's flow in
`z-index` order. What cannot be painted in Chrome's order or place fails; the
[contract](css-stylesheets.md#absolute-and-fixed-positioning) lists those cases.

Flex and grid items, floats and absolutely positioned boxes are laid out on their own, so a box whose containing block
is in one of them is held with that block's rectangle and clips (`Holds`) and laid out once the part lands on the page.
Badges on cards, stamps in header rows and timeline dots print this way.

Evidence: `AbsolutePositionTests.cs`; 85 authored cases rasterised beside Chrome 159.

## Right-to-left paragraphs, blocks and tables

`dir="rtl"` on `html`, `body`, blocks and tables, and `direction:rtl` in CSS, lay content out from the right as Chrome
does. Before, both failed. The code is in `src/FactsPDF/Text/TextDirection.cs`, `Text/Bidi.cs`, `BlockLayout.cs`,
`TextLines.LineStart` and `TableMarkup.Mirror`.

- **Text:** the paragraph level is right-to-left (UAX #9), so a full stop ends at the left and words, numbers and
  brackets follow Chrome's order. `text-align:start` (the initial value) is the right, `end` the left, and `text-indent`
  and the last justified line start at the right. `dir` is a presentational hint below every author declaration.
- **Blocks and images** stand at the right of a right-to-left block, whose left margin gives way.
- **Inline boxes** (padding, borders, margins, a background, `vertical-align` or a font size of their own) surround their
  text where the ordering puts it and keep their left and right sides. One that wraps is open at the left of its first
  line and at the right of the next. In left-to-right paragraphs they may hold right-to-left words the same way.
- **Flex rows** place their first item at the right, and `row-reverse` at the left. `start` and `end` of
  `justify-content` follow the direction; `left` and `right` are sides of the page.
- **Floats** keep the side they name, and the text inside starts at the right. The limits of floats in
  left-to-right content apply.
- **`::before` and `::after`** boxes with `display:block`, such as a clearfix, stand like any other block.
- **Tables** put their first column at the right, with spans, separate and collapsed borders, captions and column
  widths; the table's own direction orders its columns, the one around it places it. The cells of a row
  are written in source order, as Chrome writes them, so copied text and the tag tree read as the source does.
- **Page area:** with a right-to-left `html`, Chrome rounds the right page margin to whole pixels and lets the area
  grow to the left, up to 1.3px from where a left-to-right page starts.
- **`:dir()`** matches by the nearest `dir` attribute.
- **Refusals (`FPDF1201`, `FPDF1305`) in right-to-left content:** column flex containers, grid and multi-column containers, lists,
  form controls, `details`, `fieldset`, inline SVG, inline-blocks, horizontal offsets of positioned boxes, inline-start
  and inline-end sides, `justify-self`, preserved white space, `text-overflow:ellipsis`, an inline box whose text the
  ordering takes apart (it holds one part of a phrase in the other direction), a direction on inline text (`bdi`, `bdo`), and an image or table wider than its block. A line wider than its block starts at the
  right and overflows to the left, whatever its alignment. With a right-to-left
  `html` also content wider than the page and `@page` margin boxes; with the direction on `body` those work.
  `dir="auto"` still fails `FPDF1103`.

Evidence: `RightToLeftLayoutTests.cs`; about 130 authored cases rasterised beside Chrome 159 in Arial.

## Kerning and default ligatures

Chrome shapes print text with HarfBuzz, which kerns by default (`font-kerning:auto`) and applies the font's default
ligatures. FactsPDF now does the same for every supplied font that has GPOS, GSUB or a legacy `kern` table
(`src/FactsPDF/Fonts/OpenTypeLayout.cs`, `src/FactsPDF/TextShaping.cs`); before, every width differed from Chrome by
about 2 % on DejaVu Sans ("Facilities" at 12pt: 51.43pt in Chrome, 52.53pt before) without an error.

- **What is applied:** the script's default language system (the script's own tag, else `DFLT`, `dflt`, `latn`, as
  HarfBuzz picks it); single, alternate (the first one), ligature and contextual or chaining contextual substitutions under `ccmp`, `locl`,
  `rlig`, `rclt`, `ltra`, `ltrm`, `liga`, `clig` and `calt`, and under `smcp`, `c2sc`, `pcap` and `c2pc` for `font-variant-caps`; pair positioning (formats 1 and 2) under `kern`; the legacy
  `kern` table (format 0) when GPOS has no `kern` feature for the script (Latin in Tahoma and Segoe UI Italic). Lookups run in lookup order, substitutions before
  positioning; a pair's kerning goes on the first glyph's advance.
- **Where text shapes together:** across element boundaries while the font (face and synthetic style), size, letter-
  and word-spacing and features stay the same (`A<span style="color:red">V</span>` kerns), stepping over soft hyphens,
  `wbr`, zero-width spaces, joiners and inline box edges without width. An inline box edge with padding, border or
  margin, a different size or face, a tab, a line break, an inline image or another script (Latin, Greek, Cyrillic,
  Han, kana, Hangul ...; digits and punctuation take the script around them) ends it. U+200C stops a ligature but not
  kerning.
- **CSS:** `font-kerning:auto` and `normal` kern, `none` does not (the `font` shorthand resets it to `auto`); a
  non-zero `letter-spacing` and `text-rendering:optimizeSpeed` turn `liga`, `clig` and `calt` off and keep kerning, as
  Blink does. `font-variant-ligatures` still accepts only `normal`.
- **Line breaking:** lines are measured with the kerning; the line's end is then shaped without the pair the break
  splits, and when that line overflows the break moves back one opportunity, unless the line began inside a kerned
  pair and has no safe break before its end (Chrome's ShapingLineBreaker keeps it then). A break inside a ligature
  (`word-break:break-all`) splits it. Min- and max-content widths, justification (extra space between the kerned
  words), list markers, form-control text, soft-hyphen hyphens and `text-overflow` ellipses follow the same rules.
- **PDF output:** kerning is written as `TJ` adjustments (thousandths of the font size, opposite sign); a ligature is
  shown with its own code whose ToUnicode entry is the letters it joins, so copied text reads "office". Subset fonts
  keep the ligature glyphs; GSUB, GPOS and kern tables are never embedded (a viewer does not shape). Fonts without
  layout tables, and Courier, produce the same bytes as before.
- **Refusals (never approximated):** a ligature or kerning that Chrome forms across an element boundary that paints
  differently (`of<span style="color:red">f</span>ice`, where Chrome draws the joined glyph in the first colour) fails
  `FPDF1305`: insert `&zwnj;` or give both sides the same style. Multiple, alternate and reverse chaining
  substitutions, single, cursive and contextual positioning, glyph placements and nested contextual lookups fail
  `FPDF1305` where they would act; an Apple or format 2 `kern` table fails `FPDF1502`.
- **Known differences:** as a web font, Segoe UI Bold Italic is not kerned in Chrome, whose font check drops its `kern`
  table; FactsPDF kerns it as Chrome kerns the installed font. Language systems other than the default are not applied (Chrome applies one that matches
  the element's `lang`); device tables are ignored (Chrome prints unhinted); Chrome snaps the end of each inline
  fragment to 1/64 px, FactsPDF does not (under 0.012pt).

Evidence: the Chrome 158 reference pack for wave C5 (DejaVu Sans), pinned by
[`KerningTests`](../tests/FactsPDF.Tests/KerningTests.cs) with a synthetic font that copies DejaVu Sans's advances and
pairs; parity kind `text-kerning`.

### Inline-block and blocks inside inline elements

`display:inline-block`, `inline-flex` and `inline-grid` on inline elements, custom elements and report
panels make atomic inline boxes: the content is laid out as one block formatting context at a
shrink-to-fit width and the box sits in its line like an image, on its last line box's baseline (an
inline-flex or inline-grid box on its first), with `vertical-align`, vertical margins, padding, borders
and backgrounds. A block inside an inline element splits it as CSS 2.1 section 9.2.1.1 describes: the
part before the block keeps the left edge, the part after it the right edge, an empty part makes a
line only when its edge takes room, and the block inherits the inline's text style, link and
decorations; `display:block`, `flex` and `grid` on inline elements (`span`, `a`, ...) make them blocks
the same way. Measured against Chrome 158 (wave C6 reference pack) and pinned by `InlineBlockTests`
and `BlockInInlineTests`. Still failing: clipping (`overflow`) and effects inside an inline-block, a
block inside a paragraph, heading or `pre`, inside a flex item that is an inline element, or inside a
relatively positioned inline element. Details: [inline-block](css-stylesheets.md#inline-block-inline-flex-and-inline-grid),
[blocks inside inline elements](css-stylesheets.md#blocks-inside-inline-elements).

## Prefixed flexbox declarations and stray attributes

Style sheets run through a prefixer (Bootstrap 4's utilities) write `display: -webkit-box; display: -ms-flexbox; display: flex` and pair each flex property with a `-webkit-box-*` one. `-webkit-flex` and `-webkit-inline-flex` are read as `flex` and `inline-flex`. `display: -webkit-box` (the 2009 box model, which is not laid out) is skipped when a later `display` declaration of the same block, not less important, replaces it, and fails `FPDF1202` otherwise. The `-webkit-box-align`, `-direction`, `-flex`, `-flex-group`, `-lines`, `-ordinal-group`, `-orient` and `-pack` properties only place the children of such a box and are skipped. The `-ms-` and `-moz-` spellings are unknown to Chrome and are treated as any invalid declaration is.

A `size` attribute means something on `input`, `select`, `hr` and `font` only; on any other element it is kept for attribute selectors and changes nothing (`<div class="page" size="A4">`).

## Resets written for every element

A reset on `*` that changes nothing no longer fails a document: Tailwind's `*{border-width:0;border-style:solid}`, custom properties that reach the content of an inline SVG, `min-width:0`, `text-decoration:none`, `text-indent:0`, `break-inside:auto` and similar are accepted on every element. A box with `overflow:hidden` or `auto` keeps its children's margins inside, as Chrome does, so its background covers them. Details: [resets for every element](css-stylesheets.md#resets-for-every-element).
