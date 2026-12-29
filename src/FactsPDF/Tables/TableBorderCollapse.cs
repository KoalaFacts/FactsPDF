namespace FactsPDF;

/// <summary>One resolved border segment of a collapsed-border table; a zero width paints nothing.</summary>
internal readonly record struct CollapsedEdge(double Width, BorderPattern Pattern, Rgb Color, bool Transparent)
{
    internal bool Paints => Width > 0 && !Transparent;
}

/// <summary>
/// The resolved borders of a <c>border-collapse:collapse</c> table: one segment per column on each
/// of the rows + 1 horizontal grid lines and one per row on each of the columns + 1 vertical lines.
/// A vertical line inside a spanning cell has no segment.
/// </summary>
internal sealed class TableBorderGrid
{
    private readonly CollapsedEdge[] horizontal;
    private readonly CollapsedEdge[] vertical;

    internal TableBorderGrid(int rows, int columns, BoxStyle tableBox)
    {
        Rows = rows;
        Columns = columns;
        TableBox = tableBox;
        horizontal = new CollapsedEdge[(rows + 1) * columns];
        vertical = new CollapsedEdge[rows * (columns + 1)];
    }

    internal int Rows { get; }
    internal int Columns { get; }
    internal BoxStyle TableBox { get; }

    /// <summary>The segment of horizontal grid line <paramref name="line"/> (0 = table top) over <paramref name="column"/>.</summary>
    internal ref CollapsedEdge Horizontal(int line, int column) => ref horizontal[line * Columns + column];

    /// <summary>The segment of vertical grid line <paramref name="line"/> (0 = table left) beside <paramref name="row"/>.</summary>
    internal ref CollapsedEdge Vertical(int row, int line) => ref vertical[row * (Columns + 1) + line];
}

/// <summary>
/// The CSS 2.1 collapsing border model (§17.6.2) as Chrome implements it, for cells, rows, row
/// groups and the table (column and column group borders are not accepted).
/// </summary>
/// <remarks>
/// <para>
/// Every grid edge takes the winning border of the boxes that share it: <c>hidden</c> suppresses
/// every other border; <c>none</c> loses to everything; otherwise the wider border wins, then the
/// style (solid, dashed, dotted; double, groove, ridge, inset and outset fail <c>FPDF1201</c>); a remaining tie goes to the cell over the row, the row group and
/// the table, and between two cells (or rows, or groups) to the one further left or further up.
/// </para>
/// <para>
/// Each cell lays out with half of each winning edge as its border (the widest segment along a
/// spanning cell's edge), and the table with no padding and half the widest outer edge on each
/// side, exactly as Chrome sizes collapsed tables. Those layout borders paint nothing: the winning
/// segments are painted centred on the grid lines by <see cref="TableLayout"/>.
/// </para>
/// </remarks>
internal static class TableBorderCollapse
{
    private const double OnePixel = 0.75;

    private struct Candidate
    {
        internal bool Present, Hidden, Transparent;
        internal double Width;
        internal BorderPattern Pattern;
        internal Rgb Color;
        // The authored style, which ranks the border; Pattern is what is painted.
        internal BorderPattern Ranked;
    }

