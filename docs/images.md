# Explicit image resources

`PdfImage.FromFile`, `FromBytes` and `FromStream` recognize the supplied bytes. It supports bounded baseline
and progressive JPEG, static non-interlaced PNG, including PNG transparency, and
the first frame of a [GIF](#gif-files). The same API,
CLI resource binding and shared layout apply to every format. The engine never
interprets `src` as a file path or URL; a `data:image/png`, `data:image/jpeg` or `data:image/gif`
base64 URL is decoded inline ([data URLs](#data-urls)).

```csharp
using FactsPDF;
var chart = PdfImage.FromFile("chart.jpg");
Pdf.Write()
    .WithImage("chart", chart)
    .ToFile("<p>Before</p><img src='chart' style='width:200pt'><p>After</p>", "chart-report.pdf");
```

`FromBytes` owns an immutable copy; `FromStream` reads at most `MaxBytes+1`, supports short/nonseekable reads and leaves the input open. Resources expose `PixelWidth`, `PixelHeight` and `ByteLength`. `WithImage` binds ordinal, case-sensitive names: 1–128 ASCII characters, first alphanumeric, followed by alphanumeric, dot, underscore or hyphen. Every binding, including aliases and unused entries, counts toward limits. The same `PdfImage` instance is embedded once when used repeatedly; unused images are not written.

```sh
dotnet run --project src/FactsPDF.Cli -c Release -- input.html output.pdf --image chart=chart.jpg
```

Repeat `--image name=path` for up to 16 resources; `--max-image-resources` and `--max-total-image-bytes` raise the conversion limits, and the CLI accepts at most 128 images. The first `=` separates the name; quote arguments with spaces. Relative paths use the process working directory. Extensions are not format evidence. Each file is read through the bounded loader; no network download is provided. Output paths cannot equal the supplied HTML, font or image path. Existing CLI temporary-file, stdout and exit-code rules still apply, including the documented trusted-directory limitation for filesystem aliases.

## Data URLs

`<img src="data:image/png;base64,...">`, `<img src="data:image/jpeg;base64,...">`
and `<img src="data:image/gif;base64,...">` render exactly like the same bytes bound with `WithImage`. The media type is
matched case-insensitively and must be `image/png`, `image/jpeg` or `image/gif` with the
`;base64` marker and no other parameter; ASCII white space inside the base64 is
skipped. Each distinct URL is decoded once per conversion through the same
bounded loader (format detected from the bytes, as for bound images) and
embedded once however often it is used; it counts against `MaxImageResources`
and `MaxTotalImageBytes` together with the bound images (`FPDF1603`). Other
media types, parameters, percent-encoded bodies (including percent escapes in
base64), unpadded or invalid base64 fail `FPDF1103`; bytes the loader does not
support fail with the loader's code. URL sources are not supported. NUnit:
`LinkTargetAndDataImageTests.cs`.

## srcset, picture and image maps

The image an `img` draws is chosen as Chrome chooses it (HTML "select an image
source"): inside a `picture`, the first `source` before the `img` whose
`srcset` has a candidate; otherwise the `img`'s own `srcset`, which wins over
`src`; otherwise `src`. A candidate is a resource name or a data URL, bound as
for `src`. FactsPDF decides only what needs no device pixel ratio or viewport:

| Case | Behaviour |
| --- | --- |
| `srcset` with one candidate, no descriptor or `1x` | Drawn exactly like that `src`; `sizes` is accepted and changes nothing, as for density candidates in Chrome |
| `source` without `srcset` (or with only white space), `source src` | Skipped, as Chrome skips it |
| `source type` | `image/png`, `image/jpeg` (and `image/jpg`, `image/pjpeg`, `image/x-png`) and `image/gif`, case-insensitive, select the source; any other type would be the one Chrome selects (WebP, AVIF ...) or need Chrome's MIME list, and fails `FPDF1103` |
| Several candidates, `2x`, `100w`, a trailing comma | `FPDF1103`: Chrome picks by the device pixel ratio and the viewport |
| `source media`, `width` or `height` on the selected source | `FPDF1103`: Chrome evaluates `media` for the screen it loaded the page on and again for print, and a selected source's dimensions replace the `img`'s |
| `img usemap` | Accepted and ignored: Chrome paints the image unchanged and writes no link annotation for the map's areas |

NUnit: `PictureSourceTests.cs`.

## Inline SVG

An inline `svg` element (a company logo in a report header, an icon in a table
cell) is drawn as PDF vector paths, not as a raster image: it stays sharp at any
zoom and adds no image object. No resource binding is needed.

```html
<header>
  <svg width="108" height="36" viewBox="0 0 485 164" fill="none" xmlns="http://www.w3.org/2000/svg">
    <g clip-path="url(#clip0_1)">
      <path d="M12.3 45.6C40 10 80 10 120 45.6L120 140H12.3Z" fill="#2c323c"/>
      <path d="M160 20h120v124h-120z M190 50v64h60V50z" fill-rule="evenodd" fill="var(--brand-red)"/>
    </g>
  </svg>
</header>
```

**Placement and size.** The svg is a replaced box placed like `img` (see
[Inline images in line boxes](#inline-images-in-line-boxes)): by default an
atomic inline on its paragraph's line, with `display:block` a block box. Its `width` and `height`
attributes (numbers, `px` or another absolute CSS unit: `pt`, `pc`, `in`, `cm`, `mm`, `q`; `width` may be a percentage) are presentational
hints: they set the CSS width and height unless author CSS does, so
`style="width:162pt"` replaces the width and keeps the attribute height, and
`max-width` shrinks only the width, as in Chrome. With a `viewBox`, a missing
dimension follows the viewBox ratio, and with neither attribute the svg fills
its containing block's width. Without a `viewBox`, a missing dimension takes
the replaced-element default of 300 by 150 px. One user unit is one CSS px
(0.75pt) without a viewBox; with one, `preserveAspectRatio` (default
`xMidYMid meet`; every alignment, `meet`, `slice` and `none`) maps it into the
content box, and the content box clips the drawing, as a browser clips an
outer svg's overflow.

**Content.** `g`, `defs` (not rendered), `clipPath`, `path`, `rect` (with
`rx`/`ry`), `circle`, `ellipse`, `line`, `polyline`, `polygon`, and `title`
and `desc` (never rendered). Path data takes the whole SVG grammar: every
command in absolute and relative form (`M L H V C S Q T A Z`), implicit
repeats, commas, signs, fractions and exponents (`.5e1`) and compact arc
flags. Quadratic curves become cubic Béziers exactly; each elliptical arc
becomes at most four cubic Béziers after the out-of-range radius corrections
of the SVG specification. `transform` lists (`matrix`, `translate`, `scale`,
`rotate` with or without a centre, `skewX`, `skewY`) compose through groups.

**Paint.** The presentation attributes `fill`, `fill-rule`, `stroke`,
`stroke-width`, `stroke-linecap`, `stroke-linejoin`, `stroke-miterlimit`,
`color`, `visibility` and `clip-rule` inherit as in SVG (`display="none"` hides
a subtree). Paint values are `none`, `transparent`, `currentColor` (the
element's colour: the svg's computed CSS `color` or a `color` attribute) and
any CSS colour the `color` property accepts (names in any case, `#rgb`,
`rgb()`, `hsl()`), including `var(--name)` and `var(--name, fallback)`
substituted from the svg element's computed custom properties, as Chrome does
for presentation attributes. A shape is filled then stroked (`f`, `f*`, `S`,
`B`, `B*`), with the SVG default miter limit 4.

**Transparency.** Translucent colours (`rgba()`, `hsla()`, `#rgba`,
`#rrggbbaa`), `fill-opacity` and `stroke-opacity` (inherited; a number or a
percentage, clamped to 0–1) paint with PDF constant alpha like the rest of
FactsPDF: the paint's alpha is the colour's alpha times its opacity, rounded to
one byte, and selects the page's `/A`*nn* ExtGState inside the shape's `q`/`Q`.
A fill and a stroke whose alpha bytes differ are painted as two paths (`f`, then
`S`), so each gets its own state. `opacity` (on a shape, a `g` or the svg
element) is group opacity: the subtree is composited, then faded. FactsPDF
paints no transparency group; it multiplies the opacity into each paint's
alpha, which is exactly the group result only when no two of the group's paints
overlap. So `opacity` below 1 is accepted when every shape under it either
fills or strokes (not both: a stroke overlaps its own fill) and their bounding
boxes (control points, widened by the stroke's reach: half its width times the
miter limit or a square cap's diagonal) are pairwise disjoint, for at most 256
shapes; anything else fails `FPDF1103`. Alpha that rounds to 0 paints nothing.

**Clipping.** `clip-path="url(#id)"` names the first element in the document
with that id, wherever it is (later in the page, or in another svg). When that
element is a `clipPath`, its shape clips in the referencing element's user
space (`clip-rule` applies; an empty `clipPath` hides the element). When no
element has the id, or it is not a `clipPath`, nothing is clipped: the logo
above renders whole, as it does in Chrome.

**What fails.** Every other element (`text`, `use`, `image`, gradients,
patterns, `mask`, `marker`, `symbol`, a nested `svg`, a `style`
inside an svg) fails `FPDF1102`. `FPDF1103`: `opacity` over overlapping
paints or over a shape that both fills and strokes (see Transparency),
malformed opacity values, `stroke-dasharray`, `url()` paint, percentage or relative-unit (`em`, `ex`, viewport) lengths inside the svg,
a percentage height, a `clipPath` with more than one shape or
`objectBoundingBox` units, `transform` or `clip-path` on the svg element
itself, unknown attributes, and malformed path data (a browser renders the
valid prefix; FactsPDF fails rather than drop part of a logo). CSS that would change svg content fails
`FPDF1201`: `color` on content where `currentColor` paints, `display`,
`width`/`height` on a `rect`, `var()` in a paint on or inside content that declares custom properties, and
SVG-only properties such as `fill` in a stylesheet. Declarations that cannot
change svg content (universal margin, padding, box-sizing or font resets) are
ignored there. An svg with `display:block` inside a paragraph, inline element
or list fails `FPDF1101`.

**Bounds.** Every number is within ±1,000,000 user units (`FPDF1103`). Each path
segment, painted shape and applied clip segment is one display command: the
document's svgs fail `FPDF1401` once they exceed `MaxDisplayCommands`, before
layout. svg content counts toward `MaxElements` (`FPDF1002`) and its nesting
toward `MaxDepth` (`FPDF1003`).

**Evidence.** `InlineSvgTests.cs` covers the path grammar, the emitted PDF
operators, sizing and every failure code. Chrome 158 printed
[`examples/css-visual/svg-inline.html`](../examples/css-visual/svg-inline.html)
(the logo above with a missing clip id, every path command, every basic shape,
transforms, a clipPath, `currentColor`, `var()` and `preserveAspectRatio`);
both PDFs rasterised by MuPDF at 120 DPI and compared with
`scripts/css_visual_metrics.py` (`compare`, after `align_raster_canvases`), the
FactsPDF page and the Chrome page have the same ink bounds and differ in 40 of
187,748 ink pixels (0.02%, anti-aliasing at curve edges; maximum channel
difference 60/255).

## SVG files

An SVG file is supplied like any other image: `--image logo=logo.svg`,
`WithImage("logo", PdfImage.FromBytes(bytes))`, or a `data:image/svg+xml` URL
(base64 or percent-encoded UTF-8). It is recognised from its bytes and drawn as
vectors in the page, with what [inline SVG](#inline-svg) supports.

**Size.** Absolute `width` and `height` attributes are the natural size, and one
of them with a `viewBox` gives the other. With only a `viewBox` the image fills
its containing block's width, as Chrome does; inside a table cell it then needs
a CSS width or height (`FPDF1103`), because Chrome shrinks it to nothing in a
content-sized cell. With neither, missing sides are 300 by 150 px. A file with a
size and no `viewBox` stretches to the box CSS gives it. `object-fit` and
`object-position` work as for raster images when the file has a size.

**CSS.** The file's own `style` elements and attributes apply: element, class and
id selectors without combinators, and the properties inline SVG reads as
attributes. Text, font and editor properties are ignored because no text is
drawn. Page CSS never reaches the image, and `currentColor` is black.

**Drop shadows.** `filter="url(#id)"` draws one drop shadow, here and in inline SVG: a lone `feDropShadow`,
or the chain Figma and similar programs export (`feFlood`, `feColorMatrix`, `feOffset`, `feGaussianBlur`,
an optional `feComposite`, `feColorMatrix`, two `feBlend`). The filtered element holds opaque fills without
a stroke, clip or opacity, all inside the filter region, and is not rotated, skewed or stretched itself. The
shadow is blurred like [box-shadow](feature-notes.md#paint-effects-opacity-transforms-and-box-shadows) and
cut at the region as in Chrome; the shapes stay vectors. A colour with channels other than 0 and 1 needs
`color-interpolation-filters="sRGB"`. Any other filter an element uses fails `FPDF1103`.

**What fails.** Malformed XML, another root element or an entity reference fails
`FPDF1601`; other selectors, at-rules, custom properties and properties that
would change the picture (`filter`, `transform` in CSS) `FPDF1602`; more than
50,000 elements `FPDF1603`; elements inline SVG does not draw keep its codes. The
document type is skipped, no entity is expanded and nothing is loaded. Metadata,
titles, scripts and other namespaces are not rendered.

**Evidence.** `SvgImageTests.cs`; 33 authored cases (sizes, `object-fit`, drawing
program files, data URLs) rasterised beside Chrome 158.

## Inline images in line boxes

An `img` or `svg` with the default `display:inline` (or `inline-block`, which
lays a replaced element out the same) is an atomic inline in its paragraph's
line boxes, as in Chrome. It can stand alone in a block (a logo header), sit in
a paragraph, `span`, link or list item between words, or fill a table cell.

```html
<header><svg width="160" height="48" viewBox="0 0 485 164">…</svg></header>
<p>Status <img src="ok-icon" style="width:10pt;vertical-align:middle"> passed.</p>
```

- **Baseline and line height.** The image's bottom edge sits on the text
  baseline, and the line box always holds the paragraph's strut. So a 36px-high
  logo alone in a `div` with 10pt Arial text leaves the strut's descent below
  it (about 4px), exactly as Chrome does; FactsPDF used to lay the logo out as
  a block without that gap.
- **`vertical-align`** on the `img`/`svg`: `baseline` (initial), `middle` (the
  box's midpoint at half the parent's x-height above the baseline; the font's
  OS/2 `sxHeight`, else the ink top of its `x`), `text-top` and `text-bottom`
  (the parent font's ascent and descent), `top` and `bottom` (the line box,
  which grows only if the image is taller than it), and lengths (`pt`, `px`,
  `em`, `rem` and the other report units; negative lowers) and percentages of
  the line-height, which raise the bottom above the baseline, and
  `-webkit-baseline-middle` (the box's midpoint on the baseline). `sub`, `super`
  and `calc()` fail `FPDF1202`; other elements still accept only `baseline`
  (`FPDF1201`), and table cells only `top`, `middle` and `bottom` (`FPDF1202`).
- **The `align` attribute** on `img` is the style hint Chrome makes of it, below
  author CSS: `top`, `texttop`, `absmiddle` and `abscenter` (`middle`),
  `absbottom` (`bottom`), `middle` and `center` (`-webkit-baseline-middle`);
  `bottom` and unknown words change nothing. `left` and `right` float the image
  and align it to the top; a floated image is not laid out (`FPDF1201`), so they
  are accepted where author CSS says `float: none`, as email templates do.
- **Wrapping.** There is a soft wrap opportunity before and after every image,
  even next to a word (CSS Text); an image never splits. Collapsed spaces around
  it stay, one on each side. `text-align` and `text-indent` place it like text.
- **Box.** Width, height and their limits, padding, borders and a background
  work as for a block image; the padding, border and background paint with the
  image, above the block backgrounds. `outline` goes around the border box.
- **Margins.** The line places the image by its margin box: a side margin moves
  the text beside it, a bottom margin raises the image above the baseline, and
  `vertical-align` aligns the margin edges. Percentages are of the containing
  block's width, `auto` is zero, and a line wraps and a table column or flex item
  sizes itself with the margins counted. A negative top or
  bottom margin on an inline `img` pulls it over its line, as in Chrome, up to
  the height of the image; other negative margins fail (`FPDF1201`).
- **Rounded corners.** `border-radius` rounds the border and background and cuts
  the picture along the inner curve of the border and padding, for `img` and
  `svg`, inline and block, in table cells and as flex and grid items, with
  `object-fit` too. `border-radius:50%` makes a round portrait. Together with an
  `outline` it fails `FPDF1201`.
- **Shadow and opacity.** `box-shadow` on an `img` or `svg` paints as on a panel, outside or `inset`, wherever the
  image stands. `opacity` applies to a JPEG or PNG image without a background, border, outline or shadow of its own;
  with one, and on an SVG, it fails `FPDF1201`: put it on a `div` around the image.
- **Links.** An image inside `<a href>` gets a link annotation covering its box
  (a URI action, or a named destination for an in-document `#name` link).
- **Pagination.** A line with a tall image moves to the next page as a unit; a
  line taller than a page fails `FPDF1302` at the image.
- **Tables and flex items.** Where a box is sized from its content (an automatic
  table column, a flex item), an image with a percentage `width` or `max-width`
  contributes its natural width as the preferred size and nothing as the minimum,
  then takes its percentage of the width the box got; see
  [automatic column widths](tables.md#automatic-column-widths). A percentage
  height, `min-width` or padding there still fails `FPDF1302`.
- **Block.** `display:block` keeps the block layout (no line box, no descender
  gap); inside an inline element such an image or svg splits the element
  ([blocks inside inline elements](css-stylesheets.md#blocks-inside-inline-elements)),
  and inside a paragraph or list it fails `FPDF1101`. `display:none` fails `FPDF1201`; display values other than
  `block`, `inline` and `inline-block` fail `FPDF1202`, as does `display:inline`
  in a rule whose selector could reach elements other than `img` and `svg`.

`InlineReplacedElementTests.cs` covers the descender gap, every `vertical-align`
value against the built-in Courier metrics, wrapping, links, decoration,
pagination, `display` and the failures.

## Font-relative image boxes for reports (candidate source, PR #196)

Explicitly bound JPEG/PNG images now consume scoped `em` and `rem` in
`width`, `min-width`, `max-width`, `height`, `min-height`,
`max-height` and the four `padding` sides (including shorthand).
`em` resolves against **the final computed font size of the img** after
the stylesheet/inline cascade, and `rem` against the computed HTML root
font size (or the configured initial font size if no `html` element exists).
Computed lengths feed real PDF image matrices and borders/padding, including
`box-sizing:border-box`, intrinsic aspect-ratio scaling, explicit independent
width/height, fixed-track cell image placement and page movement. For example:

```html
<html style="font-size:16pt"><body>
  <section style="font-size:10pt;width:260pt">
    <img src="brand" style="width:8em;max-width:6rem;padding:0.25em">
  </section>
</body></html>
```

This is scoped **image geometry**, not browser image loading. Image
percentages apply to widths and padding, and to `height` and min/max-height where
the containing block's height is automatic (the percentage is then `auto` or no
limit) or a content-box length; elsewhere they fail `FPDF1202`. Negative values, `calc()`, CSS viewport units, arbitrary
`object-fit`, image fragments, implicit resource fetching, and font-relative
table/col/td/th **structural** dimensions remain unsupported. Images must
remain positive, fit the enclosing width/page, and satisfy conflicting
min/max constraints without silently changing author intent; invalid values
or geometry fail before replacing a caller's PDF.

This extends the earlier physical-only image-height/width paragraphs below
without changing their historical test evidence. New source
[`145b1bd5`](https://github.com/KoalaFacts/FactsPDF/commit/145b1bd5dc7ceb4d6b90fbe6c6c32259b0c2f430)
and [actual PDF geometry tests](../tests/FactsPDF.Tests/FontRelativeImageSizingTests.cs)
are merged; this does not update the retained private preview artifact.

## Bounded image height limits

For a previously bound standalone JPEG/PNG `img` or direct fixed-column
`td/th` image, `max-height:30pt` limits the rendered PDF **content** height
to 30 points. `min-height:20pt` provides a minimum. These properties accept
nonnegative physical `pt/px/mm/cm/in` and unitless zero only; `max-height:none`
is the initial unconstrained maximum. On images, unlike report panels, the
physical `min-height` value is used in the actual image geometry. A positive
effective size is required; zero or unplaceable dimensions give `FPDF1302`.

```html
<section style="width:200pt">
  <img src="logo" style="width:180pt;max-height:30pt">
  <p>Site inspection evidence</p>
</section>
```

With automatic CSS `height` and `width`, an active vertical limit rescales image
**width and height together** from the original pixel ratio, after existing
horizontal width constraints. A `width` of its own stays what it is, as in Chrome:
`width:180pt;max-height:30pt` squashes the image. The renderer rejects combinations that cannot satisfy
`min/max-width` and the vertical limits without distorting the image,
rather than silently dropping constraints. With a separately specified physical
`height`, vertical limits may change height while the explicit width remains
unchanged (intentional independent-axis sizing, as before). CSS min-height wins
when larger than max-height. `box-sizing:border-box` counts the top/bottom
padding and borders in the requested limit; content-box excludes them.
Selectors, source order, `!important`, inherit/initial/unset and existing
atomic page placement apply. No font-relative em/rem, calc,
object-fit or network loading are supported, and the image is not split across
pages. Illegal values/elements give `FPDF1201/1202`; impossible geometry gives
`FPDF1302`, preserving any existing output.

[36-record real PDF report](../examples/report-image-height-limits.html)
and [independently authored physical-size control](../examples/report-image-height-limits-oracle.html)
have a dedicated Linux/Windows Native AOT, qpdf/Poppler validation path.
`ImageHeightConstraintsTests.cs` additionally verifies actual PDF bytes,
table cells, cascading, border-box and protected negative/retry cases.
This is source implementation, not a new software release or customer grant.

## Explicit physical image heights

An explicitly bound JPEG/PNG `img` in an ordinary report container, at
root/body or directly in a fixed-column `td/th` now accepts `height:auto`
or bounded nonnegative `pt/px/mm/cm/in` lengths. A resolved zero content
height is unplaceable. Percentage, em/rem, calc and object-fit image height
remain unsupported; images do not fetch resources or shrink automatically.

```html
<section style="width:220pt">
  <img src="logo" style="height:36pt;max-width:100%">
  <p>Inspection logo</p>
</section>
```

Height alone derives the content width from the original pixel aspect ratio.
With both width and height set, the actual PDF image matrix uses each specified
dimension independently, allowing deliberate stretching (not object-fit).
Existing min/max-width constraints only alter the width axis when height is
explicit. `box-sizing:content-box` adds vertical padding/borders outside the
specified content height; `border-box` deducts them exactly once. CSS
specificity, !important, inherit/initial/unset and automatic width reset use
the current engine cascade. Atomic placement, PNG alpha and image sharing
remain unchanged. Invalid values/targets fail FPDF1201/1202 and unplaceable
content sizes/pages fail FPDF1302 while preserving previous PDF output.

The [36-record PDF report](../examples/report-image-heights.html) and
[independent physical-width oracle](../examples/report-image-heights-oracle.html)
are exercised by `ImageHeightSizingTests.cs` and the existing Linux/Windows
Native AOT/qpdf/Poppler verifier. This is source `7afae6b56ba8ddbaad2f434cfb4a9d35f8b7a2dd`, not a new
installable candidate, reviewed reference PDF or distribution entitlement.

## Responsive standalone and cell image widths

Explicit JPEG/PNG resources now support `min-width` and `max-width` on
standalone `img` and direct `td/th` image items. Values are nonnegative
`pt/px/mm/cm/in/%` or exactly unitless zero; `min-width:auto` and
`max-width:none` remove constraints. Percentages use the **current
containing content width**, not the image's own width. `max-width:100%`
therefore caps a bound image to its panel or (for cell items) available
fixed-track area. `min-width` wins when its specified bound exceeds the
`max-width`, and otherwise the already-authored `width` (or natural
96-dpi width) is the starting measure.

The shared `ImageLayout.Resolve` applies these bounds to **actual PDF
image width and height**, retaining pixel aspect ratio; it does not just
accept CSS declarations. Default `box-sizing:content-box` constrains
content width and adds any existing padding/borders. Opt-in
`box-sizing:border-box` measures width and min/max constraints **including**
those edges, subtracts them once and scales content proportionally.
Selectors, `!important`, non-inheritance and explicit CSS-wide
`inherit/initial/unset` use the existing engine cascade. Images remain
atomic; the current page/row movement, resource sharing, budgets and output
protection are unchanged. No implicit automatic scaling in the absence of a
constraint, `object-fit`, intrinsic sizing keywords, `calc()`,
`em/rem` on images, parent table/column sizing or general CSS Sizing is
claimed. Invalid values/elements give `FPDF1201/1202`; zero/overfull
effective content or an unplaceable image gives `FPDF1302` before output.

Try the [36-entry report](../examples/report-responsive-images.html) with
the repository's generated `brand-mark.png` bound as `--image logo=...`.
The [fixed-width control](../examples/report-responsive-images-oracle.html)
independently expresses exactly the expected box widths. NUnit and the
Linux/Windows Native AOT verifier compare real PDF bytes, PDF content,
Poppler text and pagination, qpdf validity and failure/retry preservation.
Source `b6bebe8e3b97f13190148c6f53bed49ec2678ede`; final-head CI,
independent review, separately retained software, page approval and rights
remain distinct.

## Supported bytes and layout

JPEG requires 8-bit SOF0 (a JFIF APP0 segment is optional and may follow Exif; files that start with Exif or carry only an Adobe APP14 segment with the YCbCr transform, as image editors and cameras write them, are embedded as they are; other application segments are bounded metadata), one complete interleaved sequential scan, explicit nonredefined quantization/Huffman tables and an exact EOI/EOF. Grayscale is 1×1; YCbCr supports 4:4:4, 4:2:2 and 4:2:0 with standard component IDs/order. Restart intervals and legal marker fill are checked. Entropy validation visits every expected MCU/block, decodes Huffman symbols and checks coefficient runs, amplitude availability, stuffing, all-one padding and restart sequence. It does not perform IDCT or allocate a decoded pixel buffer.

Progressive JPEG (SOF2) follows the same rules with several scans: spectral selection, successive approximation, end-of-band runs and tables redefined between scans. Every scan is read, and scans that are missing, repeated or out of sequence fail `FPDF1601`. The file is embedded as it is, as Chrome prints it.

An RGB ICC profile in a JPEG (also split over several segments) or in a PNG `iCCP` chunk is embedded as the image's `ICCBased` colour space and the pixels stay unconverted, as Chrome prints them; images with the same profile share one copy. The profile must be version 2 or 4, with matrix or `A2B0` conversion tags, and at most 65,536 bytes. Other profiles (CMYK, gray, malformed) fail `FPDF1602`. A grayscale JPEG stays DeviceGray beside an RGB profile.

Baseline files in several scans, CMYK/RGB-coded JPEG, arithmetic/lossless, other Adobe transforms, non-square density, thumbnails and unsupported markers fail explicitly. Exif may omit orientation or specify 1; rotations/flips fail. Only bounded TIFF IFD0 ranges and the orientation field are interpreted; child IFD semantics are not validated. COM and bounded supported metadata are retained in the original DCT stream. The engine names a colour space and never converts colours, and it does not claim full image sanitization.

`img` is an inline replaced box by default (see [Inline images in line boxes](#inline-images-in-line-boxes)), and with `display:block` a void block at the root/body or inside ordinary supported containers, or a direct image item in a [table cell](tables.md#rich-and-spanning-cells). A block image's paragraph/inline/list ancestors, `</img>`, HTML width/height and CSS height are rejected; `srcset` follows [srcset, picture and image maps](#srcset-picture-and-image-maps). `alt` is never a fallback for a missing resource; the [tagged PDF](tagged-pdf.md) writes it as the figure's alternate text (`alt=""` marks a decorative image). Existing id/class/style selectors apply.

CSS width controls content width; percentages use the parent content width. Natural size uses 96 dpi (`pixels × .75pt`) regardless of density metadata. Height preserves the pixel aspect ratio. Padding, solid borders, background and currentColor work through the existing box model. Block images remain left-aligned; inline images follow `text-align`. Block cell images use their cell's text alignment and available content width, including any covered tracks from `colspan`. Paragraphs and images may share a cell as separate vertical items. No unrequested automatic shrinking, percentage/em/rem image height, object-fit, transforms, floats or text wrapping around images are implemented. Scoped physical image height is documented above.

The complete image outer box moves to the next page if necessary. An image plus required leading ancestor decoration that cannot fit an empty page fails `FPDF1302`. Its own padding/borders never split; ancestor decorations retain existing slice behavior. Each image draw costs one display command, plus normal decoration commands.

Within an oversized table row, a direct image item can wait for the next row
fragment while adjacent cells continue. The image and its own decoration stay
intact and appear once. The table header repeats; a body image too tall for a
fresh fragment with the required header/edges fails `FPDF1302`. See
[long descriptions](tables.md#long-descriptions-across-pages) for cell spacing
and border behavior.

## Static PNG and transparency

PNG uses the same `PdfImage` loaders, `WithImage` binding and `--image name=path`
binding. Supply original PNG bytes; no conversion to JPEG is needed.

| PNG color type | Accepted bit depth | Transparency |
| --- | --- | --- |
| Grayscale | 1, 2, 4, 8 | Optional `tRNS` gray key |
| RGB | 8 | Optional `tRNS` RGB key |
| Indexed palette | 1, 2, 4, 8 | Optional per-entry `tRNS`; omitted entries are opaque |
| Grayscale with alpha | 8 | Full alpha channel |
| RGBA | 8 | Full alpha channel |

All five scanline filters and consecutive split IDAT chunks are supported.
Color samples become eight-bit DeviceGray/DeviceRGB PDF image streams; alpha
becomes a separate eight-bit soft mask. Transparent pixels reveal existing page
content, including colored panels, and partial alpha is retained. Images remain
unassociated: color samples are not premultiplied or flattened onto white.
Repeated placements share the same image and mask objects.

The loader validates chunk framing/type/CRC, required ordering, palette indices,
transparency, a completed zlib stream/checksum without a preset dictionary
(forbidden by PNG) and the exact decoded row length. Corrupt zlib data always
fails as `FPDF1601`.
Unused bytes after the completed zlib stream in final IDAT are ignored as allowed
by the PNG specification; data after IEND is rejected. Supported sRGB metadata
is validated, and an `iCCP` profile is embedded as described above. HDR color-transform
chunks are explicitly unsupported. Other
ancillary metadata, including gamma/chromaticity, density, background, Exif and
text, is ignored after framing/type/CRC validation; compressed metadata is not
inflated. This does not implement color management or automatic Exif rotation.

16-bit samples, Adam7 interlacing and APNG remain unsupported and fail
explicitly. SVG files are drawn as vectors (see [SVG files](#svg-files)). PNG, JPEG and GIF share standalone and direct-cell-item placement. The
engine does not fetch images from the network or bundle fonts.

### GIF files

A GIF prints as Chrome prints it: the first frame of an animation, with the
transparent colour and whatever the frame leaves open of the logical screen
transparent. A frame larger than the screen makes the image larger. The
background colour and the pixel aspect ratio are ignored, a local colour table
replaces the global one, colours outside the table are black, and both
interlaced and sequential rows are read. Nothing after the first frame is read,
so a missing trailer or damage in a later frame does not matter. The samples are
expanded to RGB and count against `MaxDimension`, `MaxPixels` and
`MaxDecodedBytes` as those of a PNG do (`FPDF1603`).

A first frame whose data ends early or holds an invalid code, and a file without
a frame, fail `FPDF1601`; Chrome draws the rows such a frame still holds. NUnit:
`GifResourceTests.cs`.

### Generate the brand-report sample

The repository's Python generator creates synthetic test images without external
packages. It is a sample preparation tool, not a renderer dependency:

```sh
python3 scripts/png_fixtures.py --output artifacts/png-inputs
dotnet run --project src/FactsPDF.Cli -c Release -- examples/png-brand-report.html artifacts/png-brand-report.pdf --image logo=artifacts/png-inputs/brand-mark.png --page-numbers --header-text "FactsPDF | Business report" --footer-text "Synthetic example"
```

The transparent mark is drawn over the report's green brand panel. The example
uses fontless ASCII so it needs no external font download; existing explicit
font options can be supplied for other templates. Its illustrative line-item
values are not a product quote. New sample reference approval remains separate
from executable engineering verification.

For a logo beside company information, use the newer complete
[branded business report](../examples/branded-business-report.html):

```sh
python3 scripts/png_fixtures.py --output artifacts/png-inputs
dotnet run --project src/FactsPDF.Cli -c Release -- examples/branded-business-report.html artifacts/branded-business-report.pdf --image logo=artifacts/png-inputs/brand-mark.png --page-numbers --header-text "FACTSPDF | CLIENT REPORT" --footer-text "Synthetic capability sample"
```

## Bounds and diagnostics

| Loader limit | Default |
|---|---:|
| MaxBytes | 8,388,608 |
| MaxDimension | 8,192 |
| MaxPixels (PNG) | 16,777,216 |
| MaxDecodedBytes (PNG: expanded color samples plus alpha, when present) | 50,331,648 |
| MaxJpegPixels (8192 × 6144) | 50,331,648 |
| MaxJpegDecodedBytes (width × height × components) | 150,994,944 |
| MaxMcuBlocks (JPEG, including padded edge blocks) | 2,400,000 |

A JPEG may be larger than a PNG because its data is validated and embedded without
expanding the samples. Lower the JPEG limits for untrusted input: a file made to be
slow takes a few seconds to validate at the defaults.
`PdfImageLimits` can override these positive bounds for an individual load. JPEG
also limits length-delimited segments to 256, total APP/COM payload to 65,536 bytes
and Exif IFD0 entries to 256. PNG checks expanded color/alpha size before allocation,
decodes with two bounded row buffers and compresses the separate PDF planes.
`ByteLength` always reports original encoded bytes. Conversion defaults remain
16 image bindings and 33,554,432 original encoded bytes
(`WithLimits(l => l.MaxImageResources(…).MaxTotalImageBytes(…))`), including unused aliases.
Existing input, page, display-command and output-byte bounds also apply, with
PNG soft-mask bytes included in output accounting. These are work/data bounds,
not a total process-memory guarantee; caller buffers, encoded images, expanded
PNG samples, compressed planes and final PDF buffers can coexist while loading.

| Code | Meaning |
|---|---|
| FPDF1601 | Malformed/truncated JPEG/PNG, invalid encoded structure or checksum |
| FPDF1602 | Unsupported format, encoding, color, metadata or orientation |
| FPDF1603 | Image byte, dimension, pixel, scan-work or resource budget |
| FPDF1604 | Valid resource name has no explicit binding; located at img |

Invalid API options, map names and null resources throw argument exceptions. Invalid `src` uses `FPDF1103`; forbidden nesting uses `FPDF1101`. Duplicate src keeps the tokenizer's existing `FPDF1101` at the duplicate attribute. CSS preflight and existing layout/output errors keep their established order. Pre-output failures leave caller output unchanged; cancellation or I/O during the final copy can still partially write a caller stream.

Cancellation is checked between bounded reads, marker/chunk walks, CRC work,
metadata entries, entropy blocks, PNG inflation/unfiltering/expansion/compression,
layout and binary output chunks. A synchronous caller stream cannot be interrupted
while its read/write is blocked. Private WASM verification accepts explicit byte
arrays, bounds JS packing before copying, then applies .NET limits again.
Caller-owned arrays and interop copies are outside loader accounting; no
image-fetch API or browser cancellation UI is added.

## Evidence scope

`scripts/verify_png.py` generates eight authored PNG cases, verifies their decoded
colors independently, checks actual PDF color and alpha streams with pypdf, and
checks all 561 pixel centers per case after Poppler rendering over a colored
background. It also checks image reuse, malformed-input target preservation,
recovery and the one-page brand report. The existing WASM workflow runs these
cases through managed/Native AOT CLI and the actual protected-browser host.
Actual completed-run results, not the workflow configuration alone, establish
which platforms were verified.

`tests/fixtures/jpeg` contains 35 authored JPEGs, a single-page report and explicit per-entry contracts. `probes/images` and `scripts/verify_images.py` exercise direct API/managed CLI/Node/Linux Native AOT; the protected WASM workflow runs the shared .NET engine with supplied bytes. Verification checks raw DCT hashes, authored matrices, image reuse, qpdf, Poppler text/bounds, rendered corner/arrow/bar pixels, and unchanged output on failure. Deliberately removed/duplicated draws, changed geometry and changed image streams must fail inspection. Reference page approval remains separate from successful conversion.

[Multi-page composition samples](image-composition.md) additionally check automatic image movement around ordered/nested lists, image-only middle pages, four explicit font roles and sliced ancestor decoration.

The legacy nine-target denominator is unchanged. T-jpeg now checks missing explicit resources; positive D1 evidence is separate, as for C1 font styles. Tables, heading keep, page numbers and static page text now have separate implemented evidence; [F4 combined reports](combined-report.md) exercise them together with images. New user reference approval and complete release gates remain outstanding. No runtime dependency or standalone font redistribution is introduced.
