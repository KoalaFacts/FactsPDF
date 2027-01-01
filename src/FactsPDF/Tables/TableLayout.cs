using static FactsPDF.TextLines;

namespace FactsPDF;

internal sealed record MeasuredTable(double Width, double Height,
    List<PlacedText> Runs, List<PaintedBox> PaintBoxes, List<PlacedImage> Images,
    List<MeasuredTableRow> Rows, double Top, double Bottom)
{
    /// <summary>The caption's height above the table box (0 without a caption). Its runs are the
    /// first <see cref="CaptionRunCount"/> runs and its box, if painted, the first paint box.</summary>
    internal double CaptionHeight { get; init; }
    internal int CaptionRunCount { get; init; }
    internal int CaptionBoxCount { get; init; }
    /// <summary>Collapsed borders: the full painted segments of every horizontal grid line, in
    /// table coordinates (null for separated borders). A fragment break paints half of a line.</summary>
    internal List<PaintedBox>[]? CollapsedLines { get; init; }
    /// <summary>The list markers of cells that hold a list, in table coordinates like the runs (null
    /// without any); a row's markers are those whose centre lies inside the row.</summary>
    internal List<PlacedDisc>? Discs { get; init; }
    /// <summary>The clip regions of cells with overflow and of the boxes inside cells, in table coordinates with
    /// index ranges into this table's runs, markers and images (null without any). A row's regions are in
    /// <see cref="RowClips"/>.</summary>
    internal List<ClipRegion>? Clips { get; init; }
    internal Dictionary<MeasuredTableRow, TableRowClips>? RowClips { get; init; }
    /// <summary>The vertical border-spacing above every row and above the table's bottom padding (0 when
    /// collapsed). A row's <see cref="MeasuredTableRow.Top"/> is below its spacing; the spacing of the
    /// first row placed on a continuation fragment is dropped, as in Chrome (chrome-ref c12 spacing-long).</summary>
    internal double Spacing { get; init; }
    /// <summary>The header rows at the start of <see cref="Rows"/>, repeated at the top of every fragment.</summary>
    internal int HeaderRows { get; init; }
    /// <summary>The footer rows at the end of <see cref="Rows"/> repeated at the foot of every fragment (0
    /// when the table has no repeating footer: its footer rows, if any, are then ordinary last rows).</summary>
    internal int FooterRows { get; init; }
    /// <summary>The height of a caption-side:bottom caption below the table box (0 without one). Its runs
    /// are the first <see cref="CaptionRunCount"/> runs and its box the first paint box, below the table.</summary>
    internal double CaptionBelowHeight { get; init; }
    /// <summary>The cells that span rows, in source order (null without any).</summary>
    internal List<MeasuredRowSpan>? RowSpans { get; init; }
    /// <summary>With <see cref="RowSpans"/>, where in each row's paint boxes those of its cells' content start,
    /// after the cell boxes and collapsed lines.</summary>
    internal int[]? ContentBoxStarts { get; init; }
    /// <summary>The first paint box is the whole table's, which the box ranges of the rows do not count.</summary>
    internal bool HasTableBox { get; init; }
    /// <summary>The first row after the header rows.</summary>
    internal int BodyStart => HeaderRows;
    /// <summary>The end of the rows paginated as body rows (the repeating footer rows follow).</summary>
    internal int BodyEnd => Rows.Count - FooterRows;

    /// <summary>The repeated header's height on a fragment: every header row with its spacing, less the
    /// first row's spacing on a continuation fragment.</summary>
    internal double HeaderHeight(bool first)
    {
        var height = 0d;
        for (var i = 0; i < HeaderRows; i++) height += Spacing + Rows[i].Height;
        return HeaderRows > 0 && !first ? height - Spacing : height;
    }

    /// <summary>The repeating footer's height on a fragment: every footer row with its spacing.</summary>
    internal double FooterHeight
    {
        get
        {
            var height = 0d;
            for (var i = BodyEnd; i < Rows.Count; i++) height += Spacing + Rows[i].Height;
            return height;
        }
    }
}

/// <summary>A row that a height makes taller than its content. Where the page ends inside it and the content
/// fits the room left, Chrome cuts the row there: the first piece is as tall as the room, with each cell's
/// content aligned in it, and the rest of the height follows empty on the next page.</summary>
/// <param name="Free">The height above the tallest cell's own.</param>
/// <param name="Blocked">The row cannot be laid out in two pieces here (collapsed borders, block content,
/// a cell spanning rows, clipped content).</param>
/// <param name="Natural">Each cell's own height, with its padding and border.</param>
/// <param name="Alignment">Each cell's vertical-align.</param>
/// <param name="Shift">How far vertical-align moved each cell's content in the whole row.</param>
internal sealed record RowCut(double Free, bool Blocked, double[] Natural, CellVerticalAlign[] Alignment, double[] Shift);

// A row's paint range is known only after every row is measured; it is assigned once to the
// row itself (SetBoxRange) instead of a second record copy per row.
internal sealed record MeasuredTableRow(double Top, double Height, bool IsHeader, int SourceOffset,
    int RunStart, int RunCount, int ImageStart, int ImageCount, MeasuredTableCell[] Cells, bool CanSplit = false, bool IsFirstBodyGroup = false, bool AvoidBreakInside = false)
{
    // The collapsed table's top border half above a header row, inside the row so that it repeats
    // with the header on every fragment, as in Chrome; the cells start below it.
    internal double Lead { get; init; }
    // A forced page break before or after the row (break-before/break-after:page on its tr).
    internal bool BreakBefore { get; init; }
    internal bool BreakAfter { get; init; }
    // break-before/break-after:avoid on the row or on one of its cells.
    internal bool AvoidBefore { get; init; }
    internal bool AvoidAfter { get; init; }
    // Set on a body row that is taller than its content (see RowCut).
    internal RowCut? Cut { get; init; }

    internal int BoxStart { get; private set; }
    internal int BoxCount { get; private set; }

    internal void SetBoxRange(int start, int count)
    {
        BoxStart = start;
        BoxCount = count;
    }
}

/// <summary>The clip regions and the list markers of one row, as ranges of the table's lists.</summary>
internal readonly record struct TableRowClips(int ClipStart, int ClipCount, int DiscStart, int DiscCount);

/// <summary>Measure the table once, retaining only charged output commands.</summary>
internal static class TableLayout
{
    private readonly record struct Edges(double Left, double Right, double Top, double Bottom);
    // Placement ranges are retained only for the current measured row. Do not
    // shift the full-height shared cell paint or split-row continuation units.
    private readonly record struct CellPlacement(CellVerticalAlign Alignment, int SourceOffset,
        double NaturalHeight, int RunStart, int RunEnd, int ImageStart, int ImageEnd,
        int ImageBoxStart, int ImageBoxEnd, int DiscStart, int DiscEnd, int ClipStart, int ClipEnd);

    // A table's horizontal margins (CSS 2.1 section 10.3.3 with the table's used width as its width):
    // the fixed ones narrow the room the table lays out in, and an auto margin takes the room the used
    // width leaves, all of it on one side or half on each. Percentages resolve against the containing width.
    private static double Signed(double value, int offset) => value < 0 ? -Checked(-value, offset) : Checked(value, offset);

    internal static (double Left, double Right, double AutoLeftShare) HorizontalMargins(TableNode table, double containingWidth, bool rightToLeft, double? blockShare = null)
    {
        var box = table.BoxStyle;
        var share = blockShare is { } aligned && box.Flex is not { InlineTable: true } ? aligned : rightToLeft ? 1 : 0;
        if (!box.MarginLeftAuto && !box.MarginRightAuto && box.MarginLeft.Value == 0 && box.MarginRight.Value == 0) return (0, 0, share);
        if (box.Flex is { InlineTable: true })
            throw new FactsPdfException("FPDF1201", "Horizontal margins on an inline-table are not supported.", table.SourceOffset);
        // A negative margin (only a display:table box is read with one) widens the room and moves the table out.
        var left = box.MarginLeftAuto ? 0 : Signed(box.MarginLeft.Resolve(containingWidth), table.SourceOffset);
        var right = box.MarginRightAuto ? 0 : Signed(box.MarginRight.Resolve(containingWidth), table.SourceOffset);
        if (left + right >= containingWidth && (left != 0 || right != 0))
            throw Geometry("Table horizontal margins leave the table no width.", table.SourceOffset);
        // An over-constrained right auto margin alone leaves the table at the left, as without it.
        // In a right-to-left block the room the width leaves lies on the left.
        return (left, right, box.MarginLeftAuto ? box.MarginRightAuto ? 0.5 : 1 : box.MarginRightAuto ? 0 : share);
    }

