namespace FactsPDF;

/// <summary>Strict table shape validation; no HTML table repair.</summary>
/// <remarks>
/// An optional <c>caption</c> comes first. Columns come from one <c>colgroup</c> of <c>col</c> elements or, without a <c>colgroup</c>, from
/// the cells of the first row; every later row must cover the same number of columns, counting those a cell of an
/// earlier row spans into (rowspan, which ends with its row group). Any number of <c>thead</c>, <c>tbody</c> and
/// <c>tfoot</c> row groups follow in any order, with at least one row in all. As in Chrome (CSS 2.1 section 17.2), the first <c>thead</c> is
/// the table's header group, laid out before every other row and repeated on each page fragment; the first <c>tfoot</c> is the footer
/// group, laid out after every other row (repeated on each fragment unless its display is <c>table-row-group</c>, see TableLayout);
/// every other group is a body group in source order.
/// </remarks>
internal sealed class TableMarkup(TableNode node)
{
    /// <summary>The most columns a table may have, explicit or taken from its first row (HTML's own colspan limit).</summary>
    internal const int MaxColumns = 1000;
    // NeedColumns: before any column or row group; BetweenGroups: no group open after the first one closed.
    private enum Phase { NeedColumns, Columns, AfterColumns, Header, Body, Footer, BetweenGroups }
    private bool sawHeader, sawFooter;
    private Phase phase;
    private int headerRows, bodyRows, footerRows;
    // The open cell had an element child (a span, br or image): Chrome's empty-cells test counts
    // only cells with no content but collapsible white space as empty.
    private bool cellHasElement;
    // The next free column of the open row.
    private int coveredColumns;
    // Per column, the end of the rows a cell with rowspan covers (null before the first such cell of the group).
    private int[]? spannedRows;
    private int groupStart;
    // A cell of an earlier row spans into the open row.
    private bool rowCovered;
    private TableRow? row;
    // The backgrounds of the open row group and row, painted under cells without their own.
    private Rgb? groupBackground, rowBackground;
    // The open row group's box, text colour and index, kept on its rows for collapsed borders.
    private BoxStyle groupBox = BoxStyle.Initial;
    private Rgb groupColor;
    private int groupIndex;
    // True while the first row of a table without colgroup is open: it sets the column count.
    private bool countingColumns;
    internal TableNode Node { get; } = node;
    internal TableCell? Cell { get; private set; }
    // The HTML cellpadding attribute on the table, as a CSS length presentational hint for td/th padding.
    internal string? CellPaddingHint { get; set; }
    // The table has a border attribute that is not zero: each of its cells has a 1px inset border.
    internal bool CellBorderHint { get; set; }
    // The boxes a cell of the open row inherits a border colour from, nearest first.
    internal BoxStyle[] BorderColourSources => [rowBox ?? BoxStyle.Initial, groupBox, Node.BoxStyle];
    // Foster parenting for an unknown element outside a cell: it is inserted before the table in its
    // host list (as Chrome's HTML parser does), inheriting from the table's parent, and an empty table
    // left behind is dropped.
    internal List<BlockChild>? FosterHost { get; set; }
    internal int FosterIndex { get; set; }
    internal int FosterCount { get; set; }
    internal TextStyle? FosterStyle { get; set; }
    internal bool EmptyTable { get; private set; }
    private bool rowFostered;
    // Cells removed with display:none. A row whose cells are all hidden is removed whole; mixing
    // hidden and visible cells would shift later columns and is rejected rather than approximated.
    private int hiddenCells;
    private bool removedHiddenRows;
    // The first row without cells, or -1.
    private int emptyRow = -1;
    internal void MarkFoster() => rowFostered = true;
    private TextStyle? rowStyle;
    private BoxStyle? rowBox;

    /// <summary>The columns a cell may still span: the rest of the row's columns, or of <see cref="MaxColumns"/> while the first row sets the count.</summary>
    internal int RemainingColumns => (countingColumns ? MaxColumns : Node.Columns.Count) - coveredColumns;

    internal static bool IsTag(string name) => name is "table" or "caption" or "colgroup" or "col" or "thead" or "tbody" or "tfoot" or "tr" or "th" or "td";

