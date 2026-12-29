namespace FactsPDF;

/// <summary>
/// CSS Multi-column Layout 1 for report panels, as Chrome prints it: the column count and width
/// from column-count and column-width (§3.4 pseudo-algorithm), the gap (normal is 1em), balanced
/// columns (column-fill balance, or auto without a height), sequential columns of a fixed height
/// (column-fill auto with a height), column-span:all spanners between column rows and column
/// rules between columns that hold content. Columns are laid out by ordinary block layout as
/// pages of the column's width and height (TextLayout.LayoutFragment), so breaks inside columns
/// follow the same orphans, widows, break-inside and break-before rules as pages; a box split
/// between columns paints as slices.
/// </summary>
/// <remarks>
/// Pagination: a column row that does not fit the rest of the page continues on the next pages
/// (MeasuredFlex.Split): its columns on the first page are as tall as the space left, those on the
/// following pages a fresh page tall, and the last page's columns are balanced, as in Chrome.
/// Content that overflows a fixed or maximum height into extra columns, a spanner nested below a
/// direct child, height or max-height together with spanners and sizing a multi-column container
/// from its content fail with FPDF1201.
/// </remarks>
internal static partial class FlexLayout
{
    // Precision of the balanced column height search (Chrome's layout unit is 1/64 px = 0.0117pt).
    private const double BalancePrecision = 0.001;

    internal static List<MeasuredFlex> MeasureColumns(LayoutColumns step, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation)
    {
        var container = step.Container;
        var box = container.BoxStyle;
        var flex = box.Flex;
        var offset = container.SourceOffset;
        var available = step.ContentWidth;
        var gap = flex.ColumnGap is { } gapLength ? Checked(gapLength.Resolve(available), offset) : container.Style.FontSize;

        // §3.4: the used column count and width.
        int count;
        double width;
        if (flex.ColumnWidth is not { } columnWidth)
        {
            count = flex.ColumnCount ?? 1;
            width = Math.Max(0, (available - (count - 1) * gap) / count);
        }
        else
        {
            var fit = Math.Max(1, (int)Math.Floor((available + gap) / (columnWidth.Value + gap) + 1e-9));
            count = flex.ColumnCount is { } maximum ? Math.Min(maximum, fit) : fit;
            if (count > CssMultiColumnValues.MaxColumns)
                throw new FactsPdfException("FPDF1302",
                    $"column-width would create more than {CssMultiColumnValues.MaxColumns} columns.", offset);
            width = Math.Max(0, (available + gap) / count - gap);
        }

        var height = DefiniteHeight(box, step.VerticalEdges);
        double? maxHeight = box.MaxHeight is { IsPercent: false } upper
            ? Math.Max(0, upper.Value - (box.BorderBoxSizing ? step.VerticalEdges : 0)) : null;

        // Column rows between spanners (column-span:all children).
        var units = new List<MeasuredFlex>();
        var content = new List<BlockChild>();
        var spanners = 0;
        foreach (var child in container.Children)
        {
            cancellation.ThrowIfCancellationRequested();
            if (child is BlockNode { BoxStyle.Flex.ColumnSpanAll: true } spanner)
            {
                spanners++;
                if (content.Count > 0) units.Add(ColumnRow(content, step, count, width, gap, height, maxHeight, beforeSpanner: true, options, resolved, budget, cancellation));
                content = [];
                units.Add(Spanner(spanner, step, options, resolved, budget, cancellation));
                continue;
            }
            RejectNested(child, cancellation);
            content.Add(child);
        }
        if (content.Count > 0) units.Add(ColumnRow(content, step, count, width, gap, height, maxHeight, beforeSpanner: false, options, resolved, budget, cancellation));
        if (spanners > 0 && (height is not null || maxHeight is not null))
            throw new FactsPdfException("FPDF1201",
                "column-span:all inside a multi-column container with a height or max-height is not supported.", offset);
        return units;
    }