    /// <summary>Resolves the table's borders, sets <see cref="TableNode.Collapsed"/> and gives every
    /// cell its half-width layout borders.</summary>
    internal static void Apply(TableNode table)
    {
        var rows = table.Rows;
        var rowCount = rows.Count;
        var columns = table.Columns.Count;
        var horizontal = new Candidate[(rowCount + 1) * columns];
        var vertical = new Candidate[rowCount * (columns + 1)];
        int H(int line, int column) => line * columns + column;
        int V(int row, int line) => row * (columns + 1) + line;

        // Cells first, in source order: a tie keeps the earlier (further up, or nearer the start) border.
        for (var r = 0; r < rowCount; r++)
        {
            var rowCells = rows[r].Cells;
            for (var i = 0; i < rowCells.Count; i++)
            {
                // The cells of a right-to-left table stand mirrored (TableMarkup.Mirror): its first one is the last.
                var cell = rowCells[table.Style.RightToLeft ? rowCells.Count - 1 - i : i];
                int column = cell.Column;
                var end = r + cell.RowSpan;
                var box = cell.BoxStyle;
                var color = cell.Style.Color;
                for (var c = column; c < column + cell.ColumnSpan; c++)
                {
                    Offer(horizontal, H(r, c), box.BorderTop, color, table.SourceOffset);
                    Offer(horizontal, H(end, c), box.BorderBottom, color, table.SourceOffset);
                }
                for (var line = r; line < end; line++)
                {
                    Offer(vertical, V(line, column), box.BorderLeft, color, table.SourceOffset);
                    Offer(vertical, V(line, column + cell.ColumnSpan), box.BorderRight, color, table.SourceOffset);
                }
            }
        }
        for (var r = 0; r < rowCount; r++)
        {
            var row = rows[r];
            for (var c = 0; c < columns; c++)
            {
                Offer(horizontal, H(r, c), row.Box.BorderTop, row.Color, table.SourceOffset);
                Offer(horizontal, H(r + 1, c), row.Box.BorderBottom, row.Color, table.SourceOffset);
            }
            Offer(vertical, V(r, 0), row.Box.BorderLeft, row.Color, table.SourceOffset);
            Offer(vertical, V(r, columns), row.Box.BorderRight, row.Color, table.SourceOffset);
        }
        for (var r = 0; r < rowCount; r++)
        {
            var row = rows[r];
            var first = r == 0 || rows[r - 1].Group != row.Group;
            var last = r == rowCount - 1 || rows[r + 1].Group != row.Group;
            for (var c = 0; c < columns; c++)
            {
                if (first) Offer(horizontal, H(r, c), row.GroupBox.BorderTop, row.GroupColor, table.SourceOffset);
                if (last) Offer(horizontal, H(r + 1, c), row.GroupBox.BorderBottom, row.GroupColor, table.SourceOffset);
            }
            Offer(vertical, V(r, 0), row.GroupBox.BorderLeft, row.GroupColor, table.SourceOffset);
            Offer(vertical, V(r, columns), row.GroupBox.BorderRight, row.GroupColor, table.SourceOffset);
        }
        var tableBox = table.BoxStyle;
        var tableColor = table.Style.Color;
        for (var c = 0; c < columns; c++)
        {
            Offer(horizontal, H(0, c), tableBox.BorderTop, tableColor, table.SourceOffset);
            Offer(horizontal, H(rowCount, c), tableBox.BorderBottom, tableColor, table.SourceOffset);
        }
        for (var r = 0; r < rowCount; r++)
        {
            Offer(vertical, V(r, 0), tableBox.BorderLeft, tableColor, table.SourceOffset);
            Offer(vertical, V(r, columns), tableBox.BorderRight, tableColor, table.SourceOffset);
        }

        // No row or row group border shows inside a cell that spans rows.
        if (table.HasRowSpans)
            for (var r = 0; r < rowCount; r++)
                foreach (var cell in rows[r].Cells)
                    for (var line = r + 1; line < r + cell.RowSpan; line++)
                        Array.Clear(horizontal, H(line, cell.Column), cell.ColumnSpan);

        // The table's layout border is half the widest outer segment on each side.
        double top = 0, right = 0, bottom = 0, left = 0;
        for (var c = 0; c < columns; c++)
        {
            top = Math.Max(top, Width(horizontal[H(0, c)]));
            bottom = Math.Max(bottom, Width(horizontal[H(rowCount, c)]));
        }
        for (var r = 0; r < rowCount; r++)
        {
            left = Math.Max(left, Width(vertical[V(r, 0)]));
            right = Math.Max(right, Width(vertical[V(r, columns)]));
        }
        var layoutBox = tableBox with
        {
            PaddingTop = default, PaddingRight = default, PaddingBottom = default, PaddingLeft = default,
            BorderTop = Layout(top / 2), BorderRight = Layout(right / 2),
            BorderBottom = Layout(bottom / 2), BorderLeft = Layout(left / 2)
        };
        var grid = new TableBorderGrid(rowCount, columns, layoutBox);
        for (var line = 0; line <= rowCount; line++)
            for (var c = 0; c < columns; c++)
                grid.Horizontal(line, c) = Resolved(horizontal[H(line, c)]);
        for (var r = 0; r < rowCount; r++)
            for (var line = 0; line <= columns; line++)
                grid.Vertical(r, line) = Resolved(vertical[V(r, line)]);

        for (var r = 0; r < rowCount; r++)
        {
            var cells = rows[r].Cells;
            for (var i = 0; i < cells.Count; i++)
            {
                var cell = cells[i];
                int column = cell.Column;
                double cellTop = 0, cellBottom = 0, cellLeft = 0, cellRight = 0;
                for (var c = column; c < column + cell.ColumnSpan; c++)
                {
                    cellTop = Math.Max(cellTop, grid.Horizontal(r, c).Width);
                    cellBottom = Math.Max(cellBottom, grid.Horizontal(r + cell.RowSpan, c).Width);
                }
                for (var line = r; line < r + cell.RowSpan; line++)
                {
                    cellLeft = Math.Max(cellLeft, grid.Vertical(line, column).Width);
                    cellRight = Math.Max(cellRight, grid.Vertical(line, column + cell.ColumnSpan).Width);
                }
                cells[i] = cell with
                {
                    BoxStyle = cell.BoxStyle with
                    {
                        BorderTop = Layout(cellTop / 2),
                        BorderBottom = Layout(cellBottom / 2),
                        BorderLeft = Layout(cellLeft / 2),
                        BorderRight = Layout(cellRight / 2)
                    }
                };
            }
        }
        table.Collapsed = grid;
    }

