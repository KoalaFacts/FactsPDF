namespace FactsPDF;

/// <summary>
/// A report panel (div, section, ...) with <c>display:table</c>: its <c>display:table-row</c> and
/// <c>display:table-cell</c> children become the rows and cells of a table, laid out by the table layout like a
/// <c>table</c> element's. As in CSS 2.1 section 17.2.1, children that are not rows share an anonymous row, and
/// in a row what is not a cell goes into an anonymous cell. The user-agent rules of <c>table</c>, <c>td</c> and
/// <c>th</c> do not apply: there is no cell padding or border spacing unless the author sets it.
/// </summary>
internal static class CssTable
{
    /// <summary>The table of <paramref name="host"/>, whose children have all been read.</summary>
    // tableBox: the table's box where it is not the host's (a floated host's, without the float and the margins,
    // which the float around the table takes).
    internal static TableNode Build(BlockNode host, CancellationToken cancellation, BoxStyle? tableBox = null)
    {
        var box = tableBox ?? host.BoxStyle;
        if (box.Float != BoxFloat.None || box.RelativePosition || box.AbsolutePosition || box.Flex.IsMultiColumn
            || box.ClipsX || box.ClipsY || box.MinHeight is not null || box.MaxHeight is not null || box.Height is { IsPercent: true })
            throw new FactsPdfException("FPDF1201",
                "A display:table box supports a width, a height, margins, padding, borders, a background and, without a width, float; not position, overflow, columns, min-height, max-height or a percentage height.",
                host.SourceOffset);
        var node = new TableNode(host.Style, box with { Flex = box.Flex with { TablePart = TablePart.None } }, host.SourceOffset);
        var spaced = !host.Style.CollapseBorders && (TableSpacing.Horizontal(host.Style) > 0 || TableSpacing.Vertical(host.Style) > 0);
        var rows = new List<PendingRow>();
        List<BlockChild>? loose = null;
        foreach (var child in host.Children)
        {
            cancellation.ThrowIfCancellationRequested();
            if (child is BlockNode { BoxStyle.Flex.TablePart: TablePart.Row } row)
            {
                LooseRow();
                Shown(row, host.Style);
                rows.Add(Row(row.Style, RowBox(row), row.SourceOffset, row.Children, spaced, cancellation));
            }
            else if (!Blank(child, spaced, cancellation)) (loose ??= []).Add(child);
        }
        LooseRow();
        // A table without content is still its own box.
        if (rows.Count == 0) rows.Add(Row(host.Style, BoxStyle.Initial, host.SourceOffset, [], spaced, cancellation));

        // The widest row sets the columns; TableMarkup fills shorter rows with empty cells.
        var columns = 0;
        foreach (var row in rows) columns = Math.Max(columns, row.Cells.Count);
        if (columns > TableMarkup.MaxColumns)
            throw new FactsPdfException("FPDF1101", "Cell span exceeds the remaining table columns.", host.SourceOffset);
        var markup = new TableMarkup(node);
        markup.Start("colgroup", host.Style, BoxStyle.Initial, host.SourceOffset);
        for (var i = 0; i < columns; i++) markup.Start("col", host.Style, BoxStyle.Initial, host.SourceOffset);
        markup.End("colgroup", host.SourceOffset);
        markup.Start("tbody", host.Style, BoxStyle.Initial, host.SourceOffset);
        foreach (var row in rows)
        {
            cancellation.ThrowIfCancellationRequested();
            markup.Start("tr", row.Style, row.Box, row.SourceOffset);
            foreach (var cell in row.Cells) Cell(markup, cell.Style, cell.Box, cell.SourceOffset, cell.Content);
            markup.End("tr", row.SourceOffset);
        }
        markup.End("tbody", host.SourceOffset);
        markup.End("table", host.SourceOffset);
        return node;

        void LooseRow()
        {
            if (loose is null) return;
            rows.Add(Row(host.Style, BoxStyle.Initial, host.SourceOffset, loose, spaced, cancellation));
            loose = null;
        }
    }

    private sealed record PendingRow(TextStyle Style, BoxStyle Box, int SourceOffset, List<PendingCell> Cells);
    private sealed record PendingCell(TextStyle Style, BoxStyle Box, int SourceOffset, IReadOnlyList<BlockChild> Content);