    // Column content may not hold another multi-column container (its balancing would repeat for
    // every trial layout of the outer one), a spanner below a direct child, or a forced page break
    // (which in columns would move to the next page, not the next column).
    private static void RejectNested(BlockChild child, CancellationToken cancellation)
    {
        var pending = new Stack<BlockChild>();
        pending.Push(child);
        var root = true;
        while (pending.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var current = pending.Pop();
            if (current is Paragraph paragraph && (paragraph.Style.BreakBefore || paragraph.Style.BreakAfter))
                throw new FactsPdfException("FPDF1201",
                    "A forced page break inside a multi-column container is not supported.", paragraph.SourceOffset);
            if (current is not BlockNode block) continue;
            if (block.BoxStyle.BreakBefore || block.BoxStyle.BreakAfter || block.Style.BreakBefore || block.Style.BreakAfter)
                throw new FactsPdfException("FPDF1201",
                    "A forced page break inside a multi-column container is not supported.", block.SourceOffset);
            if (block.BoxStyle.HasColumnBreak)
                throw new FactsPdfException("FPDF1201",
                    "Column break, avoid-column and break-inside:avoid-page values inside a multi-column container are not supported.", block.SourceOffset);
            if (block.BoxStyle.Flex.IsMultiColumn)
                throw new FactsPdfException("FPDF1201",
                    "A multi-column container inside another multi-column container is not supported.", block.SourceOffset);
            if (!root && block.BoxStyle.Flex.ColumnSpanAll)
                throw new FactsPdfException("FPDF1201",
                    "column-span:all is supported only on direct children of the multi-column container.", block.SourceOffset);
            root = false;
            foreach (var inner in block.Children) pending.Push(inner);
        }
    }

    // A spanner across all columns: laid out at the container's content width.
    private static MeasuredFlex Spanner(BlockNode spanner, LayoutColumns step, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation)
    {
        var fragment = new DocumentRoot { HasLists = true };
        fragment.Children.Add(spanner);
        var fragmentOptions = options with
        {
            PageWidth = step.ContentWidth, PageHeight = options.ContentHeight, Margin = 0, SideMargins = null,
            MaxPages = 1, MaxDisplayCommands = int.MaxValue
        };
        var end = new FragmentEnd();
        List<LayoutPage> pages;
        try
        {
            pages = TextLayout.LayoutFragment(fragment, fragmentOptions, resolved, new LayoutBudget(), end, cancellation);
        }
        catch (FactsPdfException error) when (error.Code == "FPDF1303")
        {
            throw new FactsPdfException("FPDF1302",
                "A column-span:all element taller than the page is not supported.", spanner.SourceOffset);
        }
        var marginBottom = Checked(spanner.BoxStyle.MarginBottom.Resolve(step.ContentWidth), spanner.SourceOffset);
        var spannerHeight = Math.Max(0, end.RootBlockEnd) + marginBottom;
        var slice = Columns(pages, 0, 1, _ => 0, options.ContentHeight, step.X, 0, 0, spannerHeight,
            container: null, budget, options, spanner.SourceOffset);
        return slice with { KeepWhole = true };
    }