    internal void CheckChild(string parent, string name, int offset, bool insideCellBlock = false)
    {
        // Inside a cell's block content the ordinary block rules apply, but never table parts (a whole
        // nested table is checked by the reader, not here).
        if (Cell is not null) cellHasElement = true;
        if (Cell is not null && insideCellBlock)
        {
            if (IsTag(name)) throw Invalid("Unsupported table structure, placement or cell content.", offset);
            return;
        }
        // A td or th holds any flow content directly: text, inline elements and replaced elements, p
        // (flat cell text), and lists, panels, headings, pre, description lists and rules, which make the
        // cell's content a block fragment. A caption holds text and inline elements only.
        var valid = Cell is not null
            ? name is "p" or "img" or "svg" or "canvas" or "video" or "iframe" or "input" or "button" or "hr"
                || HtmlDocumentReader.CellBlockTag(name)
                ? parent is "td" or "th"
                : HtmlDocumentReader.InlineTag(name) || name == "br" || HtmlDocumentReader.VoidInlineTag(name)
            : parent switch
            {
                "table" => name == "caption" && phase == Phase.NeedColumns && Node.Caption is null && Node.Columns.Count == 0
                    || name == "colgroup" && phase == Phase.NeedColumns
                    || name is "thead" or "tbody" or "tfoot" && phase is Phase.NeedColumns or Phase.AfterColumns or Phase.BetweenGroups,
                "colgroup" => name == "col" && Node.Columns.Count < MaxColumns,
                "thead" or "tbody" or "tfoot" => name == "tr",
                // Any row may hold th and td cells, as in HTML (label/value rows: th then td).
                "tr" => row is not null && name is "th" or "td" && RemainingColumns > 0,
                _ => false
            };
        if (!valid && Cell is not null && ReferenceEquals(Cell, Node.Caption)
            && (HtmlDocumentReader.CellBlockTag(name) || name is "p" or "hr"))
            throw Invalid("A caption holds only text and inline elements; block content in a caption is not supported.", offset);
        if (!valid) throw Invalid("Unsupported table structure, placement or cell content.", offset);
    }

    private bool Spanned(int column) => spannedRows is not null && column < spannedRows.Length && spannedRows[column] >= Node.Rows.Count;

    private void SkipSpannedColumns()
    {
        while (coveredColumns < Node.Columns.Count && Spanned(coveredColumns)) { coveredColumns++; rowCovered = true; }
    }

    // Chrome sizes a column as auto when its width is a calculation with a percentage and a length.
    private static BoxStyle Sized(BoxStyle box) => box.Width is { IsMixed: true } ? box with { Width = null } : box;

    // rowSpan 0 spans to the end of the row group, as in HTML.
    internal void Start(string name, TextStyle style, BoxStyle box, int offset, int columnSpan = 1, int rowSpan = 1)
    {
        switch (name)
        {
            case "caption":
                // Laid out above (or with caption-side:bottom below) the table at the table's width
                // (TableLayout); its own width and margins are not implemented.
                if (box.Width is not null)
                    throw new FactsPdfException("FPDF1201", "caption width is not supported; a caption takes its table's width.", offset);
                Cell = new(style, box, offset, 1);
                Node.Caption = Cell;
                break;
            case "colgroup": phase = Phase.Columns; break;
            case "col": Node.Columns.Add(new(Sized(box).Width, offset)); break;
            // Only the first thead is the header and the first tfoot the footer; a later one is a body group.
            case "thead":
                if (phase == Phase.NeedColumns) countingColumns = true;
                OpenGroup(style, box);
                phase = sawHeader ? Phase.Body : Phase.Header; break;
            case "tbody":
                if (phase == Phase.NeedColumns) countingColumns = true;
                OpenGroup(style, box);
                phase = Phase.Body; break;
            // Footer rows are placed after every other row (End("table") moves them there); they repeat
            // on each page fragment unless the tfoot is display:table-row-group.
            case "tfoot":
                if (phase == Phase.NeedColumns) countingColumns = true;
                OpenGroup(style, box);
                if (!sawFooter) Node.FooterRowGroup = box.RowGroupFooter;
                phase = sawFooter ? Phase.Body : Phase.Footer; break;
            case "tr":
                coveredColumns = 0;
                rowCovered = false;
                hiddenCells = 0;
                rowStyle = style;
                rowBox = box;
                rowBackground = box.BackgroundColor;
                row = new(phase == Phase.Header, offset, box.AvoidBreakInside)
                {
                    Box = box, Color = style.Color, Group = groupIndex, GroupBox = groupBox, GroupColor = groupColor,
                    IsFooter = phase == Phase.Footer, BreakBefore = box.BreakBefore, BreakAfter = box.BreakAfter
                };
                if (row.IsHeader) headerRows++;
                else if (phase == Phase.Footer) footerRows++;
                else bodyRows++;
                Node.Rows.Add(row);
                SkipSpannedColumns();
                break;
            case "td": case "th":
                if (columnSpan > RemainingColumns)
                    throw Invalid("Cell span exceeds the remaining table columns.", offset);
                for (var i = coveredColumns; i < coveredColumns + columnSpan; i++)
                    if (Spanned(i)) throw Invalid("A cell with colspan overlaps a cell that spans into its row.", offset);
                // Chrome paints a row or group background behind each cell box only, never in the
                // border-spacing between cells (chrome-ref c12 spacing-row-bg), so it shows only
                // through cells without their own: the same paint as giving those cells the background.
                if (box.BackgroundColor is null && (rowBackground ?? groupBackground) is { } inherited)
                    box = box with { BackgroundColor = inherited };
                box = Sized(box);
                cellHasElement = false;
                if (rowSpan == 1) Cell = new(style, box, offset, (short)columnSpan) { Column = (short)coveredColumns };
                else
                {
                    var spanning = new RowSpanningTableCell(style, box, offset, (short)columnSpan) { Column = (short)coveredColumns };
                    spanning.SetRowSpan(rowSpan == 0 ? int.MaxValue : rowSpan);
                    Cell = spanning;
                    if (spannedRows is null || spannedRows.Length < coveredColumns + columnSpan)
                        Array.Resize(ref spannedRows, Math.Max(Node.Columns.Count, coveredColumns + columnSpan));
                    var lastRow = rowSpan == 0 ? int.MaxValue : Node.Rows.Count - 1 + rowSpan;
                    for (var i = coveredColumns; i < coveredColumns + columnSpan; i++) spannedRows[i] = lastRow;
                }
                row!.Cells.Add(Cell);
                coveredColumns += columnSpan;
                SkipSpannedColumns();
                break;
        }
    }

