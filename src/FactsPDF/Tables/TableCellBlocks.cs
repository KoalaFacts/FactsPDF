namespace FactsPDF;

/// <summary>
/// Table cells that hold block content: a list, a panel (div, section, blockquote, ...), a heading, pre,
/// a description list, a rule or a nested table. A cell is a formatting-context root, so its content is laid out as
/// one block-flow fragment at the cell's content width on one page: markers, list and item margins
/// (collapsing among the cell's own blocks but never out of the cell), flex items, paragraphs and
/// images then follow the ordinary block layout, and the fragment's height is the cell content's.
/// </summary>
internal static class TableCellBlocks
{
    internal static bool Has(TableCell cell)
    {
        foreach (var content in cell.Contents)
            if (content is TableCellBlock) return true;
        return false;
    }

    internal static bool Has(TableRow row)
    {
        foreach (var cell in row.Cells)
            if (Has(cell)) return true;
        return false;
    }

    /// <param name="Page">The fragment's output: coordinates relative to the cell content's top left, PDF y relative to <paramref name="PageHeight"/>.</param>
    /// <param name="PageHeight">The fragment's page height, which its text baselines and disc centres are relative to.</param>
    /// <param name="Height">The cell content's height, trailing margins of the last block included.</param>
    internal sealed record Measured(LayoutPage Page, double PageHeight, double Height);

    // A table is measured up to three times at one width (for its natural row heights, for a repeated footer
    // and to place its rows), and each time measures its cells. A cell that holds a table would measure that
    // one three times in turn, and so on for each level of nesting, so a cell keeps its last result: the
    // output depends only on the cell, the width and the page height, and is only read by the table.
    // The font cache is one object for a whole layout, so it tells one layout of a tree from the next.
    private sealed record Kept(double ContentWidth, double PageHeight, bool Quirks, object Layout, Measured Result);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<TableCell, Kept> Last = new();

    /// <summary>How many cell fragments this thread has laid out, for the tests that bound the work.</summary>
    [ThreadStatic] internal static int FragmentsLaidOut;

    internal static Measured Measure(TableCell cell, double contentWidth, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
    {
        if (Last.TryGetValue(cell, out var kept) && kept.ContentWidth == contentWidth && kept.PageHeight == options.ContentHeight
            && kept.Quirks == options.QuirksMode && ReferenceEquals(kept.Layout, resolved))
            return kept.Result;
        FragmentsLaidOut++;
        var result = MeasureFresh(cell, contentWidth, options, resolved, cancellation);
        Last.AddOrUpdate(cell, new(contentWidth, options.ContentHeight, options.QuirksMode, resolved, result));
        return result;
    }

    private static Measured MeasureFresh(TableCell cell, double contentWidth, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
    {
        // The wrapper is the fragment's formatting-context root, so the cell's blocks collapse their
        // margins with each other like siblings but not through the cell's edges.
        var root = new BlockNode("div", cell.Style, BoxStyle.Initial, cell.SourceOffset);
        foreach (var content in cell.Contents)
        {
            cancellation.ThrowIfCancellationRequested();
            switch (content)
            {
                case TableCellBlock block:
                    root.Add(block.Node);
                    break;
                case TableCellImage image:
                    // A flat cell aligns its images by the cell's text-align; a block fragment does not.
                    if (cell.Style.Alignment != TextAlignment.Left)
                        throw new FactsPdfException("FPDF1201",
                            "An image in a table cell that also holds block content is supported only with left-aligned text.",
                            image.Image.SourceOffset);
                    root.Add(image.Image);
                    break;
                case TableCellText { Padding: { } padding } padded:
                {
                    var box = new BlockNode("p", padded.Paragraph.Style, padding, padded.Paragraph.SourceOffset);
                    box.Add(padded.Paragraph);
                    root.Add(box);
                    break;
                }
                case TableCellText text:
                    root.Add(text.Paragraph);
                    break;
                default:
                    throw new InvalidOperationException("Unexpected table cell content.");
            }
        }
        var fragment = new DocumentRoot { HasLists = true };
        fragment.Children.Add(root);
        var usableHeight = options.ContentHeight;
        var fragmentOptions = options with
        {
            PageWidth = contentWidth,
            PageHeight = usableHeight,
            Margin = 0,
            SideMargins = null,
            MaxPages = 1,
            // Charged once the cell is placed, by the table.
            MaxDisplayCommands = int.MaxValue,
        };
        var end = new FragmentEnd { QuirkContainer = options.QuirksMode };
        List<LayoutPage> pages;
        try
        {
            pages = TextLayout.LayoutFragment(fragment, fragmentOptions, resolved, new LayoutBudget(), end, cancellation);
        }
        catch (FactsPdfException error) when (error.Code == "FPDF1303")
        {
            throw TableAsBlocks.Liftable(new FactsPdfException("FPDF1302",
                "A table cell with block content (a list, panel, heading, rule or nested table) is taller than the usable page height; such cells are not split across pages.",
                cell.SourceOffset));
        }
        if (pages[0].Effects.Exists(region => region.HoldsItems))
            throw new FactsPdfException("FPDF1201",
                "Flex items, grid items or floats that overlap one another inside a table cell are not supported. Give the content room, or clip it with overflow:hidden.", cell.SourceOffset);
        return new(pages[0], usableHeight, Math.Max(0, end.RootBlockEnd));
    }

    /// <summary>The display commands of a fragment's output, counted like <see cref="FlexLayout"/> lines.</summary>
    internal static int Commands(LayoutPage page)
    {
        var commands = page.Discs.Count + page.Images.Count;
        foreach (var run in page.Runs)
            commands += 1 + TextDecorationCommands.Count(run.Style.Decoration) + (run.Style.LinkUri is null ? 0 : 1);
        foreach (var box in page.PaintBoxes) commands += box.CommandCount;
        return commands;
    }
}