    // One row of columns: balanced (or filled to a fixed height, or sequential under column-fill:auto
    // when not preceding a spanner), split between pages when placed.
    private static MeasuredFlex ColumnRow(List<BlockChild> children, LayoutColumns step, int count, double width, double gap,
        double? height, double? maxHeight, bool beforeSpanner, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation)
    {
        var container = step.Container;
        var sequentialAuto = container.BoxStyle.Flex.ColumnFillAuto && !beforeSpanner;
        var offset = container.SourceOffset;
        var fragment = new DocumentRoot { HasLists = true };
        foreach (var child in children) fragment.Children.Add(child);

        // Lays the content out on column pages of the given height (offsets shorten chosen pages);
        // null when it does not fit maxPages columns. Every trial layout is counted, so balancing
        // stays within MaxBalanceTrials layouts of this content.
        var trials = 0;
        List<LayoutPage>? Fit(double pageHeight, int maxPages, Func<int, double>? pageOffset,
            bool rethrowPageLimit = false, bool rejectOrphansWidows = false)
        {
            cancellation.ThrowIfCancellationRequested();
            if (++trials > MaxBalanceTrials)
                throw new FactsPdfException("FPDF1401", "Balancing multi-column content exceeds the layout work limit.", offset);
            var fragmentOptions = options with
            {
                PageWidth = width, PageHeight = pageHeight, Margin = 0, SideMargins = null,
                MaxPages = maxPages, MaxDisplayCommands = int.MaxValue
            };
            try
            {
                var fitEnd = new FragmentEnd();
                var laid = TextLayout.LayoutFragment(fragment, fragmentOptions, resolved, new LayoutBudget(), fitEnd,
                    cancellation, pageOffset);
                if (rejectOrphansWidows && fitEnd.ViolatedOrphansWidows) return null;
                return laid;
            }
            catch (FactsPdfException error) when (error.Code == "FPDF1302" || !rethrowPageLimit && error.Code == "FPDF1303")
            {
                return null;
            }
        }

        // The smallest height in (low, high] at which fits holds (high must hold), by bisection to
        // BalancePrecision and at most MaxBalanceSteps halvings.
        double Balance(double low, double high, Func<double, bool> fits)
        {
            for (var halving = 0; halving < MaxBalanceSteps && high - low > BalancePrecision; halving++)
            {
                var middle = (low + high) / 2;
                if (fits(middle)) high = middle;
                else low = middle;
            }
            return high;
        }

        double columnHeight;
        double layoutHeight;
        List<LayoutPage> pages;
        if (height is { } fixedHeight && container.BoxStyle.Flex.ColumnFillAuto)
        {
            // column-fill:auto with a height fills each column in turn to that height.
            pages = Fit(Math.Max(fixedHeight, 0.001), count, null) ?? throw Overflow(offset);
            columnHeight = fixedHeight;
            layoutHeight = Math.Max(fixedHeight, 0.001);
        }
        else
        {
            // The content in one tall column, then either sequential un-balanced fill or balanced height.
            var end = new FragmentEnd();
            List<LayoutPage>? single;
            try
            {
                single = TextLayout.LayoutFragment(fragment, options with
                {
                    PageWidth = width, PageHeight = TallPage, Margin = 0, SideMargins = null, MaxPages = 1, MaxDisplayCommands = int.MaxValue
                }, resolved, new LayoutBudget(), end, cancellation);
            }
            catch (FactsPdfException error) when (error.Code == "FPDF1303")
            {
                single = null;
            }
            // The content's display commands must fit the conversion's budget before any balancing
            // trial runs: a document too large to print fails at once with FPDF1401.
            var content = single is null ? 0 : CountCommands(single[0]);
            budget.Charge(content, offset, options);
            budget.DisplayCommands -= content;
            if (single is null)
            {
                // Taller than the largest PDF page: no row of columns fits one page, so the content is
                // only ever placed split between pages.
                if (height is not null || maxHeight is not null) throw Overflow(offset);
                return new MeasuredFlex(TallPage, [], [], [], [], KeepWhole: false, Split: (first, fresh) => SplitRows(first, fresh, 0));
            }
            var natural = Math.Max(end.EndY, BalancePrecision);
            if (height is null && sequentialAuto)
            {
                var autoHeight = Math.Max(end.ContentEndY, BalancePrecision);
                var cap = maxHeight is { } mh ? Math.Min(mh, options.ContentHeight) : options.ContentHeight;
                if (autoHeight <= cap + BalancePrecision)
                {
                    columnHeight = autoHeight;
                    layoutHeight = TallPage;
                    pages = single;
                }
                else if (maxHeight is { } bounded)
                {
                    layoutHeight = Math.Max(bounded, BalancePrecision);
                    pages = Fit(layoutHeight, count, null) ?? throw Overflow(offset);
                    columnHeight = bounded;
                }
                else
                {
                    return new MeasuredFlex(TallPage, [], [], [], [], KeepWhole: false, Split: (first, fresh) => SplitRows(first, fresh, 0));
                }
            }
            else
            {
                var limit = height ?? maxHeight;
                var high = limit is { } cap ? Math.Min(cap, natural) : natural;
                if (Fit(Math.Max(high, BalancePrecision), count, null) is null)
                {
                    if (limit is not null) throw Overflow(offset);
                    high = natural;
                }
                var strictOrphansWidows = height is null && Fit(Math.Max(high, BalancePrecision), count, null, rejectOrphansWidows: true) is not null;
                columnHeight = Balance(Math.Max(0, natural / count - BalancePrecision), Math.Max(high, BalancePrecision),
                    h => Fit(h, count, null, rejectOrphansWidows: strictOrphansWidows) is not null);
                layoutHeight = columnHeight;
                // A fixed-height box whose content is taller than every column the balancing may use.
                pages = Fit(columnHeight, count, null, rejectOrphansWidows: strictOrphansWidows) ?? throw new FactsPdfException("FPDF1302",
                    "Multi-column content that overflows a fixed-height box and does not fit the balanced columns is not supported.", offset);
            }
        }
        var rowHeight = height ?? columnHeight;
        var unit = Columns(pages, 0, count, _ => 0, layoutHeight, step.X, width, gap, rowHeight, container, budget, options, offset);
        if (height is not null) return unit with { KeepWhole = false };

        // Placed across pages: the first page's columns take the space left, full pages follow and
        // the last page's columns are balanced.
        return unit with { KeepWhole = false, Split = (first, fresh) => SplitRows(first, fresh, unit.Charged) };

        List<MeasuredFlex> SplitRows(double first, double fresh, int charged)
        {
            budget.DisplayCommands -= charged;
            var shortFirst = Math.Max(0, fresh - first);
            var maxColumns = options.MaxPages <= int.MaxValue / count ? options.MaxPages * count : int.MaxValue;
            var unbalanced = Fit(fresh, maxColumns, index => index < count ? shortFirst : 0, rethrowPageLimit: true)
                ?? throw new FactsPdfException("FPDF1302", "Multi-column content cannot be split between pages.", offset);
            var rows = (unbalanced.Count + count - 1) / count;
            var lastStart = (rows - 1) * count;
            double Offset(int index, double last) => index < count ? shortFirst : index >= lastStart ? fresh - last : 0;
            double lastHeight;
            List<LayoutPage> laid;
            if (sequentialAuto)
            {
                lastHeight = fresh;
                laid = unbalanced;
            }
            else if (rows <= 1)
            {
                var balanced = Balance(0, Math.Max(first, BalancePrecision),
                    h => Fit(fresh, count, _ => fresh - h) is not null);
                var onePage = Fit(fresh, count, _ => fresh - balanced)
                    ?? throw new FactsPdfException("FPDF1302", "Multi-column content cannot be split between pages.", offset);
                return [Columns(onePage, 0, count, _ => fresh - balanced, fresh, step.X, width, gap, balanced, container, budget, options, offset)];
            }
            else
            {
                lastHeight = Balance(0, fresh, h => Fit(fresh, rows * count, index => Offset(index, h)) is not null);
                laid = Fit(fresh, rows * count, index => Offset(index, lastHeight)) ?? unbalanced;
            }
            var slices = new List<MeasuredFlex>(rows);
            for (var r = 0; r < rows; r++)
            {
                var sliceHeight = r == 0 ? first : r == rows - 1 ? lastHeight : fresh;
                slices.Add(Columns(laid, r * count, count, index => Offset(index, lastHeight), fresh, step.X, width, gap,
                    sliceHeight, container, budget, options, offset));
            }
            return slices;
        }
    }