    /// <summary>Records a td/th removed by display:none; the reader skips its subtree.</summary>
    internal void HiddenCell() => hiddenCells++;
    /// <summary>Where the start tags of the rows left out as display:none are collected, for the structure tree.</summary>
    internal List<int>? HiddenRows { get; init; }
    internal void HiddenRow(int offset)
    {
        removedHiddenRows = true;
        HiddenRows?.Add(offset);
    }

    internal void End(string name, int offset)
    {
        switch (name)
        {
            case "caption":
                Cell = null; break;
            case "colgroup":
                if (Node.Columns.Count == 0) throw Invalid("colgroup requires at least one explicit column.", offset);
                phase = Phase.AfterColumns; break;
            case "thead":
                EndGroup();
                if (phase == Phase.Header) sawHeader = true;
                phase = Phase.BetweenGroups; break;
            case "tbody":
                EndGroup();
                phase = Phase.BetweenGroups; break;
            case "tfoot":
                EndGroup();
                if (phase == Phase.Footer) sawFooter = true;
                phase = Phase.BetweenGroups; break;
            case "tr":
                if (hiddenCells > 0 && row!.Cells.Count == 0 && !rowCovered)
                {
                    // Every cell in the row is display:none, so the row has no boxes and leaves the grid.
                    if (row.IsHeader) headerRows--; else if (row.IsFooter) footerRows--; else bodyRows--;
                    Node.Rows.RemoveAt(Node.Rows.Count - 1);
                    removedHiddenRows = true;
                    row = null; rowFostered = false; hiddenCells = 0;
                    if (countingColumns && phase != Phase.BetweenGroups) { /* following visible rows set columns */ }
                    break;
                }
                if (row!.Cells.Count == 0 && !rowCovered && !rowFostered)
                {
                    EndEmptyRow(row, offset);
                    row = null;
                    break;
                }
                if (hiddenCells > 0 && row!.Cells.Count > 0)
                    throw new FactsPdfException("FPDF1201",
                        "A table row mixing display:none and visible cells is not supported: hiding a cell would shift the columns after it.", offset);
                if (countingColumns)
                {
                    // The first row of a table without colgroup sets its columns, all automatic.
                    // A row whose only content was foster-parented before the table has no cells;
                    // Chrome leaves an empty table that paints nothing, which the reader drops.
                    if (coveredColumns == 0)
                    {
                        if (!rowFostered) throw Invalid("The first table row must contain a cell.", offset);
                        countingColumns = false;
                        phase = Phase.BetweenGroups;
                        row = null;
                        rowFostered = false;
                        break;
                    }
                    for (var i = 0; i < coveredColumns; i++) Node.Columns.Add(new(null, row!.SourceOffset));
                    countingColumns = false;
                }
                if (coveredColumns > Node.Columns.Count)
                    throw Invalid("Every table row must cover the table's column count.", offset);
                var hadCells = row!.Cells.Count > 0 || rowCovered;
                // A short row is padded with anonymous empty cells, as Chrome's table model fills the
                // missing cells through the table's column count (colspan already counted).
                while (coveredColumns < Node.Columns.Count)
                {
                    var implicitCell = new TableCell(rowStyle ?? Node.Style, rowBox ?? BoxStyle.Initial, row.SourceOffset, 1) { Column = (short)coveredColumns };
                    implicitCell.Contents.Add(new TableCellText(new Paragraph(implicitCell.Style, implicitCell.SourceOffset)));
                    row.Cells.Add(implicitCell);
                    coveredColumns++;
                    SkipSpannedColumns();
                }
                if (!hadCells && !rowFostered)
                    throw Invalid("Every table row must cover the table's column count.", offset);
                row = null; rowFostered = false; break;
            case "td": case "th":
                if (!Node.Style.CollapseBorders && TableSpacing.HideEmptyCells(Cell!.Style) && IsEmpty(Cell))
                    HideEmptyCell();
                // Retain the legacy empty-text projection, but no phantom text
                // item for image-only cells or rich cells with actual items.
                if (Cell!.Contents.Count == 0)
                    Cell.Contents.Add(new TableCellText(new Paragraph(Cell.Style, Cell.SourceOffset)));
                Cell = null; break;
            case "table":
                if (phase != Phase.BetweenGroups || headerRows + bodyRows + footerRows == 0 && !removedHiddenRows)
                    throw Invalid("table requires an optional caption, an optional colgroup, then thead, tbody and tfoot row groups holding at least one row.", offset);
                if (emptyRow >= 0 && Node.Columns.Count > 0 && Node.Rows.TrueForAll(static candidate => candidate.Cells.Count == 0))
                    throw Invalid("A table with columns must have a cell.", emptyRow);
                if (headerRows + bodyRows + footerRows == 0 || Node.Columns.Count == 0)
                {
                    if (emptyRow >= 0 && (Node.BoxStyle.Height is not null || Node.BoxStyle.MinHeight is not null
                        || Bordered(Node.BoxStyle) || Node.BoxStyle.PaddingTop.Value > 0 || Node.BoxStyle.PaddingBottom.Value > 0))
                        throw Invalid("A table without cells is not supported with a height, padding or borders.", emptyRow);
                    EmptyTable = true;
                    break;
                }
                // A table of header rows alone has nothing to repeat them over: they are its rows.
                if (bodyRows + footerRows == 0)
                    for (var i = 0; i < Node.Rows.Count; i++) Node.Rows[i] = Node.Rows[i] with { IsHeader = false };
                if (emptyRow >= 0 && Node.Style.CollapseBorders && HasBorders())
                    throw Invalid("A table row without cells is not supported in a border-collapse:collapse table with borders.", emptyRow);
                OrderGroups();
                if (Node.Style.RightToLeft) Mirror();
                if (Node.Style.CollapseBorders) TableBorderCollapse.Apply(Node);
                break;
        }
    }