    private static PendingRow Row(TextStyle style, BoxStyle box, int offset, IReadOnlyList<BlockChild> items, bool spaced, CancellationToken cancellation)
    {
        var cells = new List<PendingCell>();
        List<BlockChild>? loose = null;
        var baseline = false;
        foreach (var item in items)
        {
            cancellation.ThrowIfCancellationRequested();
            if (item is BlockNode { BoxStyle.Flex.TablePart: TablePart.Cell } cell)
            {
                LooseCell();
                Shown(cell, style);
                baseline |= !cell.BoxStyle.VerticalAlignSet;
                cells.Add(new(cell.Style, CellBox(cell), cell.SourceOffset, cell.Children));
            }
            else if (item is BlockNode { BoxStyle.Flex.TablePart: not TablePart.None } nested)
                throw new FactsPdfException("FPDF1201",
                    "A display:table-row box inside a display:table-row box is not supported.", nested.SourceOffset);
            else if (!Blank(item, spaced, cancellation)) (loose ??= []).Add(item);
        }
        LooseCell();
        // A row without content still has a cell.
        if (cells.Count == 0) cells.Add(new(style, BoxStyle.Initial, offset, []));
        // Cells are aligned on their first baselines unless they say otherwise, which a row of one cell
        // cannot show.
        if (baseline && cells.Count > 1)
            throw new FactsPdfException("FPDF1201",
                "display:table-cell boxes that share a row are aligned on their baselines by default, which is not supported: set vertical-align to top, middle or bottom on each.", offset);
        return new(style, box, offset, cells);

        void LooseCell()
        {
            if (loose is null) return;
            baseline = true;
            cells.Add(new(style, BoxStyle.Initial, offset, loose));
            loose = null;
        }
    }

    private static void Cell(TableMarkup markup, TextStyle style, BoxStyle box, int offset, IReadOnlyList<BlockChild> content)
    {
        markup.Start("td", style, box, offset);
        var cell = markup.Cell!;
        if (content is [Paragraph { IsAnonymous: true } text]) cell.Contents.Add(new TableCellText(text));
        else if (content.Count > 0)
        {
            // The cell's content is one block fragment, with the margins of its blocks collapsing inside it.
            var blocks = new BlockNode("div", style, BoxStyle.Initial, offset);
            foreach (var child in content) blocks.Add(child);
            cell.Contents.Add(new TableCellBlock(blocks));
        }
        markup.End("td", offset);
    }

    // White space between rows and cells makes no box. The blank display:table box of a clearfix (on ::before
    // or ::after of the table box, as Bootstrap 3's .row has) is an empty cell of its own: without border
    // spacing its column has no width and nothing of it shows.
    private static bool Blank(BlockChild child, bool spaced, CancellationToken cancellation)
        => child is Paragraph { IsAnonymous: true } paragraph && !TextLines.HasTextContent(paragraph, cancellation)
            || !spaced && child is BlockNode { BoxStyle.Floats: FloatRole.Barrier, Children.Count: 0 };

    // A row or cell with a visibility of its own would still paint its backgrounds and borders here, and a
    // collapsed row must leave the table layout; an outline on a row is drawn around its cells. Neither is
    // implemented, as on the parts of a table element.
    private static void Shown(BlockNode part, TextStyle parent)
    {
        if (part.Style.Visibility != parent.Visibility)
            throw new FactsPdfException("FPDF1201",
                "visibility is not supported on display:table-row and display:table-cell boxes; hide the whole table or its content instead.", part.SourceOffset);
        if (part.BoxStyle.Flex.TablePart == TablePart.Row && part.BoxStyle.Outline.EffectiveWidth > 0)
            throw new FactsPdfException("FPDF1201", "An outline is not supported on a table row.", part.SourceOffset);
    }

    private static BoxStyle RowBox(BlockNode row)
    {
        var box = row.BoxStyle;
        if (box.Float != BoxFloat.None || box.RelativePosition || box.AbsolutePosition || box.Flex.IsMultiColumn || box.ClipsX || box.ClipsY)
            throw new FactsPdfException("FPDF1201",
                "A display:table-row box supports a background and a height; not a float, position, overflow or columns.", row.SourceOffset);
        // Margins, padding and (between separated cells) borders do nothing on a row.
        return box with
        {
            Flex = box.Flex with { TablePart = TablePart.None },
            MarginTop = default, MarginBottom = default, MarginLeft = default, MarginRight = default,
            MarginLeftAuto = false, MarginRightAuto = false,
            PaddingTop = default, PaddingBottom = default, PaddingLeft = default, PaddingRight = default,
        };
    }

    private static BoxStyle CellBox(BlockNode cell)
    {
        var box = cell.BoxStyle;
        // position:relative without offsets moves nothing, and nothing absolutely positioned is read inside a
        // display:table box (HtmlDocumentReader.PlaceOutOfFlow).
        var moved = box.Offsets is { Top: not null } or { Right: not null } or { Bottom: not null } or { Left: not null } or { ZIndex: not null };
        if (box.Float != BoxFloat.None || box.RelativePosition && moved || box.AbsolutePosition || box.Flex.IsMultiColumn || box.ClipsX || box.ClipsY
            || box.Height is { IsPercent: true })
            throw new FactsPdfException("FPDF1201",
                "A display:table-cell box supports a width, min-width, max-width, a height, padding, borders, a background and vertical-align; not a float, offsets, overflow, columns or a percentage height.",
                cell.SourceOffset);
        // Margins do not apply to a cell, and Chrome sizes no cell by min-height or max-height.
        return box with
        {
            Offsets = BoxOffsets.Initial, MinHeight = null, MaxHeight = null,
            Flex = box.Flex with { TablePart = TablePart.None },
            MarginTop = default, MarginBottom = default, MarginLeft = default, MarginRight = default,
            MarginLeftAuto = false, MarginRightAuto = false,
        };
    }
}