    internal static MeasuredTable Measure(LayoutTable item, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        Action<int, int> charge, Action<int, int> ensure, CancellationToken cancellation, TableFreshSpace? freshSpace = null)
    {
        var sizes = item.Node.HasRowSpans ? RowSpanSizes(item, options, resolved, freshSpace, cancellation) : null;
        var ownHeight = item.Node.BoxStyle.Height is { IsPercent: false } specified ? specified.Value : (double?)null;
        // The height is that of the border box unless box-sizing:content-box says otherwise, as for the width.
        if (ownHeight is not null && !item.Node.BoxStyle.BorderBoxSizing && item.Node.Collapsed is null)
        {
            var ownEdges = ResolveEdges(item.Node.BoxStyle, item.ContainingWidth, item.Node.SourceOffset);
            ownHeight += ownEdges.Top + ownEdges.Bottom;
        }
        if (item.Node.StretchHeight is null && ownHeight is null)
        {
            var (footerRows, footerReserve) = RepeatedFooter(item, options, resolved, freshSpace, sizes, cancellation);
            return MeasureRows(item, options, resolved, charge, ensure, freshSpace, sizes, cancellation, footerRows, footerReserve);
        }
        // A table made taller than its rows need, by its own height or by a flex or grid container that
        // stretches it, gives the extra height to its body rows (TableHeightShares). So the table is
        // measured once to find the heights and again with each row's share added before its cells are
        // aligned in it. The table's own height is the least height of its border box, which the
        // captions lie outside.
        var natural = MeasureRows(item, options, resolved, static (_, _) => { }, static (_, _) => { }, freshSpace, sizes, cancellation);
        var stretch = Math.Max(item.Node.StretchHeight ?? 0,
            ownHeight is { } own ? own + natural.CaptionHeight + natural.CaptionBelowHeight : 0);
        var extra = stretch - natural.Height;
        if (extra > 0.000001)
        {
            var shares = TableHeightShares.Of(item.Node.Rows, natural, extra);
            var heights = new double[shares.Length];
            for (var i = 0; i < shares.Length; i++)
            {
                heights[i] = natural.Rows[i].Height - natural.Rows[i].Lead + shares[i];
                shares[i] += sizes?.Extra[i] ?? 0;
            }
            sizes = new(shares, heights);
        }
        return MeasureRows(item, options, resolved, charge, ensure, freshSpace, sizes, cancellation);
    }

    // The row heights of a table with rowspan cells: every row by its other cells first, then the
    // height the spanning cells still need shared out over their rows (TableRowSpans).
    private static TableRowSizes RowSpanSizes(LayoutTable item, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        TableFreshSpace? freshSpace, CancellationToken cancellation)
    {
        var table = item.Node;
        var width = table.FixedOuterWidth ?? item.AvailableWidth;
        if (table.RowSpanSizes is { } known && known.Width == width) return known.Sizes;
        var natural = MeasureRows(item, options, resolved, static (_, _) => { }, static (_, _) => { }, freshSpace, null, cancellation);
        var sizes = TableRowSpans.Distribute(table, natural, cancellation);
        table.RowSpanSizes = (width, sizes);
        return sizes;
    }

    // Chrome repeats the footer group (a tfoot whose display is table-footer-group) at the foot of every
    // fragment of a table taller than a page, unless the footer itself takes more than a quarter of the page:
    // Chrome checks the header and the footer each on its own (chrome-ref c12 long-thead-tfoot, long-tfoot-only,
    // long-tfoot-2rows with a header, long-tfoot-big).
    // Returns how many footer rows repeat and the height they take on every fragment (each row with
    // its spacing); a table that fits a page repeats nothing.
    private static (int Rows, double Height) RepeatedFooter(LayoutTable item, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        TableFreshSpace? freshSpace, TableRowSizes? sizes, CancellationToken cancellation)
    {
        var table = item.Node;
        if (table.FooterRowGroup) return default;
        var footerRows = 0;
        for (var i = table.Rows.Count - 1; i >= 0 && table.Rows[i].IsFooter; i--) footerRows++;
        var headerRows = 0;
        while (headerRows < table.Rows.Count && table.Rows[headerRows].IsHeader) headerRows++;
        // A table of header and footer rows alone has no body to repeat them over.
        if (footerRows == 0 || headerRows + footerRows == table.Rows.Count) return default;
        var natural = MeasureRows(item, options, resolved, static (_, _) => { }, static (_, _) => { }, freshSpace, sizes, cancellation);
        var usable = (freshSpace ?? new(options.ContentHeight, 0)).UsableHeight;
        var bodyEnd = table.Rows.Count - footerRows;
        var hasInnerBodyBreak = false;
        for (var i = headerRows; i < bodyEnd; i++)
            if (i > headerRows && table.Rows[i].BreakBefore || i < bodyEnd - 1 && table.Rows[i].BreakAfter)
            {
                hasInnerBodyBreak = true;
                break;
            }
        if (natural.Height <= usable + 0.000001 && !hasInnerBodyBreak) return default;
        var footer = 0d;
        for (var i = natural.Rows.Count - footerRows; i < natural.Rows.Count; i++) footer += natural.Spacing + natural.Rows[i].Height;
        if (footer > options.ContentHeight / 4 + 0.000001) return default;
        // The collapsed grid lines of a footer repeated under every fragment's last row are not modelled.
        if (table.Collapsed is not null)
            throw Geometry("border-collapse:collapse is not implemented for a footer repeated on every page fragment; give the tfoot display:table-row-group to place it once.",
                table.Rows[^footerRows].SourceOffset);
        return (footerRows, footer);
    }