    // A row without cells is as high as its height, else nothing: with separated borders it still takes the
    // border-spacing after it, and otherwise it leaves no trace, so it is dropped (measured in Chrome 158
    // on 72 tables). It paints nothing, not even its background, and sets no column count.
    private void EndEmptyRow(TableRow empty, int offset)
    {
        if (emptyRow < 0) emptyRow = empty.SourceOffset;
        var separated = !Node.Style.CollapseBorders;
        if (!separated && Bordered(empty.Box))
            throw Invalid("A table row without cells is not supported in a border-collapse:collapse table with borders.", offset);
        if (empty.Box.Height is null && (!separated || TableSpacing.Vertical(Node) == 0))
        {
            if (empty.IsHeader) headerRows--; else if (empty.IsFooter) footerRows--; else bodyRows--;
            Node.Rows.RemoveAt(Node.Rows.Count - 1);
            removedHiddenRows = true;
            HiddenRows?.Add(empty.SourceOffset);
        }
        else if (!separated || empty.IsHeader || empty.IsFooter)
            throw Invalid("A table row without cells is not supported in a thead or tfoot with border-spacing, nor with a height in a border-collapse:collapse table.", offset);
    }

    private bool HasBorders()
    {
        if (Bordered(Node.BoxStyle)) return true;
        foreach (var row in Node.Rows)
        {
            if (Bordered(row.Box) || row.GroupBox is { } group && Bordered(group)) return true;
            foreach (var cell in row.Cells) if (Bordered(cell.BoxStyle)) return true;
        }
        return false;
    }

