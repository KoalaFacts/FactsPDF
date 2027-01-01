# Tables: fixed and automatic columns (E1 / E2)

The existing converter, CLI, Native AOT and browser WASM adapter share this table path. Supply explicit columns, or leave the widths out and let [automatic table layout](#automatic-column-widths) size the columns from their content, as a browser does. Tables that fit an empty usable page remain indivisible, preserving E1 placement. In taller tables, rows that fit a fresh page remain whole; oversized body rows continue at complete text-line and image boundaries. Each table fragment repeats the optional header.

```html
<style>
  td,th { padding:4pt; border:1pt solid #24445a }
  th { font-weight:normal; background-color:#eef3f7 }
</style>
<table style="width:480pt;font-size:12pt;line-height:1.5">
  <colgroup>
    <col style="width:80pt"><col style="width:140pt"><col style="width:260pt">
  </colgroup>
  <thead><tr><th>ID</th><th>Category</th><th>Description</th></tr></thead>
  <tbody>
    <tr><td>R001</td><td>Overview</td><td>One complete row</td></tr>
    <tr><td>R002</td><td>Detail</td><td>First line<br>Second line</td></tr>
  </tbody>
</table>
```

This fontless example explicitly resets header weight to normal. A `th` otherwise defaults to **bold** and requires a supplied bold font chain, set with `WithFonts(f => f.Bold(…))` or repeated `--font-bold` flags. Cells use the existing explicit normal/bold/italic/bold-italic fallback chains and text restrictions; there is no synthetic font styling or implicit discovery. See [font styles](font-styles.md).

## Structure and placement

- A table is a block in the document/body, an ordinary block container, a list item, a flex or grid container ([tables as flex and grid items](#tables-as-flex-and-grid-items)) or after inline text. A table start tag closes an open `p`, as the HTML parser does, so text before it is its own line box and the `p`'s own end tag after the table fails `FPDF1101` (a browser would make an empty paragraph of it). Inside an inline element of a block, list item or body (`<div><span>text<table>…</table>more</span></div>`) the table splits the inline element: the text before it and after it form their own lines and keep the element's style. A table cannot appear inside a heading, `pre`, an inline element of a paragraph, or a table row, caption or list item in a cell (`FPDF1101`); a table directly in a `td` or `th` is [nested](#tables-in-cells). A list item that starts with a table and has a marker fails `FPDF1201`, because a browser aligns that marker with the table's first row in a way FactsPDF does not model; put text before the table or use `list-style:none`.
- A table contains optionally one `colgroup` with up to 1000 void `col` elements, then any number of `thead`, `tbody` and `tfoot` row groups in any order, holding at least one row in all. As in Chrome, the first `thead` is the header group (all its rows, laid out first and [repeated on every page fragment](#long-descriptions-across-pages)), the first `tfoot` is the footer group (laid out after every other row and repeated at the foot of every fragment of a long table), and every other group, a second `thead` or `tfoot` included, is a body group in source order. A table of only a `tfoot` (invoice totals) or only a `thead` is laid out as those rows. Without a `colgroup`, the cells of the first row (with their `colspan`) set the column count, at most 1000 (HTML's own `colspan` limit); a 1001st column fails `FPDF1101`.
- Every row covers the same columns, using consecutive cells and optional `colspan`. Any row may mix `th` and `td` cells, so a body row can pair a label `th` with a value `td`; `th` text is bold by default (it needs a bold font chain) and, as in Chrome's user-agent stylesheet (`text-align:-internal-center`), centred unless its parent's computed `text-align` is set: a `tr`, row group, `table` or ancestor `text-align` other than `start` is inherited instead, and `text-align` on the `th` itself wins. Footer rows are laid out, painted and paginated exactly like body rows placed after the `tbody` rows, once; they are not repeated on each fragment. Rows written directly in the `table` (or after its `colgroup`, `caption` or `thead`) go into a `tbody` the HTML parser implies, closed by the next row group or the table's end, so they render exactly like an explicit `tbody`. Other table-related closing tags must be explicit. Structural whitespace and comments are allowed.
- Cells accept an ordered flow of text/inline runs, direct `p` paragraphs and direct images, `ul`, `ol` and `menu` lists ([lists in cells](#lists-in-cells)) and any other flow block ([block content in cells](#block-content-in-cells)). Text uses `span`, `b/strong`, `i/em`, `br`. A cell may also hold a table ([tables in cells](#tables-in-cells)). A cell may span columns and rows ([rowspan](#cells-that-span-rows)); a `caption` holds text and inline elements only (block content there fails `FPDF1101`). An optional `caption` may come first; see [captions](#captions). An unknown element directly inside a table, row group or row (outside a cell) is foster-parented before the table as Chrome's HTML parser does: its text prints in a preceding block and a table left with no cells is dropped.

## Lists in cells

A `td` or `th` may hold `ul`, `ol` or `menu` lists (two levels of nesting, as everywhere), alone or mixed with text, paragraphs and images. A cell is a formatting-context root, so a cell that holds a list is laid out as one block-flow fragment at the cell's content width on one page, by the ordinary block, list and flex layout:

- markers (discs, squares, circles or numbers) and the marker gutter follow [the list rules](lists.md); a list's `padding-left`, zero included, is its whole indentation, as in Chrome, so `ul{padding:0}` puts the items at the cell's left edge with the markers hanging outside it;
- the margins of the list and its items collapse with each other and with the neighbouring paragraphs inside the cell but never out of it: a list's `margin-bottom` still lengthens the row and its `margin-top` still opens it;
- `li{display:flex}` items (a label and a value, say) are flex rows without markers, with `justify-content` and `column-gap` as in [flex rows](css-stylesheets.md#current-source-flex-containers);
- an automatic column is as wide as the widest list line (and gutter) it holds, a fixed column or a cell width limits it as before, and `vertical-align`, padding, borders, backgrounds, `colspan` and collapsed borders apply to the cell as they do to text;
- a row with a list is measured like any other row and moves whole to the next page when it fits a page, with its markers and the repeated header's markers. A browser would also split such a row between its list items, the existing difference described under [row splitting](#long-descriptions-across-pages); a row that holds a list and would have to split because it is taller than a page (or because a bottom table border makes its last row split) fails `FPDF1302`, as does a cell with a list taller than a page.

A cell with a list takes an image only with left-aligned text (`FPDF1201`). `display` other than `none` and `block`, borders, outlines and `border-radius` on the list items and percentage margins still fail as they do for any list (`FPDF1201`/`FPDF1101`). Chrome probes of two dozen cell-list shapes agree within 0.75pt (margins, mixed text, nested lists, flex rows, padding, colspan); the columns of automatic tables with lists agree within 0.05pt in the `i1`–`i3` fixtures of `tests/fixtures/tables-auto/` (`scripts/table-auto-layout-oracle.ts`). Pinned by `TableCellListTests`.

## Block content in cells

Every flow block may stand directly in a `td` or `th`, alone or between text, `br`, paragraphs and images: `div`, `section`, `article`, `aside`, `nav`, `main`, `header`, `footer`, `hgroup`, `search`, `figure`, `figcaption`, `blockquote`, `address`, `form`, `details`, `fieldset`, `dl`/`dt`/`dd`, `h1`–`h6`, `pre` and `hr`, nested as deep as the element and depth limits allow and holding lists, more blocks and tables. Such a cell is laid out exactly like a [cell with a list](#lists-in-cells): one block fragment at the cell's content width, block margins collapsing among the cell's blocks (CSS 2 section 8.3.1) but never through the cell's edges, the row as tall as the content, `vertical-align`, padding, borders and backgrounds on the cell as for text, and automatic columns sized from the blocks' min- and max-content widths. Text before or after a block forms its own anonymous lines; a `th` centres the text of its blocks as Chrome's `-internal-center` does. A `p` directly in a cell stays flat cell text as before.

A one-column table whose cells hold block content is split between pages like the boxes it stands for, as Chrome prints it: the wrapper table of an e-mail style template, with the whole document in one cell, or a table whose row does not fit the rest of the page. This applies to a table with a `width` of its own and no borders, `border-spacing`, padding, caption, header or footer rows, `height` or clipping, whose rows hold one cell each without a `height`, a border or clipping, and whose cells' first and last content has no margin at the cell's edge (a padding between them lifts that). A table of one row whose cells stand side by side, all aligned to the top and one to a column, is split the same way when the row is taller than a page or does not fit the rest of it: it prints like a flex row of stretched items at the columns' widths, as Chrome prints both, so each cell's content is split between pages on its own and every cell's background reaches the end of the row on each page (the two-column page of a `display: table` row with `display: table-cell` columns). Such a table needs no `width` of its own. Any other table keeps its rows whole: a row that fits a page moves to the next page, and a cell taller than a page fails `FPDF1302`. In quirks mode no table is split this way.

A table may stand inside a cell's block content (`<td><div><table>…</table></div></td>`) like a table in any block; eight levels of tables remain the limit (`FPDF1003`). `display:none` and `hidden` remove blocks, paragraphs, inline elements, images, rules and whole tables inside cells, and the text around them joins as if they were absent; on the table parts themselves they still fail (`FPDF1201`/`FPDF1103`). A row whose block cell would have to split across pages fails `FPDF1302` (it moves whole to the next page when it fits); Chrome would split it between lines. Block content in a `caption` fails `FPDF1101`. Pinned by `FlowContentAnywhereTests`.

The block tree of a cell lays out what a block tree lays out elsewhere: `display:flex`, `grid`, `inline-flex` and `inline-grid` containers (Bootstrap's `.media` in a cell), `height`, `min-height` and `max-height` lengths on its boxes, and the margins of a paragraph inside one of its blocks, in `em` and `rem` too. A percentage height there fails `FPDF1201` (the cell's height is not definite), and a paragraph directly in the cell stays flat cell text, without heights or `em` margins (`FPDF1201`). 22 such cells were compared with Chrome ([`TableCellBlockTreeTests`](../tests/FactsPDF.Tests/TableCellBlockTreeTests.cs)).

## Tables in cells

A `td` or `th` may hold a table directly (`<td colspan="3"><table><tr><td style="width:160px">…</td>…</tr></table></td>`), alone or between text, `br`, paragraphs and images. As in Chrome the inner table is cell content: it lays out with automatic column widths inside the cell's content width (its own `width`, percentages, `min-width`/`max-width`, `colgroup`, `thead`/`tbody`/`tfoot`, row and cell backgrounds, borders and collapsed borders all as for a table on its own), the cell is a formatting-context root so the inner table's margins stay inside it, and the outer row grows to fit. The cell is laid out as one block fragment, like a [cell with a list](#lists-in-cells), and the outer row is paginated as any other row: it moves whole to the next page when it fits a page. A browser would also split such a row between the inner table's rows, the existing row-splitting difference described under [row splitting](#long-descriptions-across-pages); a row that would have to split because the cell is taller than a page fails `FPDF1302`.

Tables nest at most eight levels deep (each in a cell of the one around it); a ninth level fails `FPDF1003`. A `<table>` tag directly in a table, row group or row closes that table, as in a browser: the new table follows it and the leftover end tags are ignored (`TableRowRecoveryTests`). A table in a `caption`, or in a `p` or inline element of a flat cell, fails `FPDF1101`, and an inner table whose columns need more width than the outer cell can give fails `FPDF1302` where a browser would let it overflow. Chrome probes of over thirty nested shapes (text around the inner table, two inner tables, padding, margins, percentage and fixed widths, colspans, headers and footers, lists and links inside, three levels, collapsed borders, backgrounds, `text-align` inheritance) agree within 0.75pt, and the columns of the `j1`–`j4` fixtures of `tests/fixtures/tables-auto/` within 0.15pt (`scripts/table-auto-layout-oracle.ts`). Pinned by `NestedTableTests`.

Chrome repeats a `thead` and a `tfoot` on every page of a table that continues; a `tfoot` is laid out once, after the body rows (an existing difference), so a table with a header or body rows and a `tfoot` matches Chrome page for page only when it fits one page; a table of only a `tfoot` matches, as Chrome repeats nothing there.

## Inline tables

`display:inline-table` on a `table` makes it a box of its line, as in Chrome. A table alone in its line is laid out as the block table it looks like, so it still splits between pages. A table that shares its line with text, inline elements or other inline-tables stands beside them as one atomic box, like an [inline-block](css-stylesheets.md#inline-block-inline-flex-and-inline-grid): the line wraps between such boxes, `text-align` and `text-indent` of the block place the line, the table's margins and a percentage width (of the containing block) apply to the box, and the box sits on the baseline of the table's first row. Without a baseline-aligned cell, that baseline is the lowest bottom content edge of the row's cells. Such a box is never split between pages (`FPDF1302` when it is taller than a page), automatic horizontal margins and percentage vertical margins on it fail `FPDF1201`, and what an inline-block cannot hold fails the same way.

Not laid out this way yet, and drawn as block tables: `vertical-align` on the inline-table, an inline-table inside an inline element, and inline-tables directly in a table cell. A block whose line strut is taller than the table's first row (a larger font on the parent) also places a lone table slightly higher than Chrome.

## Tables made with `display`

`display: table`, `table-row` and `table-cell` on a report panel (`div`, `section`, `article`, `header`, `footer`,
`main`, `nav`, `aside`, `hgroup`, `search`, `blockquote`, `figure`, `figcaption`, `address`) make a table that is laid
out like a `table` element's (`CssTable.cs`, `CssTableTests.cs`). As in CSS 2.1 section 17.2.1, children of the table
box that are not rows share one anonymous row, and what is not a cell goes into an anonymous cell, so a
`display: table` box with ordinary content is one cell: a box as wide as its content (or its `width`) that contains its
floats. The rules of the user-agent sheet for `table`, `td` and `th` do not apply: there is no cell padding and no
border spacing unless the author sets them, and `width` is that of the content box unless `box-sizing: border-box`
says otherwise. White space written directly in a `display: table` or `table-row` box makes no box, as in Chrome: in
`<div style="display:table"><span>a</span> <span>b</span></div>` the two words touch.

- A cell takes a width, a height, padding, borders, a background and `vertical-align: top`, `middle` or `bottom`.
  Cells that share a row are aligned on their baselines by default, which is not implemented: each needs one of the
  three values, or the row fails `FPDF1201`. Margins do nothing on a cell, `min-height` and `max-height` size no
  cell (as in Chrome), and `position: relative` without offsets changes nothing.
- A row takes a background and a height. Rows shorter than the widest one are filled with empty cells.
- The table box takes a width, a height, margins (negative side margins widen it, as Bootstrap 3's `.row` does),
  padding, borders, a background, `border-spacing`, `border-collapse` and `table-layout`.
- Not supported (`FPDF1201` unless noted): a row or cell outside a `display: table` box (a browser wraps it in
  anonymous table boxes), these values on any other element (`FPDF1202`), a float with a width or on a row or cell, offsets, `overflow` or columns on
  the three boxes, `visibility` on a row or cell other than the table box's own, an outline on a row (also on `tr`,
  `thead`, `tbody` and `tfoot`), such a table as an inline box, text beside cells
  in a row with more than one cell, and a `position: absolute` box inside (`FPDF1202`).
- These tables count toward the nesting limit of eight with the table elements around and inside them
  (`FPDF1003`).
- Directly in a `td` or `th` such a table is the cell's block content, as inside a `div` there.
- With `float` and no width the table box is a float as wide as its content; the float takes its margins.

## Table width constraints

`min-width` and `max-width` on a cell (`td`, `th` or a `display: table-cell` box) bound what the cell asks of its column in automatic layout, as in Chrome: the least width its content needs and the width it would like are both capped by `max-width` and then raised by `min-width`, and so is the cell's `width`; `min-width` wins. Padding and borders count outside the limits unless `box-sizing: border-box`. A `max-width` does not make the column a fixed one: a wider table is still shared in proportion to what the columns ask for. Percentages, a spanning cell, `table-layout: fixed`, a percentage `width` on the same cell and a `max-width` below the cell's widest word (which would overflow) fail `FPDF1302`; on `col`, rows and row groups the limits fail `FPDF1201`.

`min-width` and `max-width` on a `table` limit its used width as Chrome does: the width the table would have (its `width`, or with `width:auto` its max-content width capped at the container) is limited by `max-width` and then raised by `min-width`, so `min-width` wins over `max-width` and over `width`. The columns' content minimums still floor it (a `max-width` below them leaves the table as narrow as its content allows). Like `width`, the limits describe the content box (the border box with `box-sizing:border-box`, and always including the outer half borders of a collapsed table), and percentages use the container's width. The extra width is shared as in [automatic layout](#automatic-column-widths). A table whose columns all have explicit widths grows past their sum by sharing the extra in proportion to the widths (the explicit columns become constrained columns); a `max-width` below the sum of those widths shrinks them toward their content minimums, as Chrome does, and a `min-width` wider than the container fails `FPDF1302` like any wide table. `min-width` and `max-width` on cells, rows, row groups and columns still fail `FPDF1201`. Chrome agrees within 0.02pt on the `g1`–`g7` fixtures of `tests/fixtures/tables-auto/`. Pinned by `TableMinMaxWidthTests`.

The user-agent sheet gives `table` `box-sizing:border-box` as Chrome does, so a table with its own padding or border and an explicit `width` (or `min-width`/`max-width`) has that width as its border box, and its fixed column widths must sum to the width less the padding and borders (`FPDF1302` otherwise); `box-sizing:content-box` keeps the width as the content width. The sheet also gives `table` `border-collapse:separate` and `text-indent:initial`, so a table nested in a cell of a collapsed table is separate again, and an indent set on a container does not reach the cells (set it on the `td`). In the separated model borders on `tr`, `thead`, `tbody` and `tfoot` are accepted and not painted, as in Chrome; in the collapsing model they take part in the border conflict resolution.

## Tables as flex and grid items

A `table` directly inside a `display:flex` or `display:grid` container is an item; the table box itself is the item, where a browser wraps it in an anonymous table wrapper box:

- its width is `flex-basis`, else its `width` (a percentage of the container), else its max-content width; it grows with `flex-grow`, shrinks to its min-content width (the sum of its column minimums) and takes `min-width`/`max-width`, `order`, `align-self` and the container's `column-gap`, `justify-content` and `align-items` like any item. The table is then laid out at that width as the table's own width, so its columns share the item's extra width as in automatic layout; a fixed-column table must still sum to it (`FPDF1302`);
- in a grid a table with `justify-self` stretch (the default) fills its grid area, and `start`, `end` and `center` give it its max-content width in the area; auto and `fr` tracks use the table's min-content and max-content widths;
- the table's vertical margins sit inside its item, and its first text line is the item's first baseline;
- a table stretched by `align-items:stretch` (the default) to a taller line or grid row grows its body rows by the extra height in proportion to their own heights, as Chrome does; its header rows (`thead`), footer rows (`tfoot`) and caption keep theirs, and cells keep their `vertical-align` inside the grown rows;
- a flex or grid row is placed whole like any other: it moves to the next page only when every item is a single short block, so a table of more than three lines in an item that does not fit the rest of the page fails `FPDF1302` (as for any item a browser would split), and a row taller than a page fails `FPDF1302`.

Percentage vertical margins on a table item still fail `FPDF1201`. Chrome probes of two dozen flex and grid shapes agree within 0.75pt except `flex-grow` with a table between two items, which Chrome leaves 1pt wider; the `h1`–`h6` fixtures of `tests/fixtures/tables-auto/` agree within 0.09pt. Pinned by `TableFlexGridItemTests` and `TablePlacementTests`.

## Widths, rows and paint

A table uses fixed columns when every `col` has a width and no cell has one, and [automatic column widths](#automatic-column-widths) otherwise. A fixed column needs a positive CSS `width` in an accepted print length, percentage, or bounded `em`/`rem`. Percentages use the resolved table **content** width less its border-spacing; `em` uses the column's inherited computed font size (from `colgroup`/table), and `rem` uses the computed HTML root font size. A column's own `font-size` declaration remains unsupported. Fixed columns that sum to the table content width less its border-spacing (within **0.001pt**) keep their widths exactly. Columns that do not, such as columns written to sum to the table width, which leave no room for the 2px user-agent spacing, are shared out as Chrome does it: as constrained columns of [automatic layout](#automatic-column-widths), shrinking toward their content minimums or growing in proportion to their widths, and a table without a width shrinks to their sum plus the spacing (Chrome reference pack c12 `spacing-fixed-cols-full`, `spacing-fixed-cols`). Zero widths and insufficient content width are errors.

An explicit table width describes its content box. Table `width` and padding accept bounded `em` (the table's final computed font size) and `rem` (the computed HTML root font size), alongside existing print lengths and percentages. Its own padding/borders sit **outside** that content width and the outer box must fit its parent. As for existing blocks, omitted/auto table width fills the parent with the outer box, subtracting the table's own padding/borders to find its content width. Neither font-relative values nor percentages trigger automatic track redistribution; overwide outer boxes fail rather than paint approximately.

A cell's covered column tracks include its horizontal padding and borders. Cell content width is their sum minus those decorations and must stay positive. Cell padding percentages resolve against the whole table, not the cell: horizontal ones against the columns and the spacing between them, vertical ones also with the spacing around them. Table padding percentages use the parent content width.

Cells wrap with the same font metrics and word/CJK break rules as paragraphs. The tallest wrapped cell plus its vertical decorations determines the row height. Every cell paints to that height, with shorter text at the top. Empty or whitespace-only cells have zero text-line height plus their decorations; `br` creates the existing explicit line box. Adjacent borders remain distinct strokes, separated by the [border-spacing](#border-spacing-and-empty-cells).

**Rows without cells.** `<tr></tr>` is as high as its `height`, else nothing; with separated borders the spacing after it stays, and with collapsed ones its grid lines take only the borders of the rows beside it. It paints nothing, not even its background. `FPDF1101` for one with borders of its own in a `border-collapse:collapse` table, for one in a `thead` or `tfoot` with spacing or a height, and for a table without any cell that has a height, padding or borders.

**Table height.** `height` on a table (a length, or the `height` attribute) is the least height of its border box, or of its content box with `box-sizing:content-box`; the captions lie outside it. A height the rows already exceed changes nothing, which is what the `height` that page editors write on every table usually does. Otherwise the body rows take the extra height, as in Chrome. The `tbody` groups share it in proportion to their heights (with the spacing between their rows). In each group the rows without a height of their own (on the row or on one of its cells) take the group's share in proportion to their heights; when those are all empty they share it equally, and when every row has a height they all grow. Header rows (`thead`) and footer rows (`tfoot`) keep their height unless the table has no body rows, the caption always does, and cells keep their `vertical-align` in the grown rows. The `height` attribute of `tr`, `td` and `th` is the CSS `height` of that row or cell. Percentage heights, `min-height` and `max-height` on a table fail (`FPDF1202`/`FPDF1201`). A table with a height of its own is not stretched by a flex or grid container.

A table that does not fit the rest of its page is split between rows, as Chrome prints it: the rows that fit stay on the page and the others follow on the next one, with the header repeated. This holds for a short table too (one whose complete height would fit an empty page). Two short tables still move intact: one with `break-inside:avoid`, and one with a caption below it. A table that is the first thing on its page stays where it is.

A row that a `height` (on the row or on a cell) makes taller than its content is cut where the page ends, as in Chrome, when the content of every cell fits the room left: the first piece is as tall as that room, with the content at its top whatever `vertical-align` says, and the rest of the height follows empty on the next page, never shorter than the bottom padding and border of the cells. `break-inside:avoid` on the row or a cell keeps it whole. In a table with collapsed borders, beside a cell that spans rows, or with block or clipped content in the row, that cut is not laid out and the conversion fails with `FPDF1302`.

In a `border-collapse:collapse` table the grid line where the table is split belongs to both fragments. Chrome gives each fragment half of the line in whole CSS pixels and the odd pixel to both, so a 1px line is drawn whole at the end of one page and again at the start of the next, and a 2px line is drawn 1px on each. Lines of 3px and more are not yet placed as Chrome places them.

Content that overflows its cell in a `border-collapse:collapse` table paints as in Chrome: blocks below the grid lines, flex and grid items, images and text above them (`CollapsedPaintOrderTests.cs`). With `position:relative` in its cells a table paints the content of each row above the lines of that row and below those of the rows after it, where Chrome paints only the positioned boxes above and all lines at once.

An `img` with `display:block` directly in a cell stands at the start of the cell: `text-align` does not move it, the cell's `align` attribute does.

A split table uses remaining page space when the header and body content fit; otherwise both move to the next page. Each continuation repeats every row of the header group with identical columns, text, styles and complete header-cell borders. Body content stays in source order exactly once. Rows that fit a fresh fragment with the header, the repeated footer and required decoration move as a whole; only otherwise unplaceable body rows split as described below. Without `thead`, only body content is placed.

As in Chrome's print, the footer group (the first `tfoot`) closes every fragment of such a table: its rows follow the fragment's last body row, and on the last fragment they come before the table's bottom spacing, padding and border (chrome-ref c12 `long-thead-tfoot`, `long-tfoot-only`, `long-tfoot-2rows`). Chrome stops repeating the header and footer when they take more than a quarter of the page; FactsPDF then places the footer once after the last body row (`long-tfoot-big`), and so does `tfoot{display:table-row-group}`. A repeated footer in a `border-collapse:collapse` table fails `FPDF1302`, since the collapsed grid lines under every fragment's last row are not modelled; give the `tfoot` `display:table-row-group` to place it once. A table that fits a page places its footer rows once, after the body rows.

The table's own background and side borders continue across page fragments; top padding/border occurs only on the first fragment and bottom padding/border only on the last, matching existing sliced block decoration. A continuing table fragment extends its background/side borders to the usable page bottom. Whole rows retain complete cell borders; continued rows use sliced cell borders. Ancestor decoration and following content use the existing block pagination rules.

A header, atomic line/image or required leading/terminal decoration that cannot fit its fresh fragment fails `FPDF1302` before destination output. A short table that moves intact stays indivisible even when ancestor leading padding makes it impossible to place. General keep-together and page furniture are separate features.

## Automatic column widths

A table without a `colgroup`, with a `col` that lacks a width (or sets
`width:auto`), or with a `td`/`th` `width`, sizes its columns from their content
and those widths with the automatic table layout browsers use:

```html
<style>td,th { padding:3pt 5pt; border:1px solid #5b6b78 } th { font-weight:normal }</style>
<table>
  <thead><tr><th>Item</th><th>Description</th><th>Amount</th></tr></thead>
  <tbody><tr><td>A100</td><td>Paper, box of 5 reams</td><td>72.40</td></tr></tbody>
  <tfoot><tr><td>Total</td><td>One line</td><td>72.40</td></tr></tfoot>
</table>
```

1. Every cell has a **min-content** width (its widest unbreakable piece: a word,
   or under `word-break:break-all`, `word-break:break-word` or
   `overflow-wrap:anywhere` a single character, or a whole line under
   `white-space:nowrap`; a direct image's outer width) and a **max-content**
   width (its widest line when only `br`, paragraph ends and preserved newlines
   break lines), each plus the cell's horizontal padding and borders. They use
   the same font advances, letter/word spacing and break opportunities (spaces
   and CJK characters) as cell wrapping, so a column is never too narrow for its
   own text. A cell's first-line `text-indent` counts on its first line.
   `overflow-wrap:break-word` does not change either width, as in CSS.
2. A column's minimum and maximum are the largest of its single-column cells'
   widths. Then each `colspan` cell, narrowest spans first and in source order
   within one span, widens the columns it covers: its min-content width is
   shared out over their minimums and maximums exactly as a table width is in
   step 4, and each column keeps the larger minimum; its max-content width then
   raises their maximums the same way. The cell's maximum
   does not raise the maximum of a column that has a length.
3. The table's content width is its explicit width, or with `width:auto` the
   sum of the column maximums capped at the available width (the table shrinks
   to its content). It never drops below the sum of the minimums: an explicit
   width that is too small grows to that sum, and when the sum does not fit the
   containing block the table fails `FPDF1302` with both numbers.
4. At the sum of the minimums every column gets its minimum. Between the two
   sums each column gets its minimum plus a share of the extra width in
   proportion to its own max-minus-min range, and exactly its maximum when the
   width equals the sum of the maximums. Above the sum of the maximums the extra
   width goes to the columns in proportion to their maximums (equally when every
   maximum is zero). The last column absorbs any rounding remainder.

Rows, cell content, alignment, pagination, repeated headers, `tfoot` and long
row continuation then work exactly as for fixed columns. A column whose cells
are all empty and undecorated is zero wide; a table whose every column is zero
wide (and has no padding or borders) fails `FPDF1302` like any zero-width table,
where Chrome would draw nothing. The explicit table width keeps its
content-box meaning (border-box with `box-sizing:border-box`).

Measured against Chrome 158 with the same TrueType font on both sides (kerning
and ligatures off in Chrome, which FactsPDF does not apply), every cell's left
edge and width in the 26 synthetic fixtures under
`tests/fixtures/tables-auto/` agree within **0.15pt** (largest measured
difference 0.11pt, where a percentage column sets the table width and so
multiplies Chrome's 1/64px rounding; every other fixture is within 0.08pt). Run the comparison with
`node scripts/table-auto-layout-oracle.ts --cli <FactsPDF.Cli> --chrome <chrome> --font <regular.ttf> --font-bold <bold.ttf>`.
Two browser behaviours fall outside this contract: Chrome rounds border widths
to whole device pixels (so `1pt` borders, 1.33px, draw 1px wide there), and it
breaks lines after hyphens and some punctuation, where FactsPDF does not, so
FactsPDF's min-content can be wider for such text.

Explicit widths join in as in browsers. A `col` or cell `width` in pt, px or
another print length makes its column *constrained*: a `col` width is the
column's maximum while its minimum stays its cells' min-content, so a table
narrower than its `col` widths shrinks them toward their content as Chrome does
(chrome-ref c12 `spacing-fixed-cols-full`), and a cell width (a content width plus
the cell's padding and borders, or the border box with `box-sizing:border-box`)
is that cell's maximum; a constrained column ignores the maximums of cells
without a width. A percentage `col` or cell `width` asks for that share of the
table (the largest per column; a running total past 100% is cut to what is
left), and an auto-width table widens until percentage columns get their share
and the other columns their maximums. The table width is then shared out in
Chrome's order: minimums; percentage columns up to their share; constrained
columns up to their maximums; auto columns up to theirs; then any extra to auto
columns by their maximums, else to constrained columns by their maximums, else
to percentage columns by their percentages. A `colspan` cell's widths spread
the same way over the columns it covers, except that past their maximums its
extra goes to percentage columns before constrained ones, as in Chrome.

An image or inline svg sized by a percentage (`width:100%`, `width:50%`,
`max-width:100%`) sizes its column as in Chrome: while the columns are measured
the percentage width reads as `auto` and the percentage `max-width` as `none`,
so the column's max-content width is the image's natural width (capped by a fixed
`max-width`; an svg without a `viewBox` counts as 300px), and its min-content
width is only the image's fixed `min-width`, padding and borders, because such
an image can shrink. The percentage then resolves against the column the table
gave it. The usual invoice header, a logo with `width:100%;max-width:300px`
beside the invoice details, is laid out this way.

Automatic layout fails `FPDF1302` for percentage image
heights, `min-width` and padding, or percentage
`text-indent` (they would depend on the width being computed) and for a
`colspan` cell with its own `width`. Cell `em`/`rem` widths and `min-width`/
`max-width` fail `FPDF1201`. `table-layout` is not implemented and fails
`FPDF1201`. [Example report](../examples/report-auto-table-layout.html).

### `table-layout: fixed`

`table-layout: fixed` on a table with a `width` other than `auto` sizes the columns from the table
width, the `col` widths and the cells of the **first row** alone, ignoring the content and the
widths of later rows, as Chrome does:

1. A column takes its `col` width (`width:auto` counts as none).
2. Otherwise it takes the width of its first-row cell: a content-box `width` plus the cell's padding
   and borders (the whole `width` with `box-sizing:border-box`), a percentage of the table width plus
   the padding and borders of a content-box cell; a spanning cell divides its width equally over the
   columns it covers that have none.
3. Percentages past a total of 100% are scaled down together; a `0` width is a width.
4. Columns without a width share what is left of the table width equally, or get none.
5. The table is as wide as its `width` (limited by `min-width` and `max-width`) or the sum of the
   columns when that is wider; when every column has a width and they sum to less, they grow in
   proportion. A collapsed-border table shares the width less its outer half borders.

A table with `width:auto` uses [automatic layout](#automatic-column-widths) whatever `table-layout`
says, as in Chrome, and `table-layout:auto` is the initial value. Chrome lets content wider than its
fixed column overflow; FactsPDF wraps at the column and fails `FPDF1302` when an unbreakable word, or
a column left with no width, cannot fit. Over 30 synthetic tables (equal columns, first-row and `col`
widths, percentages, padding and borders, spanning cells, widths above and below the table width,
`min-width`/`max-width`, collapsed borders) agree with Chrome 158 within 0.75pt. Pinned by
`TableFixedLayoutTests`.

## Vertical alignment in whole table rows

For fixed-column `td` and `th`, bounded CSS `vertical-align:top | middle | bottom`
places the content of a shorter cell within the measured height of its
**complete row**. Text lines and their actual font baselines, direct images
and their own painted decorations move together; adjacent cell backgrounds
and borders retain the full unchanged row height.

```html
<tr><td style="vertical-align:bottom">INV-004</td>
    <td>Description line one<br>Description line two<br>Final status</td></tr>
```

The default is `middle`, as in Chrome: its user-agent sheet sets it on `thead`, `tbody` and
`tfoot`, and rows and cells inherit it. A `vertical-align` on a row or row group therefore
places every cell that does not set its own. `middle` centres
the whole ordered content flow and `bottom` uses its entire available
vertical free space. Standard selector/inline cascade, `!important`
and `inherit/initial/unset` apply. `initial` and `unset` resolve to `top`
and `inherit` reads the parent's computed alignment.

This is not unrestricted CSS `vertical-align`. On a cell, row or row group, `baseline`, `sub`,
`super`, lengths and percentages are rejected (`FPDF1202`). Use
on other inline text fails `FPDF1201`, except the initial `baseline`, which is
validated and dropped there because it changes nothing. The whole-row behavior applies in
multi-page tables and intact repeated header rows, but body rows that
require **independent cell continuation**, including terminal-decoration
fragmentation, must not request `middle` or `bottom`: those fail
`FPDF1302` and retain the previous output. `top` continues to use
the existing split-row renderer. This does not implement inline baseline alignment.
A cell with `rowspan` aligns its content over all its rows, unless a page break cuts it
([cells that span rows](#cells-that-span-rows)).

[40-row example](../examples/report-table-vertical-align.html)
and [separately specified physical-padding control](../examples/report-table-vertical-align-oracle.html)
exercise real HTML-to-PDF glyph placement, repeats and page breaks.
`TableVerticalAlignmentTests.cs` covers actual text, image and box
geometry, cascade and error recovery; the native feature verifier
checks independent PDF bboxes and protected output. This is
development source, not a new private binary, approved PDF or licence.

## Image-only cells and branded layouts

A cell can contain one direct `img`, with formatting whitespace or comments
around it. The existing explicit image binding accepts supported JPEG and PNG,
including transparency. Put company text in an adjacent cell:

```html
<table style="width:480pt">
  <colgroup><col style="width:120pt"><col style="width:360pt"></colgroup>
  <tbody><tr>
    <td style="padding:6pt;background-color:#e4f3f0"><img src="logo" style="width:108pt"></td>
    <td style="padding:6pt">Example Company<br>Monthly report<br>Report FP-2026-024</td>
  </tr></tbody>
</table>
```

Cells may also contain direct text, paragraphs and multiple direct images in
source order, as described below. Every image occupies its own vertical item;
an image inside a `span` or `p` fails `FPDF1101`. A nonbreaking space is content,
not formatting whitespace. An unbound image name still fails `FPDF1604`.

Image width percentages and its padding percentages use the cell's content
width, after cell padding/borders have been subtracted from the column track.
Intrinsic size and aspect ratio follow the [image guide](images.md). The cell's
`text-align` positions the image's complete outer box left, center or right;
per-image text alignment does not override it. There is no automatic shrinking
or vertical centering. The tallest decorated image or text cell determines the
row height, with all cell contents aligned at the top.

Cell backgrounds paint below the image's own background/borders and pixels.
Transparent pixels reveal that background. Split tables repeat an image-only header cell and its decorations on each page.
Repeated placements share one PDF image and optional mask, while every draw and
decoration is charged against the display-command limit. An image-only `th`
needs no bold font until it actually contains text.

The [branded business report](../examples/branded-business-report.html) is a
complete example. Generate its synthetic logo with `scripts/png_fixtures.py`
and bind it as `--image logo=path/to/brand-mark.png`. The independent
`scripts/verify_table_images.py` checks authored image/text geometry, alpha over
colored cells, decoration layering, whole-table movement and three-page repeated
image headers. It also rejects deliberately displaced/removed image draws and
checks failure preservation/recovery through the real CLI. The browser workflow
runs the same cases through actual Native AOT and browser conversion.

## Rich and spanning cells

`colspan` is accepted on `td` and `th`. Omitted means one column. After trimming
HTML formatting whitespace, its value must contain only ASCII digits and name
1 through the table's column count (with no `colgroup`, up to 16 in the first row). Leading zeros are accepted; signs,
decimals, zero, non-ASCII digits and out-of-range values fail `FPDF1103`. Every
row must cover exactly all columns; overfill or underfill fails `FPDF1101`.
A spanned cell paints one rectangle across the covered tracks, without an
internal border between them. Other rows retain their own column boundaries.

```html
<table style="width:300pt;font-size:10pt">
  <colgroup><col style="width:120pt"><col style="width:80pt"><col style="width:100pt"></colgroup>
  <tbody><tr>
    <td colspan="2" style="padding:6pt;border:1pt solid #24445a">
      <p style="margin-bottom:4pt">Installation details</p>
      <p>Prepare the report and validate the supplied resources.</p>
      <img src="logo" style="width:72pt">
      <p style="font-size:9pt;margin-top:4pt;margin-bottom:0">Integration preview</p>
    </td>
    <td style="padding:6pt;text-align:right">600.00</td>
  </tr></tbody>
</table>
```

A cell's paragraphs and images flow vertically in source order. Direct text
before or after an item forms an anonymous paragraph with zero margins and the
cell's text alignment. Formatting whitespace between items adds no paragraph;
`br` keeps its explicit line-box behavior. Images must be direct cell children.
Cell paragraphs must be explicitly closed and cannot contain another paragraph,
an image, a list, heading, block container or table.

Cell paragraphs support text styling, margins and padding on all four sides, in
lengths, `em` and `rem`; a percentage or `auto` side margin fails (`FPDF1201`). An unstyled paragraph has Chrome's 1em top and bottom margins (the [user-agent stylesheet](css-stylesheets.md#user-agent-stylesheet)).
Between occupied items, the larger adjacent margin is used. The first top and
final bottom margin remain inside the cell: a cell is its own formatting context,
so no margin collapses through its edges. Empty paragraphs
create no text line and combine their pending margins by maximum. Two empty
unstyled paragraphs therefore contribute 1em, not two blank lines. Explicit
`initial` margin values retain the existing zero initial value. Paragraph padding
(lengths, `em` and `rem`) adds to the cell's content height, narrows the
paragraph and counts in automatic column widths; unlike margins it never
collapses with the margin above or below, so a 5pt margin followed by a paragraph
with `padding-top:7pt` leaves 12pt (Chrome's distance). A percentage padding fails
`FPDF1201`.

A table itself takes `margin-top`/`margin-bottom` (the margins collapse with those
of the blocks around it, see
[block margin collapsing](css-stylesheets.md#current-source-block-margin-collapsing-and-list-and-table-margins))
and `margin-left`/`margin-right`: fixed margins narrow the room the table lays
out in, and auto margins push it to the right (`margin-left:auto`) or centre it
(`margin:0 auto`). Percentages resolve against the containing block, whatever the
margins, and a table with a `width` may overflow it to the right, as in Chrome, up
to the edge of the page area or of the cell or item it lies in (`FPDF1302` beyond
it, and for an auto-width table whose columns do not fit). The limits are listed with the
[margin rules](css-stylesheets.md#current-source-block-margin-collapsing-and-list-and-table-margins).

Paragraph width, borders, backgrounds and all break declarations are
unsupported inside cells and fail `FPDF1201`, including a matched declaration
that another rule overrides. Apply decoration to the cell or image, and narrow
global paragraph selectors when necessary. Ordinary paragraphs outside tables
retain their existing box and pagination behavior.

The spanned content width controls wrapping and image percentages. Paragraph
alignment positions its text; the cell alignment positions image outer boxes.
The tallest complete cell flow determines the measured row height. Rich and
spanned headers repeat intact. Rows that fit a fresh fragment remain whole;
oversized body descriptions use the continuation rules below.

The [detailed service report](../examples/business-table-rich-cells.html) combines
a spanning section heading, paragraph/image/caption detail, a two-column total
and a full-width note. Generate its `logo` with `scripts/png_fixtures.py` and bind
`brand-mark.png` through the existing `--image` option. Independent acceptance
uses `scripts/verify_table_rich_cells.py` for actual text/image geometry, spanning
border pixels, paragraph margins, repeated headers, failures and mutations.

## Cells that span rows

`rowspan` on `td` and `th` works as in HTML: `rowspan="0"` spans to the end of the row group, a larger value
stops there too, and a value that is no non-negative integer counts as 1. Later cells take the free columns of
their row. A cell that would need a column beyond the table's, or whose `colspan` runs into a column taken by a
cell from above, fails `FPDF1101`.

Rows are sized by their other cells first. When a spanning cell needs more height than its rows have, they share
the rest as in Chrome: the later rows in which another spanning cell starts, else the non-empty rows without a
specified height in proportion to their height, else the last row if every row is empty.

A page break may fall between any two of the rows. The cell's box then reaches the end of the page and goes on
at the top of the next one, without a border at the cut; its content starts at the top of the cell whatever its
`vertical-align`, fills the page
and continues on the next. A repeated `tfoot` that would cover this content goes to the end of the page.
A break forced by `break-before` or `break-after` leaves the cell its own height and alignment. `break-inside:avoid` on the cell or on the row it starts
in moves the break above that row when that gives the cell more room. A line that no longer fits on a page leaves room
there, so the rest of a cut cell can need more height than its remaining rows have: the last of them then grows, where
Chrome prints the text over the rows below. These cases fail `FPDF1302` rather than print something else:

- a row under a spanning cell that is itself taller than a page;
- content other than text and images (a list, panel or nested table), or a cell with `overflow` other
  than `visible`, that does not fit on a page of its own. Content that does moves there with its rows.

In a tagged PDF the cell carries `/RowSpan`. Tests: `TableRowSpanTests.cs`.

## Long descriptions across pages

Automatic continuation applies only inside a table taller than the usable page.
A body row qualifies when it cannot fit a fresh page together with its repeated
header and required first or final decoration. A row may qualify even if its own
height is less than the page height. A row that fits fresh moves intact from a
short page tail. Headers and complete short tables never split.

Each cell advances independently through complete wrapped text lines and whole
image items. Item numbers, quantities and amounts in shorter cells appear once;
those cells are blank on later fragments. Text before and after an image keeps
its order. An image can wait for the next page while an adjacent text cell
continues, but its pixels, padding and borders stay together. The optional header
repeats above every occupied table fragment. After a continued row finishes,
following rows and totals can use the remaining space on that page.

Cell widths, spans, horizontal padding and alignment remain unchanged. The first
fragment includes the cell's top edge; the final fragment includes its bottom
edge. Backgrounds and side borders cover each shared occupied fragment height,
including cells whose content has finished. No horizontal border is added at an
internal page cut. Continued cell boxes stop at their occupied extent; the
enclosing table background and side borders continue to the usable page bottom.
Any intervening gap therefore shows the table background.

An original initial paragraph margin stays with that cell's first occupied item,
even if another cell starts on an earlier page. Before any neighboring cell
advances, the original cell top edge, initial margin and first unit must fit the
fresh first fragment. Later inter-item paragraph gaps are trimmed when their
following item starts that cell's content on a continuation fragment; gaps within
the same fragment retain the normal maximum-margin rule. Explicit `br` lines
retain their positive height, including lines with no visible glyphs. Empty
paragraphs, margins and padding do not create separate continuation pages.

Final paragraph margins and cell bottom edges are accounted when the logical row
finishes. The row height uses the largest final cell extent. Final table padding
and borders stay with real body content: the layout can reserve a last line or
image for the next fragment, rather than emitting a decoration-only final page.
An atomic unit and its unavoidable final edges that cannot fit fresh fail
`FPDF1302`. Already emitted pages are not reflowed.

`break-inside:avoid` on the `table` itself keeps caption, header and rows on one page
as a block ([contract](css-stylesheets.md#break-inside-avoid)).
`tr{break-inside:avoid}` (or `page-break-inside:avoid`) and the same on `thead`
change nothing for rows that already move whole, so such a page is
byte-identical to the page without it. A kept body row that would qualify for
continuation follows Chrome's printed pages instead of starting on the page
tail: it first breaks before itself, so it starts on a fresh page under the
repeated header, and only then continues at complete text-line and image
boundaries. A kept first body row breaks before the whole table instead, which
never leaves the header behind on its own. A kept row that already starts where
a fresh page would place it (the first body row of a table at the top of a page,
or the first row of a continuation fragment) splits exactly like the row without
the declaration. A kept last row that fits a fresh fragment and is split only
to carry the table's bottom padding and border still fails `FPDF1302`: Chrome
keeps that row whole and paints the table's bottom padding past the page bottom
into the margin and onto the next page (dropping a bottom border there), and
FactsPDF never paints outside the usable page. See
[CSS table rows](css-stylesheets.md#table-rows) and the
[kept-row maintenance log](../examples/report-table-kept-rows.html).

The Chrome evidence (Chrome 158 headless `page.pdf`, A4, 36pt margins, Arial
10pt on 12pt lines, `border-spacing:0`, every text line located with PyMuPDF)
for a kept row, with FactsPDF's page index of every line equal to Chrome's:

| Case | Chrome lines per page | FactsPDF before | FactsPDF now |
| --- | --- | --- | --- |
| 20-line kept row, 38pt page tail | 0, 20 | 0, 20 | 0, 20 |
| 100-line kept row after ten two-line rows | 0, 63, 37 | `FPDF1302` | 0, 63, 37 |
| 100-line kept first row, table at page top | 63, 37 | `FPDF1302` | 63, 37 |
| 62-line first row under 40pt table top padding, page top | 59, 3 | `FPDF1302` | 59, 3 |
| the same after ten lines of text (table moves) | 0, 59, 3 | `FPDF1302` | 0, 59, 3 |
| 60-line last row, 40pt bottom padding | 0, 60, then padding overflows | `FPDF1302` | `FPDF1302` |

Matching lines differ by at most 0.71pt vertically (Chrome's pixel rounding);
the split point is the same complete line in every case. Without the
declaration Chrome also splits a row that fits a fresh page (3 lines on the
tail, 17 on the next page), while FactsPDF moves it whole; that existing
difference is unchanged.

Each cell of a row that splits keeps its paragraphs' `orphans` and `widows`
(initial value 2) as Chrome prints them: a later paragraph of a cell that cannot
keep its orphans moves to the next page within its cell, a paragraph that starts
its cell's fragment and cannot keep them makes the whole row break before itself
when content precedes it on the page, and every break moves earlier for the
widows. See [orphans and widows](css-stylesheets.md#orphans-and-widows).

The [long service report](../examples/business-table-long-description.html)
contains a long numbered description, an image and caption, a following service
item and totals. Bind the same generated `brand-mark.png` as `logo`. Independent
verification in `scripts/verify_table_row_fragments.py` checks source tokens,
exact page positions, cell/table color gaps, terminal borders, image identity,
budgets and failure recovery through actual entry points. Deliberately defective
PDFs must fail the corresponding content or geometry assertions.

## Supported styles

| Element | Supported CSS |
| --- | --- |
| `table` | Existing container width and padding (including computed em/rem), `min-width` and `max-width` ([width constraints](#table-width-constraints)), solid borders, background-color, `order`, `flex-grow` and the other flex item properties as a [flex or grid item](#tables-as-flex-and-grid-items), and inherited text properties |
| `td`, `th` | Padding, solid borders, background-color, text properties, `vertical-align` (above) and print-length or percentage `width` (automatic layout); no `em`/`rem` width, min/max width, margin or break declarations |
| `p` inside a cell | Text properties and vertical margins; no width, padding, border, background or break declarations |
| `col` | Explicit width only (including bounded em via inherited column-group text size and rem via HTML root), or no width on every `col` for automatic layout |
| `colgroup`, `thead`, `tbody`, `tfoot`, `tr` | Inherited text properties; on `thead`, `tbody`, `tfoot` and `tr` also `background-color`, painted under every cell of the row or group that has no background of its own (the row's colour before its group's), exactly where Chrome paints row and group backgrounds with separated borders, and repeated with the header; borders only in a [collapsed-border table](#collapsed-borders); no padding; `tr` and `thead` also accept `break-inside`/`page-break-inside:auto\|avoid` (below) |
| `caption` | Text properties (centred by default), padding, solid/dashed/dotted borders, background-color, zero margins, `display:table-caption`; no width or non-zero margins |

Existing selectors and global attributes apply. Matched inapplicable declarations fail even if another declaration overrides them. Each table part accepts the `display` value that names what it renders: `thead{display:table-header-group}`, `tbody{display:table-row-group}`, `tfoot{display:table-footer-group}` (its initial display: the rows repeat at the foot of every fragment) and `tfoot{display:table-row-group}` (the rows are placed once after the body rows), `tr{display:table-row}` and `td,th{display:table-cell}`; every other `display` value on a table part still fails. Cell heights are not implemented. `border-spacing`, `empty-cells` and `caption-side` are described [below](#border-spacing-and-empty-cells) and under [captions](#captions). `border-collapse:collapse` selects the [collapsing border model](#collapsed-borders).

## Border-spacing and empty cells

The user-agent sheet gives every table Chrome's `border-spacing:2px`, so in the separated border model (the default) the cells stand 1.5pt apart and 1.5pt inside the table's padding: before the first column, between the columns and after the last, and above every row and below the last one, between row groups too. With the user-agent cell padding of 1px, a cell's text starts 1.5pt + 0.75pt inside the table's content edge. `border-spacing` takes one length (both directions) or two (horizontal, then vertical), non-negative, in any accepted unit, `em` of the table's font size and `rem` included, and is inherited. Chrome keeps whole CSS pixels: a computed spacing is truncated to an integer pixel count, so `2.5px` spaces 2px, `0.7pt` spaces nothing and `0.5em` at 10pt spaces 6px (chrome-ref c12 `spacing-fraction`, `spacing-units`). Negative lengths, percentages and three values fail `FPDF1202`. The collapsing border model ignores it (`spacing-collapse`).

The columns share the table's content width less the spacing (`spacing-percent-cols`), a spanning cell covers the spacing between its columns (`spacing-colspan`), and a table's max-content width (and min-content width as a flex or grid item) includes it. Row and row-group backgrounds paint behind each cell only, never in the spacing, where the table's own background shows (`spacing-row-bg`). In a long table a continuation fragment starts with its first row at the fragment's top edge, as Chrome does: the spacing above that row is dropped, and the spacing below the last row comes only before the table's bottom border on the last fragment (`spacing-long`). A repeated header keeps the spacing between its rows and above the first body row.

A table's legacy `cellspacing="6"` supplies 6px in both directions as a presentational hint, while `cellpadding="8"` supplies 8px padding on each `td`/`th` below author CSS (each nested table keeps its own cellpadding). Every author declaration of `border-spacing`, including one in a cascade layer, takes precedence. Chromium accepts an unsigned decimal prefix, ignores percentage and relative dimensions, converts the length to whole pixels with a 0.01px rounding tolerance, and uses zero when the adjusted value exceeds 32767px. An ignored value leaves the user-agent 2px default in effect. The collapsing border model ignores the spacing.

The legacy `border` attribute of a table is read as Chrome reads it. The digits it starts with are a width in pixels, and a value without any (the bare attribute, a word, a negative number) is 1. A width above zero gives the table an `outset` border of that width and every `td` and `th` of the table a 1px `inset` border, as presentational hints below author CSS; `border="0"` gives neither. A cell of such a table inherits its border colour from its row, its row group or the table, whichever sets one first, and otherwise uses its own text colour. On a table and on a cell, a groove, ridge, inset or outset side whose colour is `currentcolor` is shaded from the text colour, not from the light grey Chrome uses on other boxes. In the collapsing border model inset ranks as ridge and outset as groove, both below dotted; a side of these styles one pixel wide is painted solid in its colour, so `<table border="1" style="border-collapse:collapse">` has plain 1px lines, and a wider one fails `FPDF1201`. A nested table without the attribute has no hint. NUnit: `TableBorderAttributeTests.cs`.

`empty-cells:hide` (inherited) stops an empty cell of the separated model from painting its background and borders; the borders keep their width and a row or row-group background is still painted behind the cell's border box (chrome-ref c12 `empty-cells-hide`). A cell is empty when it holds nothing but collapsible white space: a no-break space, an empty `span` or a `br` is content (`empty-cells-hide-nbsp`). A row of empty cells keeps its padding and border height. The collapsing border model ignores it. `empty-cells:show` is the initial value; other values fail `FPDF1202`.

## Captions

```html
<table>
  <caption style="font-weight:bold;padding:3pt;border-top:1pt solid #24445a">Quarterly totals</caption>
  <thead><tr><th>Item</th><th>Amount</th></tr></thead>
  <tbody><tr><td>Paper roll</td><td>18.40</td></tr></tbody>
</table>
```

A `caption`, as the table's first child (at most one), is laid out as Chrome lays out
`caption-side:top` (the initial value): a block above the table, as wide as the table's border box, with its own
padding, borders and background inside that width and its inline text (`span`, `b/strong`,
`i/em`, `br`) wrapped and aligned like cell text. Like `th` it is centred unless its parent's
`text-align` is set. The caption belongs to the table's first page fragment: a short table
moves to the next page with it, and a long table places it once, above the first fragment,
without repeating it. With `caption-side:bottom` (inherited) the caption is placed directly below
the table box instead, after the last fragment of a long table (chrome-ref c12 `caption-bottom`,
`caption-bottom-long`); a bottom caption that would not fit below the table's last row on its page
fails `FPDF1302`, since Chrome may break between them. Other `caption-side` values (Chrome lays out
only `top` and `bottom`) fail `FPDF1202`; `width` and non-zero margins on
a caption fail `FPDF1201`; a `p` or image inside it, a second caption or a caption after the
`colgroup` fails `FPDF1101`. Chrome widens a table to a caption's min-content width; FactsPDF widens an auto-layout table to that floor and shares the extra space among its columns, while a fixed-layout table (or one with all columns explicitly sized) and a wider caption still fails `FPDF1302`.

## Collapsed borders

`border-collapse:collapse` on the table (it is inherited, and only the table's computed value
counts) switches to the CSS 2.1 collapsing border model as Chrome implements it:

1. Every edge of the cell grid takes one border from the boxes that share it: the cells on
   either side, their rows, the row groups (`thead`, `tbody`, `tfoot`) at the group's first and
   last row and on its sides, and the table on its outer edges. `border-style:hidden` on any of
   them removes the edge; otherwise `none` loses to everything, the wider border wins, then
   `solid` over `dashed` over `dotted`; a remaining tie goes to the cell, then the row, the row
   group and the table, and between two cells (or rows, or groups) to the one further left or
   further up. A colour left as `currentcolor` takes the owning box's text colour.
2. Each cell lays out with half of each winning edge as its border (the widest segment along a
   spanning cell's edge) and the table with half of the widest outer edge on each side; table
   padding is ignored, as in Chrome. The column widths, automatic layout and row heights use
   those halves.
3. The borders are painted after the cell backgrounds, centred on the grid lines: a horizontal
   segment reaches over half of the widest vertical border at each end, and a vertical segment
   covers a joint when it is at least as wide as the horizontal borders there.

Zebra rules such as `tbody tr{border-bottom:1px solid #d8dee9}` with a heavier rule under the
last row therefore look as they do in Chrome. Across pages the table keeps Chrome's fragments:
a fragment that ends between two rows paints the upper half of the line between them and the
next fragment its lower half (below its top edge, or in full under a repeated header), and a
repeated header repeats the table's top border with it. A row that must split across pages
fails `FPDF1302` in a collapsed table, `col`/`colgroup` borders fail `FPDF1201`, and Chrome's
rounding of border widths to whole device pixels is not copied (FactsPDF paints the exact
width).

The automatic-layout oracle fixtures `e1` to `e6` (collapsed borders) and `f1`, `f2`
(captions) in `tests/fixtures/tables-auto/` compare every caption and cell rectangle with
Chrome; in a collapsed table a cell's rectangle runs from grid line to grid line, as Chrome
reports it. [A collapsed zebra table with a caption](../examples/report-table-caption-collapse.html)
shows both features.

## Limits and diagnostics

All existing input, element, depth, CSS, font, page, display-command and output-byte limits apply. Structural table tags count as elements. Copied text/image commands are charged before retention; actual cell/table paint and repeated headers are also charged. Split candidates retain bounded geometry descriptors, and only emitted cell slices count as paint commands. Cancellation is checked during parsing, wrapping, measuring, fitting and placement. These are bounded-work controls, not a process-memory ceiling.

Rows known to stay whole keep their existing early command checks. A trailing
group whose status depends on final table decoration can defer its cell paint
charge until that status is known. For these groups, the first reported failure
can differ when both a later content error and a paint-budget error are present.
Successful output has the same exact command budget, and failures still preserve
the caller's destination.

| Code | Table-specific cause |
| --- | --- |
| `FPDF1003` | More than eight tables nested (each in a cell of the one around it) |
| `FPDF1101` | Invalid structure/placement (a table nested anywhere but directly in a `td`/`th`; a table without any row), incorrect column coverage (every row must cover the `colgroup` columns or the first row's count) or more than 1000 columns |
| `FPDF1103` | Invalid/misplaced `colspan`, unsupported attributes |
| `FPDF1201` | Unsupported CSS or tag-specific applicability |
| `FPDF1302` | Invalid resolved widths, automatic-layout input it does not support, automatic columns wider than the available width, cell content too narrow, table too wide, or an unplaceable short table/header/atomic unit/required-decoration combination |
| `FPDF1303` | Table movement or continuation would exceed MaxPages |
| `FPDF1401` | Display-command or serialized output budget exceeded |
| `FPDF1507` | A required bold/italic/bold-italic font chain is missing |

Existing CSS value, glyph and font diagnostics remain applicable. Source offsets identify the available declaration, column, cell or table location. Input/layout/font errors leave caller destination bytes and position unchanged. Final-copy I/O/cancellation limitations remain those of the [public API](development.md).

## Examples and verification

The [bilingual report](../examples/tables-report.html) uses all four real font roles. The [page movement example](../examples/tables-page-movement.html) keeps a whole table together with `break-inside:avoid` after 24 numbered records inside a continued decorated container; without the declaration the table would be split between rows. Supply your own appropriately licensed Latin/Chinese static TrueType chains for all four roles and use `--subset-fonts`.

`scripts/verify_tables.py` exercises actual public API, CLI and freshly built Native AOT output. It checks the 11 unchanged authored fixtures, exact errors and destination preservation, PDF structure, cell text/order/bounds, authored point/percent geometry, font outlines/advances and raster backgrounds. Actual mutated PDFs with missing or displaced table text must be rejected by the inspector. The existing protected browser WASM workflow compares generated bytes, text coordinates and every page raster with CLI output, and exercises PDF search/copy through its reader. It does not use browser printing.

Historical E1 preparation receipts recorded unsupported-table rejection. They remain historical evidence only; the functional manifest now contains actual success/error expectations. Passing scripts or CI alone does not establish visual acceptance: every generated page still requires inspection. User reference approval and release budgets remain separate gates.

The original `colspan.html` fixture still overfills its three explicit tracks and
now expects the coverage error `FPDF1101`. The API probe uses `colspan="0"` to
retain malformed-span `FPDF1103` and destination-preservation coverage. Valid
spans are checked separately by the rich-cell fixtures above.

E2 native verification uses `scripts/verify_table_pagination.py` and authored `tests/fixtures/tables-e2/` inputs: 10/30/100 rows, a page-tail start, a headerless table and bilingual text. It compares public API, CLI and Native AOT bytes; qpdf and Poppler check every page's row order, repeated header, text bounds and exact 28pt cell geometry. Missing-header and displaced-text mutations must fail inspection. See the [E2 verification record](table-pagination-verification.md). Browser printing is not part of this native acceptance path.