    // A layout-only border: it takes its width in layout and paints nothing.
    private static BorderEdge Layout(double width) => new(width, width > 0, null) { Transparent = true };

    private static double Width(Candidate candidate) => candidate.Present && !candidate.Hidden ? candidate.Width : 0;

    private static CollapsedEdge Resolved(Candidate candidate) => candidate.Present && !candidate.Hidden
        ? new(candidate.Width, candidate.Pattern, candidate.Color, candidate.Transparent)
        : default;

    private static int Rank(BorderPattern pattern) => pattern switch
    {
        BorderPattern.Double => 4,
        BorderPattern.Solid => 3,
        BorderPattern.Dashed => 2,
        BorderPattern.Dotted => 1,
        _ => 0
    } * 8 + pattern switch
    {
        // In a collapsed table inset is ridge and outset is groove.
        BorderPattern.Ridge or BorderPattern.Inset => 2,
        BorderPattern.Outset or BorderPattern.Groove => 1,
        _ => 0
    };

    private static void Offer(Candidate[] slots, int index, BorderEdge edge, Rgb owner, int tableOffset)
    {
        Candidate next;
        if (edge.Hidden) next = new() { Present = true, Hidden = true };
        // none (and a zero width) has the lowest priority: it never replaces another border.
        else if (!edge.Solid || edge.Width <= 0) return;
        // Chrome ranks double above solid, and below dotted first ridge and inset, then groove and
        // outset. Double is painted by the ordinary band painter centred on the grid line. A 3-D
        // pattern one pixel wide has no room for two tones and Chrome paints it solid in the border
        // colour (a table with border="1"); a wider one still fails.
        else if (edge.Banded && edge.Pattern != BorderPattern.Double && edge.Width > OnePixel + 1e-6)
            throw new FactsPdfException("FPDF1201",
                "groove, ridge, inset and outset borders wider than 1px are not supported in a border-collapse:collapse table.", tableOffset);
        else next = new()
        {
            Present = true, Width = edge.Width, Ranked = edge.Pattern,
            Pattern = edge.Banded && edge.Pattern != BorderPattern.Double ? BorderPattern.Solid : edge.Pattern,
            Color = edge.Color ?? owner, Transparent = edge.Transparent
        };
        ref var current = ref slots[index];
        if (!current.Present || next.Hidden && !current.Hidden) { current = next; return; }
        if (current.Hidden) return;
        if (next.Width > current.Width || next.Width == current.Width && Rank(next.Ranked) > Rank(current.Ranked))
            current = next;
    }
}