    private const int MaxBalanceSteps = 40;
    private const int MaxBalanceTrials = 160;

    private static int CountCommands(LayoutPage page)
    {
        var commands = page.Images.Count + page.Discs.Count;
        foreach (var box in page.PaintBoxes) commands += box.CommandCount;
        foreach (var run in page.Runs)
            commands += 1 + TextDecorationCommands.Count(run.Style.Decoration) + (run.Style.LinkUri is null ? 0 : 1);
        return commands;
    }

    private static FactsPdfException Overflow(int offset) => new("FPDF1201",
        "Multi-column content that overflows the container's height or max-height into extra columns is not supported.", offset);

    // Assembles the column pages first .. first + count - 1 side by side into one slice: column k
    // at x + k (width + gap), each page's content shifted up by its offset; rules between columns
    // whose right-hand column holds content.
    private static MeasuredFlex Columns(List<LayoutPage> pages, int first, int count, Func<int, double> pageOffset, double pageHeight,
        double x, double width, double gap, double sliceHeight, BlockNode? container, LayoutBudget budget, PdfOptions options, int offset)
    {
        var runs = new List<PlacedText>();
        var boxes = new List<PaintedBox>();
        var images = new List<PlacedImage>();
        var discs = new List<PlacedDisc>();
        List<ClipRegion>? clips = null;
        var commands = 0;
        var filled = new bool[count];
        for (var k = 0; k < count && first + k < pages.Count; k++)
        {
            var page = pages[first + k];
            filled[k] = page.Runs.Count > 0 || page.PaintBoxes.Count > 0 || page.Images.Count > 0 || page.Discs.Count > 0;
        }
        if (container is not null && container.BoxStyle.Flex.ColumnRule is { Solid: true, Hidden: false, Transparent: false } rule)
        {
            var ruleWidth = CssMultiColumnValues.SnappedRuleWidth(rule.Width);
            if (ruleWidth > 0)
            {
                var ruleStyle = BoxStyle.Initial with { BorderLeft = rule with { Width = ruleWidth } };
                for (var k = 1; k < count; k++)
                {
                    if (!filled[k]) continue;
                    var painted = new PaintedBox(x + k * (width + gap) - gap / 2 - ruleWidth / 2, 0, ruleWidth, sliceHeight,
                        ruleStyle, container.Style.Color, 0, SourceOffset: container.SourceOffset);
                    commands += painted.CommandCount;
                    if (painted.CommandCount > 0) boxes.Add(painted);
                }
            }
        }
        for (var k = 0; k < count && first + k < pages.Count; k++)
        {
            var index = first + k;
            var page = pages[index];
            if (page.Effects.Exists(region => region.HoldsItems))
                throw new FactsPdfException("FPDF1201",
                    "Flex items, grid items or floats that overlap one another inside a multi-column container are not supported. Give the content room, or clip it with overflow:hidden.", page.Effects[0].SourceOffset);
            if (page.Effects.Count > 0)
                throw new FactsPdfException("FPDF1201",
                    "opacity below 1 and transforms are not supported inside multi-column containers.", page.Effects[0].SourceOffset);
            var shift = pageOffset(index);
            var dx = x + k * (width + gap);
            var runBase = runs.Count;
            var discBase = discs.Count;
            var imageBase = images.Count;
            var clipBase = clips?.Count ?? 0;
            foreach (var box in page.PaintBoxes.OrderBy(box => box.Order))
            {
                // A continuation slice starts at the top margin, above a shortened column: clip it.
                var placed = box with { X = box.X + dx, Top = box.Top - shift, Clip = box.Clip > 0 ? box.Clip + clipBase : 0 };
                if (placed.Top < 0) placed = placed with { Height = Math.Max(0, placed.Height + placed.Top), Top = 0 };
                commands += placed.CommandCount;
                boxes.Add(placed);
            }
            foreach (var run in page.Runs)
            {
                commands += 1 + TextDecorationCommands.Count(run.Style.Decoration) + (run.Style.LinkUri is null ? 0 : 1);
                runs.Add(run with { X = run.X + dx, Baseline = run.Baseline - pageHeight + shift });
            }
            foreach (var image in page.Images)
            {
                commands++;
                images.Add(image with { X = image.X + dx, Top = image.Top - shift });
            }
            foreach (var disc in page.Discs)
            {
                commands++;
                discs.Add(disc with { X = disc.X + dx, Y = disc.Y - pageHeight + shift });
            }
            if (page.Clips.Count > 0)
            {
                clips ??= [];
                foreach (var clip in page.Clips)
                    clips.Add(FlexLayout.ShiftClip(clip, dx, -shift, clampTop: true,
                        runBase, discBase, imageBase, clipBase));
            }
        }
        budget.Charge(commands, offset, options);
        return new(sliceHeight, runs, boxes, images, discs, KeepWhole: false, Charged: commands, Clips: clips);
    }
}
