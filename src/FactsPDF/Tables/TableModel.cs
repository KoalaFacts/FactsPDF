namespace FactsPDF;

// A table is one indivisible leaf in ordinary block traversal. Structural
// ancestry remains available to CSS while parsing, not as paginatable boxes.
internal sealed record TableNode(TextStyle Style, BoxStyle BoxStyle, int SourceOffset) : BlockChild
{
    internal List<TableColumn> Columns { get; } = [];
    internal List<TableRow> Rows { get; } = [];
    /// <summary>The optional caption, laid out above the table at its width.</summary>
    internal TableCell? Caption { get; set; }
    /// <summary>The border-box width a flex or grid container has given the table as its item; a
    /// copy of the node carries it into the item's own layout, ignoring width, min-width and max-width.</summary>
    internal double? FixedOuterWidth { get; init; }
    /// <summary>The border-box height a flex or grid container stretches the table item to; its body
    /// rows take the extra height as they do for the table's own height (see TableLayout).</summary>
    internal double? StretchHeight { get; init; }
    /// <summary>The resolved borders of a border-collapse:collapse table (null when separated).</summary>
    internal TableBorderGrid? Collapsed { get; set; }
    /// <summary>The box the table lays out and paints with: its own, or in the collapsing model
    /// no padding and half its outer collapsed borders, which paint nothing themselves.</summary>
    internal BoxStyle LayoutBox => Collapsed?.TableBox ?? BoxStyle;
    /// <summary>The footer group (the first tfoot) has display:table-row-group: its rows are laid out
    /// once after the body rows instead of repeating at the foot of every page fragment.</summary>
    internal bool FooterRowGroup { get; set; }
    /// <summary>Whether a cell spans rows (rowspan, limited to its row group).</summary>
    internal bool HasRowSpans { get; set; }
    /// <summary>The row heights last computed for the spanning cells and the width they were computed for,
    /// so that measuring a table again, as an enclosing table does, does not repeat the extra pass.</summary>
    internal (double Width, TableRowSizes Sizes)? RowSpanSizes { get; set; }
    /// <summary>Whether position:relative without an effect on the layout may have been left out in the table's cells,
    /// where it still changes the paint order (<see cref="CollapsedPaintOrder"/>).</summary>
    internal bool IgnoresPositions { get; set; }
    /// <summary>The boxes the table is laid out as instead, once it could not stay whole on a page (TableAsBlocks).</summary>
    internal BlockNode? AsBlocks { get; set; }

    /// <summary>The table's used content width and column widths from its last layout, for <see cref="TableAsBlocks"/>.</summary>
    internal (double Width, double[] Tracks)? Used { get; set; }
}

internal sealed record TableColumn(CssLength? Width, int SourceOffset);
internal sealed record TableRow(bool IsHeader, int SourceOffset, bool AvoidBreakInside = false)
{
    // break-before/break-after:page on the tr: a forced break between rows.
    // A forced break on one of the row's cells is the row's too, as in Chrome.
    internal bool BreakBefore { get; set; }
    internal bool BreakAfter { get; set; }
    // A column break or avoid-column value on the row or one of its cells.
    internal bool ColumnBreak { get; set; }
    // break-before/break-after:avoid on the tr or on one of its cells, whose breaks are the row's.
    internal bool AvoidBefore { get; set; }
    internal bool AvoidAfter { get; set; }
    internal List<TableCell> Cells { get; } = [];
    // The row's and its row group's own box and text colour; only collapsed borders read them.
    internal BoxStyle Box { get; init; } = BoxStyle.Initial;
    internal Rgb Color { get; init; }
    internal int Group { get; init; }
    internal BoxStyle GroupBox { get; init; } = BoxStyle.Initial;
    internal Rgb GroupColor { get; init; }
    // A tfoot row: laid out like a body row after the tbody rows, but a stretched table keeps its height.
    internal bool IsFooter { get; init; }
}
internal abstract record TableCellContent;
internal record TableCellText(Paragraph Paragraph) : TableCellContent
{
    /// <summary>The box of a cell paragraph with its own padding, else null.</summary>
    internal BoxStyle? Padding => (this as PaddedTableCellText)?.Box;
}
/// <summary>A cell paragraph with padding: the one box property a flat cell paragraph keeps. A subclass, so
/// the usual unpadded paragraph costs no extra field per cell.</summary>
internal sealed record PaddedTableCellText(Paragraph Paragraph, BoxStyle Box) : TableCellText(Paragraph);
internal sealed record TableCellImage(ImageNode Image) : TableCellContent;
/// <summary>A list, panel, heading, pre, description list, rule or nested table in a cell: block content
/// laid out as one fragment (a formatting-context root).</summary>
internal sealed record TableCellBlock(BlockNode Node) : TableCellContent;
// The column numbers are shorts (TableMarkup.MaxColumns is 1000) so that Column adds nothing to a cell's size.
internal record TableCell(TextStyle Style, BoxStyle BoxStyle, int SourceOffset, short ColumnSpan)
{
    /// <summary>The cell's first column in the table grid.</summary>
    internal short Column { get; init; }
    /// <summary>How many rows of its row group the cell covers.</summary>
    internal virtual int RowSpan => 1;