    private static bool Bordered(BoxStyle box) => box.BorderTop.EffectiveWidth > 0 || box.BorderRight.EffectiveWidth > 0
        || box.BorderBottom.EffectiveWidth > 0 || box.BorderLeft.EffectiveWidth > 0;

    // The columns of a right-to-left table run from the right: from here on the grid is the mirrored one, and
    // everything after it (column widths, spacing, borders, spans) works from the left as in any table. The cells
    // keep their source order, in which the page writes them: copied text and assistive technology follow it.
    private void Mirror()
    {
        Node.Columns.Reverse();
        foreach (var row in Node.Rows)
            for (var i = 0; i < row.Cells.Count; i++)
                row.Cells[i] = row.Cells[i] with { Column = (short)(Node.Columns.Count - row.Cells[i].Column - row.Cells[i].ColumnSpan) };
    }

    // The header rows come first and the footer rows last, as in a browser (CSS 2.1 section 17.2), whatever
    // the source order; every other row keeps its source order, and the rows of one group stay together.
    private void OrderGroups()
    {
        var rows = Node.Rows;
        var ordered = true;
        for (var i = 1; i < rows.Count && ordered; i++)
            ordered = Rank(rows[i - 1]) <= Rank(rows[i]);
        if (ordered) return;
        var sorted = new List<TableRow>(rows.Count);
        for (var rank = 0; rank < 3; rank++)
            foreach (var row in rows) if (Rank(row) == rank) sorted.Add(row);
        rows.Clear();
        rows.AddRange(sorted);
        static int Rank(TableRow row) => row.IsHeader ? 0 : row.IsFooter ? 2 : 1;
    }

    // Chrome's empty cell: no element child and no text but collapsible white space (a no-break space,
    // an empty span or a br is content; chrome-ref c12 empty-cells-hide-nbsp).
    private bool IsEmpty(TableCell cell)
    {
        if (cellHasElement) return false;
        foreach (var content in cell.Contents)
            if (content is not TableCellText text || TextLines.HasTextContent(text.Paragraph, CancellationToken.None)
                || text.Paragraph.Style.PreserveLineBreaks && HasNewline(text.Paragraph))
                return false;
        return true;

        static bool HasNewline(Paragraph paragraph)
        {
            foreach (var run in paragraph.Runs)
                if (run.IsBreak || run.Text.Contains('\n')) return true;
            return false;
        }
    }

    // empty-cells:hide in the separated model: the empty cell paints neither its background nor its
    // borders, which keep their width; a row or group background is still painted behind it, over
    // its whole border box (chrome-ref c12 empty-cells-hide).
    private void HideEmptyCell()
    {
        var cell = Cell!;
        var box = cell.BoxStyle;
        var hidden = box with
        {
            BackgroundColor = rowBackground ?? groupBackground,
            BorderTop = Unpainted(box.BorderTop), BorderRight = Unpainted(box.BorderRight),
            BorderBottom = Unpainted(box.BorderBottom), BorderLeft = Unpainted(box.BorderLeft)
        };
        var replacement = cell with { BoxStyle = hidden };
        row!.Cells[^1] = replacement;
        Cell = replacement;

        static BorderEdge Unpainted(BorderEdge edge) => edge.EffectiveWidth > 0 ? edge with { Transparent = true } : edge;
    }

    // A cell spans no further than its row group; one left with a single row is an ordinary cell.
    private void EndGroup()
    {
        if (spannedRows is null) return;
        spannedRows = null;
        for (var i = groupStart; i < Node.Rows.Count; i++)
            foreach (var cell in Node.Rows[i].Cells)
                if (cell is RowSpanningTableCell spanning)
                {
                    spanning.SetRowSpan(Math.Min(spanning.RowSpan, Node.Rows.Count - i));
                    Node.HasRowSpans |= spanning.RowSpan > 1;
                }
    }

    private void OpenGroup(TextStyle style, BoxStyle box)
    {
        groupStart = Node.Rows.Count;
        groupBackground = box.BackgroundColor;
        groupBox = box;
        groupColor = style.Color;
        groupIndex++;
    }

    private static FactsPdfException Invalid(string message, int offset) => new("FPDF1101", message, offset);
}