    private static MeasuredTable MeasureRows(LayoutTable item, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        Action<int, int> charge, Action<int, int> ensure, TableFreshSpace? freshSpace, TableRowSizes? sizes,
        CancellationToken cancellation, int footerRows = 0, double footerReserve = 0)
    {
        var table = item.Node;
        var style = table.LayoutBox;
        var grid = table.Collapsed;
        var edges = ResolveEdges(style, item.ContainingWidth, table.SourceOffset);
        // The separated model's border-spacing: horizontally before, between and after the columns,
        // vertically above every row and below the last (CSS 2.1 section 17.6.1). The columns share the
        // table's content width less the horizontal spacing (chrome-ref c12 spacing-percent-cols).
        var spacingX = TableSpacing.Horizontal(table);
        var spacingY = TableSpacing.Vertical(table);
        var gaps = spacingX * (table.Columns.Count + 1);
        // As for existing blocks, auto fills the parent's content area with
        // the outer box; an explicit width describes the table's content, or
        // with box-sizing:border-box its outer box including padding and borders. A collapsed
        // table's width always includes the outer halves of its collapsed borders, as in Chrome.
        var specifiedWidth = table.FixedOuterWidth is { } given
            ? Checked(given - edges.Left - edges.Right, table.SourceOffset)
            : style.Width is { } specified
            ? Checked(specified.Resolve(item.ContainingWidth)
                - (style.BorderBoxSizing || grid is not null ? edges.Left + edges.Right : 0), table.SourceOffset)
            : (double?)null;
        // min-width and max-width limit the used width like the width itself (content-box unless
        // border-box or collapsed), percentages of the containing block.
        var constraintEdges = style.BorderBoxSizing || grid is not null ? edges.Left + edges.Right : 0;
        double? minWidth = table.FixedOuterWidth is null && style.MinWidth is { } lower
            ? Math.Max(0, Checked(lower.Resolve(item.ContainingWidth), table.SourceOffset) - constraintEdges) : null;
        double? maxWidth = table.FixedOuterWidth is null && style.MaxWidth is { } upper
            ? Math.Max(0, Checked(upper.Resolve(item.ContainingWidth), table.SourceOffset) - constraintEdges) : null;
        var tracks = new double[table.Columns.Count];
        // Unless every column has an explicit width, columns use automatic layout;
        // with auto table width the table then shrinks to its max-content width.
        // A cell width also takes automatic layout, where it constrains its column.
        // table-layout:fixed with a table width other than auto sizes the columns from the first row alone.
        var fixedLayout = table.BoxStyle.FixedTableLayout && table.BoxStyle.Width is not null && specifiedWidth is not null;
        var automatic = !fixedLayout && (!table.Columns.TrueForAll(column => column.Width is not null) || HasCellWidth(table));
        if (fixedLayout)
            foreach (var row in table.Rows)
                foreach (var cell in row.Cells)
                    if (cell.BoxStyle.MinWidth is not null || cell.BoxStyle.MaxWidth is not null)
                        throw Geometry("min-width and max-width on a table cell are not supported in table-layout:fixed.", cell.SourceOffset);
        // A table whose columns all have explicit widths is as wide as their sum (or its width);
        // a min-width or max-width that changes that width hands it to automatic layout, where the
        // fixed columns are constrained columns that share the growth in proportion to their widths.
        var constrainedWidth = specifiedWidth;
        if (!automatic && !fixedLayout && (minWidth is not null || maxWidth is not null))
        {
            var fixedSum = 0d;
            var allFixed = true;
            foreach (var column in table.Columns)
                if (column.Width is { IsPercent: false } fixedColumn) fixedSum += fixedColumn.Value;
                else allFixed = false;
            var natural = specifiedWidth ?? (allFixed ? fixedSum + gaps : item.AvailableWidth - edges.Left - edges.Right);
            var limited = natural;
            if (maxWidth is { } cap) limited = Math.Min(limited, cap);
            if (minWidth is { } floor) limited = Math.Max(limited, floor);
            if (Math.Abs(limited - natural) > 0.000001)
            {
                // Narrower than the columns, the explicit columns shrink toward their content minimums
                // as in Chrome (TableAutoLayout: a col width is a constrained column's maximum).
                automatic = true;
                constrainedWidth = limited;
            }
            else if (specifiedWidth is null && allFixed) specifiedWidth = natural;
        }
        double fixedWidth = 0;
        if (fixedLayout)
        {
            fixedWidth = specifiedWidth!.Value;
            if (maxWidth is { } fixedCap) fixedWidth = Math.Min(fixedWidth, fixedCap);
            if (minWidth is { } fixedFloor) fixedWidth = Math.Max(fixedWidth, fixedFloor);
            fixedWidth = TableAutoLayout.ResolveFixed(table, Math.Max(0, fixedWidth - gaps), tracks) + gaps;
        }
        // A caption wider than the columns' natural width widens an auto-layout table to the
        // caption's min-content width; the extra space is shared among the columns like any
        // constrained table width (Chrome's table width algorithm).
        double? captionFloor = null;
        if (automatic && specifiedWidth is null && table.Caption is { } captionMeasure)
        {
            var (captionMinimum, _) = TableAutoLayout.CellWidths(captionMeasure, options, resolved, cancellation);
            captionFloor = captionMinimum - edges.Left - edges.Right - gaps;
        }
        var layoutMin = minWidth is null ? (double?)null : minWidth - gaps;
        if (captionFloor is { } captionTrackFloor && captionTrackFloor > (layoutMin ?? double.NegativeInfinity)) layoutMin = captionTrackFloor;
        var width = fixedLayout ? fixedWidth : automatic
            ? TableAutoLayout.Resolve(table, constrainedWidth - gaps, (specifiedWidth is null ? item.AvailableWidth : item.Room) - edges.Left - edges.Right - gaps, item.Room - edges.Left - edges.Right - gaps, tracks,
                options, resolved, cancellation, layoutMin, maxWidth - gaps) + gaps
            : specifiedWidth ?? item.AvailableWidth - edges.Left - edges.Right;
        var outerWidth = width + edges.Left + edges.Right;
        if (width <= 0 || outerWidth > item.Room + 0.000001)
            throw Geometry("Table outer width exceeds containing content width or is zero.", table.SourceOffset);
        if (width - gaps <= 0)
            throw Geometry("Table content width must exceed its border-spacing.", table.SourceOffset);
        if (!automatic && !fixedLayout)
        {
            // A collapsed table's column widths are authored against its whole width; its columns
            // share the width less the outer halves of its collapsed borders in proportion, which
            // agrees with Chrome within its layout rounding (table-auto-layout-oracle e5).
            // Separated columns are authored against the content width less the border-spacing.
            var authored = grid is null ? width - gaps : style.Width is null ? width : width + edges.Left + edges.Right;
            var totalWidth = 0d;
            for (var i = 0; i < tracks.Length; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var column = table.Columns[i];
                var length = column.Width!.Value;
                tracks[i] = Checked(length.Resolve(authored), column.SourceOffset);
                if (tracks[i] <= 0)
                    throw Geometry("Column width must be positive.", column.SourceOffset);
                totalWidth += tracks[i];
            }
            // Allow only floating-point roundoff at the inclusive decimal boundary.
            // One ULP per track plus the table width covers resolution/summation;
            // the actual tracks remain unchanged, with no width redistribution.
            var scale = Math.Max(totalWidth, authored);
            var roundoff = (Math.BitIncrement(scale) - scale) * (tracks.Length + 1);
            if (Math.Abs(totalWidth - authored) > 0.001 + roundoff)
            {
                // Columns that do not sum to the width (with border-spacing, columns written to sum to the
                // table width leave no room for it): Chrome shares the width out as in automatic layout,
                // the explicit columns being constrained columns that shrink toward their content minimums
                // or grow in proportion to their widths; an auto-width table shrinks to their sum
                // (chrome-ref c12 spacing-fixed-cols-full, spacing-fixed-cols).
                automatic = true;
                width = TableAutoLayout.Resolve(table, specifiedWidth - gaps, item.AvailableWidth - edges.Left - edges.Right - gaps, item.Room - edges.Left - edges.Right - gaps,
                    tracks, options, resolved, cancellation, minWidth - gaps, maxWidth - gaps) + gaps;
                outerWidth = width + edges.Left + edges.Right;
                if (width <= 0 || outerWidth > item.Room + 0.000001)
                    throw Geometry("Table outer width exceeds containing content width or is zero.", table.SourceOffset);
            }
            else if (grid is not null && authored != width)
                for (var i = 0; i < tracks.Length; i++) tracks[i] *= width / authored;
        }
        table.Used = (width, (double[])tracks.Clone());

        var runs = new List<PlacedText>();
        var boxes = new List<PaintedBox>();
        var images = new List<PlacedImage>();
        List<PlacedDisc>? discs = null;
        var caption = table.Caption is { } captionCell
            ? MeasureCaption(captionCell, outerWidth, options, resolved, charge, ensure, runs, boxes, cancellation)
            : default;
        // A caption-side:bottom caption is measured first like a top one (its runs and box lead the
        // lists) and moved below the table box once the table's height is known (chrome-ref c12 caption-bottom).
        var captionBelow = default(CaptionLayout);
        if (table.Caption is { } belowCell && TableSpacing.CaptionBottom(belowCell.Style))
        {
            captionBelow = caption;
            caption = caption with { Height = 0 };
        }
        // A collapsed table repeats the top half of its top border with its header (see Lead).
        var headerLead = 0d;
        if (grid is not null && table.Rows[0].IsHeader)
        {
            headerLead = edges.Top;
            edges = edges with { Top = 0 };
        }
        var firstTop = caption.Height + edges.Top;
        var rows = new List<MeasuredTableRow>();
        // A row's retained cell boxes (null until its first box) and its image decorations
        // (an exact-size copy, the shared empty array for a row without any).
        var rowBoxes = new List<List<PaintedBox>?>();
        var rowImageBoxes = new List<PaintedBox[]>();
        var ambiguous = new List<int>();
        // An uncertain last occupied row may need terminal bottom decoration.
        // Defer aligned-cell failure until we know whether a later occupied
        // row makes that predecessor a complete nonterminal row.
        var ambiguousVerticalOffsets = new List<int>();
        // A kept (break-inside:avoid) last row that fits a fresh page but is split only to carry the
        // table's bottom decoration. Only a multi-page table splits rows.
        var ambiguousAvoidOffset = -1;
        // One scratch list for every cell of this table; each cell keeps an
        // exact-size copy of its units.
        var units = new List<MeasuredCellUnit>();
        // Scratch lists for the row being measured, cleared at the start of every row.
        var imageBoxes = new List<PaintedBox>();
        var placements = new List<CellPlacement>();
        // Created by the first clipped cell or box inside a cell, like the list of each row's ranges.
        List<ClipRegion>? clips = null;
        List<(int Row, TableRowClips Ranges)>? rowClips = null;
        // The regions of the row's own cells, whose height is the row's.
        var cellClips = new List<(int Index, double Borders)>();
        List<MeasuredRowSpan>? rowSpans = null;
        var firstBodyGroup = true;
        var headerHeight = 0d;
        var headerRows = 0;
        var top = firstTop;
        var bottomEdge = spacingY + edges.Bottom;
        var bodyEnd = table.Rows.Count - footerRows;
        var usableHeight = options.ContentHeight;
        var fresh = freshSpace ?? new(usableHeight, 0);
        bool measuringHeader = false;
        void CheckHeight(double height, int offset)
        {
            if (!double.IsFinite(height) || (measuringHeader && height > usableHeight + 0.000001))
                throw Geometry("A table row exceeds the usable page height.", offset);
        }
        void RetainCellBoxes(int index)
        {
            var measuredRow = rows[index];
            foreach (var cell in measuredRow.Cells)
            {
                cancellation.ThrowIfCancellationRequested();
                var span = TableRowSpans.Of(rowSpans, index, cell);
                var cellHeight = span?.Height ?? measuredRow.Height - measuredRow.Lead;
                // Count first: most cells paint nothing, so no box is created for them.
                var commands = PaintedBox.CountCommands(cell.Width, cellHeight, cell.BoxStyle);
                charge(commands, cell.SourceOffset);
                if (commands == 0) continue;
                var painted = rowBoxes[index] ??= new(measuredRow.Cells.Length);
                if (span is not null) span.BoxIndex = painted.Count;
                painted.Add(new PaintedBox(cell.X,
                    measuredRow.Top + measuredRow.Lead, cell.Width, cellHeight,
                    cell.BoxStyle, cell.TextColor, 0, SourceOffset: cell.SourceOffset));
            }
        }
        // Moves a cell's content down inside its cell box.
        void ShiftContent(in CellPlacement placement, double shift)
        {
            for (var i = placement.RunStart; i < placement.RunEnd; i++)
                runs[i] = runs[i] with { Baseline = runs[i].Baseline - shift };
            for (var i = placement.ImageStart; i < placement.ImageEnd; i++)
                images[i] = images[i] with { Top = images[i].Top + shift };
            for (var i = placement.ImageBoxStart; i < placement.ImageBoxEnd; i++)
                imageBoxes[i] = imageBoxes[i] with { Top = imageBoxes[i].Top + shift };
            for (var i = placement.DiscStart; i < placement.DiscEnd; i++)
                discs![i] = discs[i] with { Y = discs[i].Y - shift };
            for (var i = placement.ClipStart; i < placement.ClipEnd; i++)
                clips![i] = clips[i] with { Top = clips[i].Top + shift };
        }
        // First and last decoration may belong to different pages.
        CheckHeight(firstTop, table.SourceOffset);
        CheckHeight(bottomEdge, table.SourceOffset);
        var rowNumber = -1;
        var nextRowSpan = 0;
        var contentBoxStarts = table.HasRowSpans ? new int[table.Rows.Count] : null;
        foreach (var row in table.Rows)
        {
            cancellation.ThrowIfCancellationRequested();
            rowNumber++;
            measuringHeader = row.IsHeader;
            var repeatedFooter = rowNumber >= bodyEnd;
            var lead = row.IsHeader && rowNumber == 0 ? headerLead : 0;
            top += spacingY + lead;
            var cells = new MeasuredTableCell[row.Cells.Count];
            var cellIndex = 0;
            var runStart = runs.Count;
            var imageStart = images.Count;
            imageBoxes.Clear();
            placements.Clear();
            cellClips.Clear();
            var rowClipStart = clips?.Count ?? 0;
            var rowDiscStart = discs?.Count ?? 0;
            var rowHeight = 0d;
            var rowHasBlock = false;
            var x = edges.Left + spacingX;
            var track = 0;
            foreach (var cell in row.Cells)
            {
                cancellation.ThrowIfCancellationRequested();
                // Columns that a cell of an earlier row spans into.
                while (track < cell.Column) x += tracks[track++] + spacingX;
                // The cells of a right-to-left table go to the left.
                while (track > cell.Column) x -= tracks[--track] + spacingX;
                var spanEnd = rowNumber + cell.RowSpan;
                var cellRunStart = runs.Count;
                var cellImageStart = images.Count;
                var cellImageBoxStart = imageBoxes.Count;
                var cellDiscStart = discs?.Count ?? 0;
                var cellClipStart = clips?.Count ?? 0;
                // A spanning cell also covers the spacing between its columns.
                var cellWidth = spacingX * (cell.ColumnSpan - 1);
                for (var j = 0; j < cell.ColumnSpan; j++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    cellWidth += tracks[track++];
                }
                // Percentage padding is a share of the whole grid, whatever the cell covers: at the left and right of
                // the columns with the spacing between them, at the top and bottom also with the spacing around them
                // (measured in Chrome 158).
                var cellEdges = ResolveEdges(cell.BoxStyle, width - 2 * spacingX, cell.SourceOffset, width);
                var contentWidth = cellWidth - cellEdges.Left - cellEdges.Right;
                // An automatic column is never narrower than its cells' min-content, so only
                // an empty column can leave a cell no content width; clear the roundoff.
                if (automatic && contentWidth > -0.000001) contentWidth = Math.Max(0, contentWidth);
                else if (contentWidth <= 0)
                    throw Geometry("Cell content width must remain positive after padding and borders.", cell.SourceOffset);
                units.Clear();
                var height = cellEdges.Top;
                // pending is the margin still collapsing with the next one; committed is the bottom
                // padding of the paragraph above it, which no margin collapses through.
                var pending = 0d;
                var committed = 0d;
                var trailingQuirky = false;
                CheckHeight(height + cellEdges.Bottom, cell.SourceOffset);
                // A cell with block content is laid out whole as one block-flow fragment (TableCellBlocks).
                if (TableCellBlocks.Has(cell))
                {
                    rowHasBlock |= cell.RowSpan == 1;
                    var block = TableCellBlocks.Measure(cell, contentWidth, options, resolved, cancellation);
                    var output = block.Page;
                    var originX = x + cellEdges.Left;
                    var originY = top + cellEdges.Top;
                    charge(TableCellBlocks.Commands(output), cell.SourceOffset);
                    foreach (var clip in output.Clips)
                        (clips ??= []).Add(FlexLayout.ShiftClip(clip, originX, originY, clampTop: false,
                            runs.Count, discs?.Count ?? 0, images.Count, cellClipStart));
                    foreach (var run in output.Runs)
                        runs.Add(run with { X = run.X + originX, Baseline = run.Baseline - block.PageHeight - originY });
                    foreach (var box in output.PaintBoxes.OrderBy(box => box.Order))
                        imageBoxes.Add(box with { X = box.X + originX, Top = box.Top + originY,
                            Clip = box.Clip > 0 ? box.Clip + cellClipStart : 0, IsGridLine = false, InCell = true });
                    foreach (var image in output.Images)
                        images.Add(image with { X = image.X + originX, Top = image.Top + originY });
                    foreach (var disc in output.Discs)
                        (discs ??= []).Add(disc with { X = disc.X + originX, Y = disc.Y - block.PageHeight - originY });
                    height += block.Height;
                    CheckHeight(height + cellEdges.Bottom, cell.SourceOffset);
                }
                else foreach (var content in cell.Contents)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (content is TableCellImage imageContent)
                    {
                        var image = imageContent.Image;
                        var geometry = ImageLayout.Resolve(image, contentWidth);
                        var gap = committed + pending;
                        height += gap;
                        pending = committed = 0;
                        trailingQuirky = false;
                        CheckHeight(height + geometry.OuterHeight + cellEdges.Bottom, image.SourceOffset);
                        // text-align does not move a block; the align attribute does (TextDirection.BlockShare),
                        // but not an image wider than the cell, which overflows at the end of the line.
                        var free = contentWidth - geometry.OuterWidth;
                        var startShare = cell.Style.RightToLeft ? 1d : 0d;
                        var imageX = x + cellEdges.Left
                            + free * (free > 0 ? TextDirection.BlockShare(cell.Style) ?? startShare : startShare);
                        charge(image.CommandCount, image.SourceOffset);
                        images.Add(new PlacedImage(image.Image, imageX + geometry.Left, top + height + geometry.Top,
                            geometry.Width, geometry.Height, image.Vector, Placement: image.Placement)
                            .In(image.BoxStyle, geometry.Left, geometry.Top, geometry.OuterWidth, geometry.OuterHeight));
                        var imageIndex = images.Count - 1;
                        var decorationStart = imageBoxes.Count;
                        var imageBox = new PaintedBox(imageX, top + height, geometry.OuterWidth,
                            geometry.OuterHeight, image.BoxStyle, image.Style.Color, 0, SourceOffset: image.SourceOffset);
                        charge(imageBox.CommandCount, image.SourceOffset);
                        if (imageBox.CommandCount > 0) imageBoxes.Add(imageBox with { InCell = true });
                        units.Add(new(TableCellUnitKind.Image, image.SourceOffset, top + height,
                            geometry.OuterHeight, gap, units.Count == 0, runs.Count, 0, imageIndex,
                            decorationStart, imageBoxes.Count - decorationStart));
                        height += geometry.OuterHeight;
                        continue;
                    }
                    var paragraph = ((TableCellText)content).Paragraph;
                    var padding = ((TableCellText)content).Padding;
                    var padTop = padding?.PaddingTop.Value ?? 0;
                    var padBottom = padding?.PaddingBottom.Value ?? 0;
                    var padLeft = padding?.PaddingLeft.Value ?? 0;
                    var paragraphWidth = contentWidth - padLeft - (padding?.PaddingRight.Value ?? 0);
                    if (padding is not null && paragraphWidth <= 0)
                        throw Geometry("Cell paragraph width must remain positive after padding.", paragraph.SourceOffset);
                    var offset = paragraph.SourceOffset;
                    // Chrome's quirks mode drops the user-agent margin above the first block of a cell.
                    var before = options.QuirksMode && paragraph.Style.QuirkyMarginBefore && units.Count == 0
                        && height == cellEdges.Top && committed == 0 ? 0 : paragraph.Style.MarginBefore;
                    var after = paragraph.Style.MarginAfter;
                    // Empty paragraphs contribute their largest margin once,
                    // without wrapping, resolving fonts, or allocating lines.
                    var hasText = HasTextContent(paragraph, cancellation);
                    var occupied = hasText;
                    if (!occupied)
                        foreach (var run in paragraph.Runs)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            // A pre-line paragraph made entirely of authored
                            // newlines occupies real line height, not text
                            // display commands. Keep hasText (and ensure)
                            // unchanged for empty painted lines.
                            if (run.IsBreak || paragraph.Style.PreserveLineBreaks &&
                                (run.Text.Contains('\n') || run.Text.Contains('\r') ||
                                 run.Text.Contains('\f')))
                            { occupied = true; break; }
                        }
                    if (!occupied)
                    {
                        // An empty paragraph collapses through; its padding, if any, stays as space.
                        if (padTop + padBottom > 0)
                        {
                            height += committed + Math.Max(pending, before);
                            committed = padTop + padBottom;
                            pending = after;
                        }
                        else pending = Math.Max(pending, Math.Max(before, after));
                        trailingQuirky = false;
                        CheckHeight(height + committed + pending + cellEdges.Bottom, offset);
                        if (units.Count == 0 && height + committed + pending > usableHeight + .000001)
                            throw Geometry("Initial cell spacing exceeds usable page height.", offset);
                        continue;
                    }
                    var paragraphGap = committed + Math.Max(pending, before) + padTop;
                    height += paragraphGap;
                    pending = committed = 0;
                    if (units.Count == 0 && height > usableHeight + .000001)
                        throw Geometry("Initial cell spacing exceeds usable page height.", offset);
                    CheckHeight(height + cellEdges.Bottom, offset);
                    // Fail before allocating the shared wrapper's glyph buffers.
                    if (hasText) ensure(1, offset);
                    try
                    {
                        var startsParagraph = true;
                        foreach (var line in Wrap(paragraph, paragraphWidth, options, resolved, cancellation))
                        {
                            cancellation.ThrowIfCancellationRequested();
                            CheckHeight(height + line.Height + cellEdges.Bottom, offset);
                            // Match ordinary paragraph placement: the first logical line
                            // consumes the inset before alignment, including inherited
                            // text-indent from a report container outside the table.
                            var alignedX = x + cellEdges.Left + padLeft + LineStart(line, paragraph, paragraphWidth);
                            var lineStart = runs.Count;
                            var lineImageStart = images.Count;
                            AppendLine(line, alignedX, -top - height - line.Ascent,
                                runs, charge, cancellation, offset, images);
                            units.Add(MeasuredCellUnit.Line(offset, top + height, line.Height, paragraphGap, units.Count == 0,
                                lineStart, runs.Count - lineStart, lineImageStart, images.Count - lineImageStart,
                                MeasuredCellUnit.TextLinePayload(paragraph.Style, startsParagraph)));
                            startsParagraph = false;
                            paragraphGap = 0;
                            height += line.Height;
                        }
                    }
                    catch (FactsPdfException error) when (error.SourceOffset < 0)
                    {
                        throw new FactsPdfException(error.Code, error.Message[(error.Code.Length + 2)..], offset);
                    }
                    pending = after;
                    committed = padBottom;
                    trailingQuirky = paragraph.Style.QuirkyMarginAfter && padBottom == 0;
                    CheckHeight(height + committed + pending + cellEdges.Bottom, offset);
                }
                // Chrome's quirks mode drops the user-agent margin below a paragraph that ends a cell.
                if (options.QuirksMode && trailingQuirky) pending = 0;
                pending += committed;
                CheckHeight(height + pending + cellEdges.Bottom, cell.SourceOffset);
                var naturalHeight = height + pending + cellEdges.Bottom;
                var minHeight = naturalHeight;
                // A cell's height is a minimum height for its row (CSS 2.1 section 17.5.3): its content box plus
                // padding and borders, or its border box with box-sizing:border-box (Chrome reference pack c11:
                // h-td). Its content keeps its vertical alignment within the taller row. In Chrome's quirks mode
                // the height is always the border box.
                if (cell.BoxStyle.Height is { IsPercent: false } cellHeight)
                {
                    var cellEdgeHeight = cellEdges.Top + cellEdges.Bottom;
                    var cellSpecified = cell.BoxStyle.BorderBoxSizing || options.QuirksMode
                        ? Math.Max(cellHeight.Value, cellEdgeHeight) : cellHeight.Value + cellEdgeHeight;
                    CheckHeight(cellSpecified, cell.SourceOffset);
                    minHeight = Math.Max(minHeight, cellSpecified);
                }
                // A spanning cell's height is shared out over its rows before this pass (sizes).
                var spannedHeight = minHeight;
                if (cell.RowSpan == 1) rowHeight = Math.Max(rowHeight, minHeight);
                else if (sizes is not null)
                {
                    spannedHeight = spacingY * (cell.RowSpan - 1);
                    for (var j = rowNumber; j < spanEnd; j++) spannedHeight += sizes.Heights[j];
                }
                var placement = new CellPlacement(cell.BoxStyle.VerticalAlign, cell.SourceOffset, naturalHeight,
                    cellRunStart, runs.Count, cellImageStart, images.Count,
                    cellImageBoxStart, imageBoxes.Count, cellDiscStart, discs?.Count ?? 0, cellClipStart, clips?.Count ?? 0);
                if (cell.RowSpan == 1) placements.Add(placement);
                var ownClip = -1;
                // An empty cell needs no region: every region then holds a charged command of its own.
                if (CellClips(cell.BoxStyle, cell.SourceOffset) && (runs.Count > cellRunStart || images.Count > cellImageStart
                    || imageBoxes.Count > cellImageBoxStart || (discs?.Count ?? 0) > cellDiscStart))
                {
                    var (borderLeft, borderRight) = (cell.BoxStyle.BorderLeft.EffectiveWidth, cell.BoxStyle.BorderRight.EffectiveWidth);
                    var (borderTop, borderBottom) = (cell.BoxStyle.BorderTop.EffectiveWidth, cell.BoxStyle.BorderBottom.EffectiveWidth);
                    clips ??= [];
                    for (var i = cellClipStart; i < clips.Count; i++)
                        if (clips[i].Parent == 0) clips[i].Parent = clips.Count + 1;
                    for (var i = cellImageBoxStart; i < imageBoxes.Count; i++)
                        if (imageBoxes[i].Clip == 0) imageBoxes[i] = imageBoxes[i] with { Clip = clips.Count + 1 };
                    if (cell.RowSpan == 1) cellClips.Add((clips.Count, borderTop + borderBottom));
                    ownClip = clips.Count;
                    clips.Add(new(x + borderLeft, top + borderTop, Math.Max(0, cellWidth - borderLeft - borderRight),
                        cell.RowSpan == 1 ? 0 : Math.Max(0, spannedHeight - borderTop - borderBottom),
                        cell.BoxStyle.ClipsX, cell.BoxStyle.ClipsY, cellRunStart, runs.Count, cellDiscStart, discs?.Count ?? 0,
                        cellImageStart, images.Count));
                }
                cells[cellIndex++] = new(x, cellWidth, x + cellEdges.Left, contentWidth, cellEdges.Top,
                    cellEdges.Bottom, units.Count == 0 ? pending : units[0].LeadingGap, pending,
                    cell.BoxStyle, cell.Style.Color, cell.SourceOffset, units.ToArray());
                if (cell.RowSpan > 1)
                {
                    var shift = AlignmentShift(cell.BoxStyle.VerticalAlign, spannedHeight - naturalHeight);
                    if (shift > 0) ShiftContent(placement, shift);
                    (rowSpans ??= []).Add(new(rowNumber, spanEnd, cells[cellIndex - 1], TableCellBlocks.Has(cell))
                    {
                        MinHeight = minHeight, NaturalHeight = naturalHeight, Height = spannedHeight, Shift = shift,
                        Runs = (placement.RunStart, placement.RunEnd), Images = (placement.ImageStart, placement.ImageEnd),
                        Discs = (placement.DiscStart, placement.DiscEnd), Clips = (placement.ClipStart, placement.ClipEnd),
                        OwnClip = ownClip,
                        ImageBoxes = (placement.ImageBoxStart, placement.ImageBoxEnd),
                        AvoidBreakInside = row.AvoidBreakInside || cell.BoxStyle.AvoidBreakInside
                    });
                }
                x += cellWidth + spacingX;
                if (!double.IsFinite(x)) throw Geometry("Cell coordinate must remain finite.", cell.SourceOffset);
            }
            // A row's height is the minimum height of the row (Chrome reference pack c11: h-tr).
            if (row.Box.Height is { IsPercent: false } rowSpecified)
            {
                CheckHeight(rowSpecified.Value, row.SourceOffset);
                rowHeight = Math.Max(rowHeight, rowSpecified.Value);
            }
            if (sizes is not null) rowHeight += sizes.Extra[rowNumber];
            foreach (var (index, borders) in cellClips)
                clips![index] = clips[index] with { Height = Math.Max(0, rowHeight - borders) };
            // In a table with rowspan cells every row lists its own markers: a spanning cell's lie beside later rows.
            if (clips is not null && clips.Count > rowClipStart || table.HasRowSpans)
                (rowClips ??= []).Add((rows.Count, new(rowClipStart, (clips?.Count ?? 0) - rowClipStart,
                    rowDiscStart, (discs?.Count ?? 0) - rowDiscStart)));
            // Resolve a predecessor only after the next occupied row has been
            // measured. Until then its terminal bottom may make it splittable.
            // A repeating footer row never resolves one: the last body row stays terminal above it.
            if (!row.IsHeader && !repeatedFooter && rowHeight > 0)
            {
                foreach (var index in ambiguous) RetainCellBoxes(index);
                ambiguous.Clear();
                ambiguousVerticalOffsets.Clear();
                ambiguousAvoidOffset = -1;
            }
            var isFirstBodyGroup = !row.IsHeader && firstBodyGroup;
            // The room a body row has on a fresh fragment: below the repeated header (whose first
            // spacing a continuation drops, so the header and this row's spacing take headerHeight;
            // without a header the row's own spacing is dropped), or on the first fragment below the
            // table top, the header and its spacing; and above a repeating footer.
            var capacity = fresh.UsableHeight - footerReserve - headerHeight
                - (isFirstBodyGroup ? firstTop + fresh.FirstLeading + spacingY : 0);
            var canSplit = !row.IsHeader && !repeatedFooter && rowHeight > capacity + .000001;
            if (canSplit && grid is not null)
                throw rowHasBlock ? TableAsBlocks.Liftable(UnsplitCollapsedRow(row.SourceOffset)) : UnsplitCollapsedRow(row.SourceOffset);
            if (canSplit && rowHasBlock) throw TableAsBlocks.Liftable(UnsplitListRow(row.SourceOffset));
            if (canSplit && TableRowSpans.Covers(rowSpans, rowNumber)) throw UnsplitSpannedRow(row.SourceOffset);
            var uncertain = !row.IsHeader && !repeatedFooter && !canSplit && rowHeight + bottomEdge > capacity + .000001;
            if (uncertain && RowAvoidsBreak(row) && ambiguousAvoidOffset < 0) ambiguousAvoidOffset = row.SourceOffset;
            // When the complete row remains atomic, place its shorter cell
            // content within the shared painted row height. A fragmented body
            // row has independent cell cursors and cannot yet give middle/bottom
            // their CSS meaning. Reject it rather than silently top-aligning.
            RowCut? cut = null;
            // A row with a column break value keeps moving whole: those values are not laid out in columns yet.
            if (!row.IsHeader && !repeatedFooter && !canSplit && placements.Count > 0 && !row.ColumnBreak)
            {
                var least = double.MaxValue;
                foreach (var placement in placements) least = Math.Min(least, rowHeight - placement.NaturalHeight);
                if (least > .01)
                {
                    var blocked = grid is not null || rowHasBlock || uncertain || placements.Count != cells.Length || TableRowSpans.Covers(rowSpans, rowNumber);
                    foreach (var placement in placements)
                        blocked |= placement.DiscStart != placement.DiscEnd || placement.ClipStart != placement.ClipEnd;
                    cut = new(least, blocked, new double[placements.Count], new CellVerticalAlign[placements.Count], new double[placements.Count]);
                }
            }
            for (var p = 0; p < placements.Count; p++)
            {
                var placement = placements[p];
                if (cut is not null) (cut.Natural[p], cut.Alignment[p]) = (placement.NaturalHeight, placement.Alignment);
                cancellation.ThrowIfCancellationRequested();
                if (placement.Alignment == CellVerticalAlign.Top) continue;
                var defaulted = placement.Alignment == CellVerticalAlign.DefaultMiddle;
                // The user-agent middle never fails a row that may split: that row keeps its cells at the top.
                if (defaulted && (canSplit || uncertain)) continue;
                if (canSplit)
                    throw Geometry("vertical-align:middle/bottom requires an unsplit table row.", placement.SourceOffset);
                if (uncertain) ambiguousVerticalOffsets.Add(placement.SourceOffset);
                var free = rowHeight - placement.NaturalHeight;
                if (!double.IsFinite(free) || free < -0.000001)
                    throw Geometry("Table cell vertical alignment has invalid row geometry.", placement.SourceOffset);
                var shift = AlignmentShift(placement.Alignment, free);
                // A cell that fills its row (the user-agent middle of nearly every cell) moves nothing, so its runs stay as they are.
                if (shift != 0) ShiftContent(placement, shift);
                if (cut is not null) cut.Shift[p] = shift;
            }
            rows.Add(new(top - lead, rowHeight + lead, row.IsHeader, row.SourceOffset,
                runStart, runs.Count - runStart, imageStart, images.Count - imageStart, cells, canSplit, isFirstBodyGroup,
                !row.IsHeader && !repeatedFooter && RowAvoidsBreak(row))
            {
                Lead = lead,
                BreakBefore = !row.IsHeader && !repeatedFooter && row.BreakBefore,
                BreakAfter = !row.IsHeader && !repeatedFooter && row.BreakAfter,
                AvoidBefore = !row.IsHeader && !repeatedFooter && row.AvoidBefore,
                AvoidAfter = !row.IsHeader && !repeatedFooter && row.AvoidAfter,
                Cut = cut
            });
            rowBoxes.Add(null);
            rowImageBoxes.Add(imageBoxes.Count == 0 ? [] : imageBoxes.ToArray());
            if (uncertain) ambiguous.Add(rows.Count - 1);
            else if (!canSplit) RetainCellBoxes(rows.Count - 1);
            if (row.IsHeader)
            {
                headerHeight += spacingY + rowHeight + lead;
                headerRows++;
            }
            else if (rowHeight > 0 && !repeatedFooter) firstBodyGroup = false;
            top += rowHeight;
            CheckHeight(top, row.SourceOffset);
        }
        // The remaining uncertain rows really are terminal: only here does
        // table-bottom decoration force their continuation. Earlier uncertain
        // rows were resolved by the following occupied row, so they may use
        // valid whole-row middle/bottom placement without false rejection.
        if (ambiguousVerticalOffsets.Count > 0)
            throw Geometry("vertical-align:middle/bottom requires an unsplit terminal table row.",
                ambiguousVerticalOffsets[0]);
        if (grid is not null && ambiguous.Count > 0) throw UnsplitCollapsedRow(rows[ambiguous[0]].SourceOffset);
        foreach (var index in ambiguous)
        {
            if (TableCellBlocks.Has(table.Rows[index])) throw UnsplitListRow(rows[index].SourceOffset);
            if (TableRowSpans.Covers(rowSpans, index)) throw UnsplitSpannedRow(rows[index].SourceOffset);
            rows[index] = rows[index] with { CanSplit = true };
        }
        var collapsedLines = grid is null ? null : CollapsedLines(grid, rows, tracks, edges.Left, table.SourceOffset);
        void AddCollapsed(List<PaintedBox> segments)
        {
            foreach (var segment in segments)
            {
                cancellation.ThrowIfCancellationRequested();
                charge(segment.CommandCount, table.SourceOffset);
                boxes.Add(segment);
            }
        }
        // The shadow of the thead lies around all its rows, which stay on one page, and below every cell.
        PaintedBox? HeaderShadow()
        {
            var header = table.Rows[0];
            if (header.GroupBox.Effects.Shadows is null) return null;
            double left = double.PositiveInfinity, right = double.NegativeInfinity;
            for (var i = 0; i < headerRows; i++)
                foreach (var cell in rows[i].Cells) (left, right) = (Math.Min(left, cell.X), Math.Max(right, cell.X + cell.Width));
            var from = rows[0].Top + rows[0].Lead;
            return right <= left ? null : new PaintedBox(left, from, right - left, rows[headerRows - 1].Top + rows[headerRows - 1].Height - from,
                BoxStyle.Initial with { Effects = header.GroupBox.Effects, Corners = header.GroupBox.Corners }, header.GroupColor, 0, SourceOffset: header.SourceOffset);
        }
        // Assign stable paint ranges once in source order, without insertion or
        // shifting suffixes. Image decorations always follow all row cells.
        for (var i = 0; i < rows.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var start = boxes.Count;
            if (i == 0 && headerRows > 0 && HeaderShadow() is { } shadow)
            {
                charge(shadow.CommandCount, shadow.SourceOffset);
                boxes.Add(shadow);
            }
            var cellStart = boxes.Count;
            if (rowBoxes[i] is { } retained) boxes.AddRange(retained);
            if (collapsedLines is not null)
            {
                // Each row paints its top grid line, then its vertical segments, and the last row the
                // table's bottom line. A header paints the line below it as well, so the line
                // repeats with the header; the first body row then leaves it out.
                if (!(headerRows > 0 && i == headerRows)) AddCollapsed(collapsedLines[i]);
                AddCollapsed(VerticalSegments(grid!, rows, i, tracks, edges.Left, table.SourceOffset));
                if (headerRows > 0 && i == headerRows - 1) AddCollapsed(collapsedLines[headerRows]);
                if (i == rows.Count - 1) AddCollapsed(collapsedLines[rows.Count]);
            }
            var imageStart = boxes.Count;
            if (contentBoxStarts is not null) contentBoxStarts[i] = imageStart;
            boxes.AddRange(rowImageBoxes[i]);
            foreach (var cell in rows[i].Cells)
                for (var j = 0; j < cell.Units.Length; j++)
                {
                    cancellation.ThrowIfCancellationRequested();
                    var unit = cell.Units[j];
                    if (unit.Kind == TableCellUnitKind.Image)
                        cell.Units[j] = unit with { ImageBoxStart = imageStart + unit.ImageBoxStart };
                }
            rows[i].SetBoxRange(start, boxes.Count - start);
            // The spanning cells are listed in row order.
            for (; rowSpans is not null && nextRowSpan < rowSpans.Count && rowSpans[nextRowSpan].Row == i; nextRowSpan++)
            {
                var span = rowSpans[nextRowSpan];
                if (span.BoxIndex >= 0) span.BoxIndex += cellStart;
                span.ImageBoxes = (span.ImageBoxes.Start + imageStart, span.ImageBoxes.End + imageStart);
            }
        }
        var outerHeight = top + bottomEdge;
        CheckHeight(outerHeight, table.SourceOffset);
        if (ambiguousAvoidOffset >= 0 && outerHeight > usableHeight + 0.000001) throw UnkeptRow(ambiguousAvoidOffset);
        if (captionBelow.Height > 0)
        {
            for (var i = 0; i < captionBelow.RunCount; i++) runs[i] = runs[i] with { Baseline = runs[i].Baseline - outerHeight };
            for (var i = 0; i < captionBelow.BoxCount; i++) boxes[i] = boxes[i] with { Top = boxes[i].Top + outerHeight };
        }
        var tableBox = new PaintedBox(0, caption.Height, outerWidth, outerHeight - caption.Height, style, table.Style.Color, 0,
            SourceOffset: table.SourceOffset);
        // Preserve the E1 command order and bytes for every short table.
        // Long tables charge their actual sliced decorations during placement.
        var hasTableBox = outerHeight + captionBelow.Height <= usableHeight + 0.000001 && tableBox.CommandCount > 0;
        if (hasTableBox)
        {
            charge(tableBox.CommandCount, table.SourceOffset);
            boxes.Insert(0, tableBox);
        }
        Dictionary<MeasuredTableRow, TableRowClips>? clipsByRow = null;
        if (rowClips is not null)
        {
            clipsByRow = new(ReferenceEqualityComparer.Instance);
            foreach (var (index, ranges) in rowClips) clipsByRow.Add(rows[index], ranges);
        }
        var below = captionBelow.Height;
        return new(outerWidth, outerHeight + below, runs, boxes, images, rows, firstTop, bottomEdge)
        {
            CaptionHeight = caption.Height, CaptionRunCount = caption.RunCount, CaptionBoxCount = caption.BoxCount,
            CaptionBelowHeight = below,
            CollapsedLines = collapsedLines, Discs = discs, Clips = clips, RowClips = clipsByRow, Spacing = spacingY, HeaderRows = headerRows, FooterRows = footerRows,
            RowSpans = rowSpans, ContentBoxStarts = contentBoxStarts, HasTableBox = hasTableBox
        };
    }

    // How far a cell's vertical-align moves its content down in a box with this much free height.
    internal static double AlignmentShift(CellVerticalAlign alignment, double free) => alignment == CellVerticalAlign.Top ? 0
        : Math.Max(0, free) * (alignment == CellVerticalAlign.Bottom ? 1 : .5);

    /// <summary>Whether a cell clips its content to its padding box. A cell never scrolls, so Chrome prints auto
    /// and scroll like hidden (tests/compat css.overflow).</summary>
    internal static bool CellClips(BoxStyle style, int offset)
    {
        if (!style.ClipsX && !style.ClipsY) return false;
        if (style.OverflowClipMargin != default && (style.OverflowX == OverflowKind.Clip || style.OverflowY == OverflowKind.Clip))
            throw new FactsPdfException("FPDF1201", "overflow-clip-margin on a table cell is not supported.", offset);
        return true;
    }

    private readonly record struct CaptionLayout(double Height, int RunCount, int BoxCount);

    // The caption is a block above the table box, as wide as the table's border box: its padding
    // and borders inside that width, its text wrapped and aligned like cell text.
    private static CaptionLayout MeasureCaption(TableCell caption, double width, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        Action<int, int> charge, Action<int, int> ensure, List<PlacedText> runs, List<PaintedBox> boxes,
        CancellationToken cancellation)
    {
        // Chrome widens the table to a wider caption's min-content width instead.
        var (minimum, _) = TableAutoLayout.CellWidths(caption, options, resolved, cancellation);
        if (minimum > width + 0.000001)
            throw Geometry("A caption wider than its table (its min-content width with padding and borders) is not supported.",
                caption.SourceOffset);
        var edges = ResolveEdges(caption.BoxStyle, width, caption.SourceOffset);
        var contentWidth = width - edges.Left - edges.Right;
        if (contentWidth <= 0)
            throw Geometry("Caption content width must remain positive after padding and borders.", caption.SourceOffset);
        var height = edges.Top;
        foreach (var content in caption.Contents)
        {
            cancellation.ThrowIfCancellationRequested();
            var paragraph = ((TableCellText)content).Paragraph;
            var offset = paragraph.SourceOffset;
            if (HasTextContent(paragraph, cancellation)) ensure(1, offset);
            try
            {
                foreach (var line in Wrap(paragraph, contentWidth, options, resolved, cancellation))
                {
                    cancellation.ThrowIfCancellationRequested();
                    var x = edges.Left + LineStart(line, paragraph, contentWidth);
                    AppendLine(line, x, -height - line.Ascent, runs, charge, cancellation, offset);
                    height += line.Height;
                }
            }
            catch (FactsPdfException error) when (error.SourceOffset < 0)
            {
                throw new FactsPdfException(error.Code, error.Message[(error.Code.Length + 2)..], offset);
            }
        }
        height += edges.Bottom;
        if (!double.IsFinite(height) || height > 14_400)
            throw Geometry("Resolved table length exceeds supported bounds.", caption.SourceOffset);
        var box = new PaintedBox(0, 0, width, height, caption.BoxStyle, caption.Style.Color, 0,
            SourceOffset: caption.SourceOffset);
        var commands = box.CommandCount;
        charge(commands, caption.SourceOffset);
        if (commands > 0) boxes.Add(box);
        return new(height, runs.Count, commands > 0 ? 1 : 0);
    }

    // The y of a horizontal grid line in table coordinates: the top of its row (below a header's
    // lead), or the bottom of the last row.
    // A row is kept whole by break-inside:avoid on the tr (or its row group) or on any of its cells:
    // Chrome moves the whole row when a cell must not break (measured with td{break-inside:avoid}).
    private static bool RowAvoidsBreak(TableRow row)
    {
        if (row.AvoidBreakInside) return true;
        foreach (var cell in row.Cells) if (cell.BoxStyle.AvoidBreakInside) return true;
        return false;
    }

    private static double LineY(List<MeasuredTableRow> rows, int line)
        => line == rows.Count ? rows[^1].Top + rows[^1].Height : rows[line].Top + rows[line].Lead;

    private static double GridX(double[] tracks, double left, int line)
    {
        var x = left;
        for (var c = 0; c < line; c++) x += tracks[c];
        return x;
    }

    // The widest vertical segment meeting horizontal grid line `line` at vertical line `column`.
    private static CollapsedEdge VerticalJoin(TableBorderGrid grid, int line, int column)
    {
        var above = line > 0 ? grid.Vertical(line - 1, column) : default;
        var below = line < grid.Rows ? grid.Vertical(line, column) : default;
        return above.Width > below.Width ? above : below;
    }

    // How far a horizontal segment reaches into the joint with the widest vertical border there. A narrower one
    // stops at that border: the gap of a double border would show it, and a solid one covers the joint row by
    // row, where what lies under it would show between two rows' segments as a hairline.
    private static double Reach(CollapsedEdge edge, CollapsedEdge join)
        => edge.Width < join.Width ? -join.Width / 2 : join.Width / 2;

    // The widest horizontal segment meeting vertical line `column` on horizontal line `line`.
    private static double HorizontalJoin(TableBorderGrid grid, int line, int column)
        => Math.Max(column > 0 ? grid.Horizontal(line, column - 1).Width : 0,
            column < grid.Columns ? grid.Horizontal(line, column).Width : 0);

    // Every horizontal segment, centred on its grid line and reaching over half the widest vertical
    // border at each end that is no wider than itself, as Chrome paints collapsed borders.
    private static List<PaintedBox>[] CollapsedLines(TableBorderGrid grid, List<MeasuredTableRow> rows,
        double[] tracks, double left, int sourceOffset)
    {
        var lines = new List<PaintedBox>[rows.Count + 1];
        for (var line = 0; line <= rows.Count; line++)
        {
            var segments = new List<PaintedBox>();
            lines[line] = segments;
            var y = LineY(rows, line);
            var x = left;
            for (var c = 0; c < grid.Columns; c++)
            {
                var next = x + tracks[c];
                var edge = grid.Horizontal(line, c);
                if (edge.Paints)
                {
                    var start = x - Reach(edge, VerticalJoin(grid, line, c));
                    var end = next + Reach(edge, VerticalJoin(grid, line, c + 1));
                    if (end <= start) { x = next; continue; }
                    segments.Add(new PaintedBox(start, y - edge.Width / 2, end - start, edge.Width,
                        new BoxStyle { BorderTop = Stroke(edge) }, edge.Color, 0, SourceOffset: sourceOffset) { IsGridLine = true });
                }
                x = next;
            }
        }
        return lines;
    }

    // A row's vertical segments, centred on their grid lines. A segment at least as wide as the
    // widest horizontal border at a joint covers the joint; a narrower one stops at that border.
    // The next row's segment covers the lower half of an inner joint, unless it is narrower or missing.
    private static List<PaintedBox> VerticalSegments(TableBorderGrid grid, List<MeasuredTableRow> rows, int row,
        double[] tracks, double left, int sourceOffset)
    {
        var segments = new List<PaintedBox>();
        var top = LineY(rows, row);
        var bottom = LineY(rows, row + 1);
        for (var line = 0; line <= grid.Columns; line++)
        {
            var edge = grid.Vertical(row, line);
            if (!edge.Paints) continue;
            var above = HorizontalJoin(grid, row, line);
            var below = HorizontalJoin(grid, row + 1, line);
            var start = edge.Width >= above ? top - above / 2 : top + above / 2;
            var end = edge.Width < below ? bottom - below / 2
                : row == rows.Count - 1 || grid.Vertical(row + 1, line).Width < edge.Width ? bottom + below / 2 : bottom;
            if (end <= start) continue;
            var x = GridX(tracks, left, line);
            segments.Add(new PaintedBox(x - edge.Width / 2, start, edge.Width, end - start,
                new BoxStyle { BorderLeft = Stroke(edge) }, edge.Color, 0, SourceOffset: sourceOffset) { IsGridLine = true });
        }
        return segments;
    }

    private static BorderEdge Stroke(CollapsedEdge edge) => new(edge.Width, true, edge.Color) { Pattern = edge.Pattern };

    // Chrome paints a collapsed row split across pages with cell fragments whose borders are not
    // modelled here; fail rather than paint an approximation.
    // A list's lines would break between page fragments cell by cell; only whole rows move.
    private static FactsPdfException UnsplitListRow(int offset) => Geometry(
        "A table row whose cell holds block content (a list, panel, heading, rule or nested table) and must split across pages is not supported; only rows that fit a page move to the next page whole.", offset);

    private static FactsPdfException UnsplitSpannedRow(int offset) => Geometry(
        "A table row beside a cell with rowspan that must itself split across pages is not supported; page breaks fall between such rows.", offset);

    private static FactsPdfException UnsplitCollapsedRow(int offset) => Geometry(
        "border-collapse:collapse is not implemented for a table row that must split across pages.", offset);

    private static bool HasCellWidth(TableNode table)
    {
        foreach (var row in table.Rows)
            foreach (var cell in row.Cells)
                if (cell.BoxStyle.Width is not null || cell.BoxStyle.MinWidth is not null || cell.BoxStyle.MaxWidth is not null) return true;
        return false;
    }

    private static Edges ResolveEdges(BoxStyle style, double containingWidth, int offset, double? verticalBase = null)
        => new(Checked(style.PaddingLeft.Resolve(containingWidth), offset) + style.BorderLeft.EffectiveWidth,
            Checked(style.PaddingRight.Resolve(containingWidth), offset) + style.BorderRight.EffectiveWidth,
            Checked(style.PaddingTop.Resolve(verticalBase ?? containingWidth), offset) + style.BorderTop.EffectiveWidth,
            Checked(style.PaddingBottom.Resolve(verticalBase ?? containingWidth), offset) + style.BorderBottom.EffectiveWidth);

    private static double Checked(double value, int offset)
    {
        if (!double.IsFinite(value) || value < 0 || value > 14_400)
            throw Geometry("Resolved table length exceeds supported bounds.", offset);
        return value;
    }

    private static FactsPdfException Geometry(string message, int offset) => new("FPDF1302", message, offset);

    // Chrome keeps such a row whole and lets the table's bottom padding and border overflow the page
    // bottom into the margin and the next page; FactsPDF never paints outside the usable page.
    private static FactsPdfException UnkeptRow(int offset) => Geometry(
        "break-inside:avoid last table row must fit a fresh page with its repeated header and the table's bottom padding and border.", offset);
}
