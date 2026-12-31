namespace FactsPDF;

/// <summary>Asks for the document to be laid out again after a table was marked to be laid out as blocks.</summary>
internal sealed class TableRelayout : Exception;

/// <summary>
/// A one-column table whose cells hold block content and which cannot stay whole on a page: the wrapper table
/// of an e-mail style template, with the whole document in one cell. Chrome splits such a table between pages
/// like nested boxes, so it is laid out as them: the table as a box at the table's width, each cell as a box
/// with the cell's padding and background inside it.
/// </summary>
/// <remarks>
/// Only a table that boxes reproduce exactly is taken: a width of its own, no borders, border-spacing, caption,
/// header or footer rows, heights or clipping, and cells whose first and last content has no margin that a cell
/// would keep inside and a box would let out.
/// </remarks>
internal static class TableAsBlocks
{
    private const string Marker = "FactsPDF.TableAsBlocks";

    /// <summary>Marks a refusal that laying the table out as blocks would lift.</summary>
    internal static FactsPdfException Liftable(FactsPdfException error)
    {
        error.Data[Marker] = true;
        return error;
    }

    /// <summary>Marks the table and asks for a new layout when the refusal is one that blocks lift and the
    /// table is one that blocks reproduce; otherwise returns and the refusal stands.</summary>
    internal static void Request(FactsPdfException error, TableNode table, PdfOptions options)
    {
        if (error.Data.Contains(Marker)) Request(table, options);
    }

    /// <summary>Marks the table and asks for a new layout when it is one that blocks reproduce; otherwise returns.</summary>
    internal static void Request(TableNode table, PdfOptions options)
    {
        if (table.AsBlocks is not null || options.QuirksMode || Build(table) is not { } blocks) return;
        table.AsBlocks = blocks;
        throw new TableRelayout();
    }

    private static BlockNode? Build(TableNode table)
    {
        var box = table.BoxStyle;
        if (table.Caption is not null || table.HasRowSpans || table.Columns.Count != 1 || table.Rows.Count == 0
            || table.FixedOuterWidth is not null || table.StretchHeight is not null
            || box.Width is null || !Plain(box) || box.Floats != FloatRole.None || box.Flex != FlexStyle.Initial
            || !Zero(box.PaddingTop) || !Zero(box.PaddingBottom) || !Zero(box.PaddingLeft) || !Zero(box.PaddingRight)
            || TableSpacing.Horizontal(table) != 0 || TableSpacing.Vertical(table) != 0)
            return null;
        var root = new BlockNode("div", table.Style, box, table.SourceOffset);
        foreach (var row in table.Rows)
        {
            if (row.IsHeader || row.IsFooter || row.Cells.Count != 1 || row.BreakBefore || row.BreakAfter || row.AvoidBreakInside
                || !Plain(row.Box) || row.Box.HasLayoutPaint || !Plain(row.GroupBox) || row.GroupBox.HasLayoutPaint)
                return null;
            var cell = row.Cells[0];
            if (!TableCellBlocks.Has(cell) || !Plain(cell.BoxStyle) || cell.BoxStyle.MinHeight is not null) return null;
            var inner = new BlockNode("div", cell.Style, cell.BoxStyle with { Width = null, MinWidth = null, MaxWidth = null }, cell.SourceOffset);
            foreach (var content in cell.Contents)
            {
                switch (content)
                {
                    case TableCellBlock block: inner.Add(block.Node); break;
                    case TableCellText { Padding: null } text: inner.Add(text.Paragraph); break;
                    default: return null;
                }
            }
            if (!KeepsMargin(inner, first: true) || !KeepsMargin(inner, first: false)) return null;
            root.Add(inner);
        }
        return root;
    }

    // No border, height, clip or image: the parts a table, row or cell would lay out or paint differently from a box.
    private static bool Plain(BoxStyle box) => !box.HasBorder && box.Height is null && box.MaxHeight is null
        && !box.ClipsX && !box.ClipsY && !box.HasBackgroundImage && !box.DisplayNone;

    private static bool Zero(CssLength length) => length is { IsPercent: false, Value: 0 };

    // A cell keeps the margins of its content inside; a box lets the margin of its first or last content out
    // unless a padding stands between them. So down that edge every box must have no margin until one has a padding.
    private static bool KeepsMargin(BlockNode box, bool first)
    {
        while (true)
        {
            if (!Zero(first ? box.BoxStyle.PaddingTop : box.BoxStyle.PaddingBottom)
                || (first ? box.BoxStyle.BorderTop : box.BoxStyle.BorderBottom).EffectiveWidth > 0) return true;
            if (box.Count == 0) return false;
            switch (box[first ? 0 : box.Count - 1])
            {
                case BlockNode child when child.GetType() == typeof(BlockNode):
                    if (!Zero(first ? child.BoxStyle.MarginTop : child.BoxStyle.MarginBottom)
                        || child.BoxStyle.Floats != FloatRole.None) return false;
                    box = child;
                    break;
                case TableNode table:
                    return Zero(first ? table.BoxStyle.MarginTop : table.BoxStyle.MarginBottom) && table.Caption is null;
                case Paragraph paragraph:
                    return (first ? paragraph.Style.MarginBefore : paragraph.Style.MarginAfter) == 0
                        && (first ? paragraph.Style.PercentMarginBefore : paragraph.Style.PercentMarginAfter) is null;
                default:
                    return false;
            }
        }
    }
}