    private TableCellContents contents;

    // Stored in the cell itself instead of a separate List object and array per cell; Contents
    // returns the list by reference so Add grows this cell's copy.
    internal ref TableCellContents Contents => ref contents;
}

/// <summary>A cell with a rowspan attribute. A subclass, so the usual cell costs no extra field.</summary>
internal sealed record RowSpanningTableCell(TextStyle Style, BoxStyle BoxStyle, int SourceOffset, short ColumnSpan)
    : TableCell(Style, BoxStyle, SourceOffset, ColumnSpan)
{
    private int rowSpan;
    internal override int RowSpan => rowSpan;
    /// <summary>Sets the covered rows, limited to the row group's when the group ends.</summary>
    internal void SetRowSpan(int rows) => rowSpan = rows;
}

/// <summary>A table cell's growable content list, stored inline in its <see cref="TableCell"/>.</summary>
/// <remarks>
/// A lone item (the usual text or image cell) is kept in the list's own slot; only a second item
/// allocates an array (2, then doubling), so a one-item cell allocates no list and no array.
/// </remarks>
internal struct TableCellContents : IReadOnlyList<TableCellContent>
{
    // null (no items), the single TableCellContent, or a TableCellContent[] holding every item.
    private object? items;
    private int count;

    public readonly int Count => count;

    /// <summary>How many items fit before the list grows (0 before the first item, 1 for the inline slot).</summary>
    public readonly int Capacity => items is TableCellContent[] array ? array.Length : items is null ? 0 : 1;

    public readonly TableCellContent this[int index]
        => (uint)index < (uint)count ? At(items, index) : throw new ArgumentOutOfRangeException(nameof(index));

    private static TableCellContent At(object? items, int index)
        => items is TableCellContent[] array ? array[index] : (TableCellContent)items!;

    internal void Add(TableCellContent content)
    {
        if (items is TableCellContent[] array)
        {
            if (count == array.Length) Array.Resize(ref array, checked(array.Length * 2));
            array[count++] = content;
            items = array;
        }
        else if (count == 0)
        {
            items = content;
            count = 1;
        }
        else
        {
            items = new TableCellContent[] { (TableCellContent)items!, content };
            count = 2;
        }
    }

    /// <summary>Removes the last item, which must exist.</summary>
    internal void RemoveLast()
    {
        if (count == 0) throw new InvalidOperationException("The cell content list is empty.");
        if (items is TableCellContent[] array) array[count - 1] = null!;
        else items = null;
        count--;
    }

    public readonly Enumerator GetEnumerator() => new(items, count);
    readonly IEnumerator<TableCellContent> IEnumerable<TableCellContent>.GetEnumerator() => GetEnumerator();
    readonly System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    internal struct Enumerator(object? items, int count) : IEnumerator<TableCellContent>
    {
        private int index = -1;
        public readonly TableCellContent Current => At(items, index);
        readonly object System.Collections.IEnumerator.Current => Current;
        public bool MoveNext() => ++index < count;
        public void Reset() => index = -1;
        public readonly void Dispose() { }
    }
}
