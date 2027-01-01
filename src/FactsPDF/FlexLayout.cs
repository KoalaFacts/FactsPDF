namespace FactsPDF;

/// <summary>
/// One measured flex line (or a whole flex container, or one column item), ready to place at a
/// page cursor. X coordinates are on the page; tops are relative to the unit's top; baselines and
/// disc centres are relative PDF coordinates that the caller offsets by <c>PageHeight - lineTop</c>.
/// </summary>
/// Split, when set, lays the unit out again across pages: given the height left on the current
/// page and the height of a fresh page it returns one slice per page (the first exactly as tall as
/// the space left, the middle ones a fresh page tall). Charged is the display commands the unit
/// charged to the budget, refunded when it is split instead.
internal sealed record MeasuredFlex(double Height, List<PlacedText> Runs, List<PaintedBox> PaintBoxes,
    List<PlacedImage> Images, List<PlacedDisc> Discs, bool KeepWhole,
    Func<double, double, List<MeasuredFlex>>? Split = null, int Charged = 0,
    List<ClipRegion>? Clips = null)
{
    /// <summary>Items painted whole, one after the other, where they overlap (see FlexLayout.PaintLayers).</summary>
    internal List<EffectRegion>? Regions { get; init; }

    /// <summary>The right-most border-box edge of the items and the blocks in them, painted or not (print shrink).</summary>
    internal double LayoutRight { get; init; } = double.NegativeInfinity;

    /// <summary>
    /// The first baseline of a flex container below the unit's top (CSS Flexible Box Layout 1 section
    /// 8.5), on the unit that holds its first line; NaN on any other unit and on grid rows.
    /// </summary>
    internal double FirstBaseline { get; init; } = double.NaN;

    /// <summary>The whole row ends on this slice's page, but for bottom margins of its items that are cut off there.</summary>
    internal bool CutsMargins { get; init; }

    /// <summary>What waits for the unit to land on the page.</summary>
    internal Holds? Holds { get; init; }
}

/// <summary>
/// CSS Flexible Box Layout (§9) for report flex containers: every flex-direction and flex-wrap
/// value; flex base sizes from flex-basis, the main size or the content; the flexible-length
/// resolution loop with min/max clamping and automatic minimum sizes, per line; auto margins,
/// justify-content, gaps, align-content, align-items/align-self (stretch, start, end, center,
/// first and last baseline, safe positions) and order. Each item's content is laid out by the
/// ordinary block layout at its resolved size, on one page.
/// </summary>
/// <remarks>
/// Pagination: the lines of a multi-line row container with an automatic height, and the items of
/// a column container with an automatic height, are separate units that the page may break
/// between (a unit itself moves whole, as a browser moves a line of short items). Any container
/// whose visual order differs from document order (order, wrap-reverse, column-reverse), or whose
/// lines or items share a definite or minimum cross or main size, is one unit. Text, markers and
/// figures are always emitted in document order, so the Tagged PDF reading order follows the DOM
/// as a browser's does; boxes paint in order-modified document order.
/// </remarks>
internal static partial class FlexLayout
{
    private const double Epsilon = 0.000001;
    // The page an item taller than the usable page height is measured on: the largest PDF page.
    private const double TallPage = 14_400;

    private sealed class Item
    {
        public required BlockChild Child;
        public required int SourceOffset;
        public required BoxStyle Box;
        public int DomIndex; // position among the container's children
        public int PaintRank; // the place Chrome paints it at, where that is not its place in the unit
        public bool BesidePositioned; // a relatively positioned inline element may lie in it (BlockNode.HoldsPositionedInline)
        public double MarginLeft, MarginRight, MarginTop, MarginBottom;
        public bool AutoLeft, AutoRight;
        public double Edges; // horizontal padding and borders
        public double VerticalEdges; // vertical padding and borders (column containers)
        public double ContainerWidth; // what the item's percentages resolve against
        public double Base, Hypothetical, Min, Max, Target; // main sizes, content box
        public double MainExtra; // main-axis padding, borders and margins
        public bool Frozen;
        public double LayoutWidth; // the content-box width the item is laid out at
        public double ContentHeight; // a column item's content-box height at its laid-out width
        public double OuterHeight, Baseline, LastBaseline, CrossOffset;
        public double LineTop; // the top of the item's line (column: of its margin box) in its unit
        public double X; // the left edge of the item's margin box on the page
        public FlexAlign Align;
        public bool Unsplittable = true;
        public FragmentOutput? Output;
        public ImageLayout.Geometry Image;
        public double ImageWidth, ImageHeight;
        public double Outer => Target + Edges + MarginLeft + MarginRight;
        public double OuterCross => LayoutWidth + Edges + MarginLeft + MarginRight;
        public double OuterMain => Target + MainExtra;
    }

    private sealed class FragmentOutput
    {
        public required LayoutPage Page;
        public required double PageHeight;
    }

    /// <summary>Whether a measured unit holds nothing at all; the page cursor skips it.</summary>
    internal static bool IsEmpty(MeasuredFlex measured) =>
        measured.Height == 0 && measured.Runs.Count == 0 && measured.PaintBoxes.Count == 0 &&
        measured.Images.Count == 0 && measured.Discs.Count == 0 && measured.Holds is null;

    /// <summary>
    /// Lays out a flex container's items and returns its placement units in page order, with the
    /// gap the caller puts between consecutive units (dropped where a unit starts a new page).
    /// </summary>
    internal static List<MeasuredFlex> Measure(LayoutFlexLine line, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation, out double unitGap)
    {
        var container = line.Container;
        var flex = container.BoxStyle.Flex;
        var items = new List<Item>(container.Children.Count);
        for (var i = 0; i < container.Children.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var item = CreateItem(container.Children[i], line.ContentWidth, cancellation);
            // A row item with a flex-basis has its width from that, whatever the ratio says.
            if (container.BoxStyle.Floats != FloatRole.Row
                && (flex.Direction is FlexFlowDirection.Column or FlexFlowDirection.ColumnReverse || item.Box.Flex.Basis is null))
                RefuseRatioWidth(item);
            item.DomIndex = i;
            item.BesidePositioned = container.HoldsPositionedInline;
            items.Add(item);
        }
        if (container.BoxStyle.Floats == FloatRole.Row)
        {
            unitGap = 0;
            return MeasureFloats(line, items, options, resolved, budget, cancellation);
        }
        // order: a stable sort, so equal orders keep document order.
        var moved = false;
        for (var i = 1; i < items.Count && !moved; i++)
            moved = items[i].Box.Flex.Order < items[i - 1].Box.Flex.Order;
        if (moved)
            items.Sort(static (a, b) => a.Box.Flex.Order != b.Box.Flex.Order
                ? a.Box.Flex.Order.CompareTo(b.Box.Flex.Order) : a.DomIndex.CompareTo(b.DomIndex));
        return flex.Direction is FlexFlowDirection.Column or FlexFlowDirection.ColumnReverse
            ? MeasureColumn(line, items, moved, options, resolved, budget, cancellation, out unitGap)
            : MeasureRow(line, items, moved, options, resolved, budget, cancellation, out unitGap);
    }

    // A gap between lines (row containers) or items (column containers): a percentage resolves
    // against the container's definite height, and against zero when the height is automatic.
    private static double BlockGap(CssLength? gap, double? definiteHeight, int offset) =>
        gap is { } length ? Checked(length.Resolve(definiteHeight ?? 0), offset) : 0;

    private static double? DefiniteHeight(BoxStyle box, double verticalEdges) =>
        box.Height is { } height ? Math.Max(0, height.Value - (box.BorderBoxSizing ? verticalEdges : 0)) : null;

    private static double MinimumHeight(BoxStyle box, double verticalEdges) =>
        box.MinHeight is { } min ? Math.Max(0, min.Value - (box.BorderBoxSizing ? verticalEdges : 0)) : 0;

    // Breaks items (in order-modified document order) into flex lines: an item starts a new line
    // when its outer hypothetical main size and the gap no longer fit; a line always takes at
    // least one item. A single-line container has one line.
    // Chrome holds a size in 1/64 px and rounds a percentage down to one, so 50% and three times
    // 16.666667% fit one line, although they add up to more than 100%. A size from a percentage is
    // taken that way here (seen in Chrome at thirteen container widths); others are left exact.
    private static List<List<Item>> CollectLines(List<Item> items, bool multiLine, double size, double gap)
    {
        var lines = new List<List<Item>>(multiLine ? 4 : 1);
        if (!multiLine)
        {
            lines.Add(items);
            return lines;
        }
        List<Item>? current = null;
        var used = 0d;
        foreach (var item in items)
        {
            var outer = item.Hypothetical + item.MainExtra;
            if (item.Box.Flex.Basis is { IsPercent: true } || item.Box.Width is { IsPercent: true } || item.Box.MaxWidth is { IsPercent: true })
                outer = Math.Min(outer, Math.Floor(outer / 0.75 * 64 + 1e-6) / 64 * 0.75);
            if (current is null || used + gap + outer > size + Epsilon)
            {
                current = [];
                lines.Add(current);
                used = outer;
            }
            else used += gap + outer;
            current.Add(item);
        }
        return lines;
    }

    // Free space along the main axis, as (leading, between) measured from the main start.
    // reverse is a reverse flex direction; fromRight is a row whose main start is its right edge (a reverse row,
    // or a row in right-to-left content).
    private static (double Leading, double Between) Distribute(FlexJustify justify, double free, int count,
        bool reverse, bool column, bool fromRight, bool safe = false)
    {
        if (free < 0)
        {
            // Negative free space (an overflowing row line): a safe position and the distributed
            // values fall back to the start (space-between: flex-start); positions apply unsafely.
            if (safe) justify = FlexJustify.Start;
            if (justify is FlexJustify.SpaceBetween or FlexJustify.Normal) justify = FlexJustify.FlexStart;
        }
        else if (free == 0) return (0d, 0d);
        var atEnd = justify switch
        {
            FlexJustify.FlexEnd => true,
            // start and end follow the writing direction: start is the main end of a reverse direction.
            // left and right are the physical sides of a row; a column takes both as start.
            FlexJustify.Start => reverse,
            FlexJustify.End => !reverse,
            FlexJustify.Left => column ? reverse : fromRight,
            FlexJustify.Right => column ? reverse : !fromRight,
            _ => false
        };
        return justify switch
        {
            FlexJustify.Center => (free / 2, 0d),
            FlexJustify.SpaceBetween => count > 1 ? (0d, free / (count - 1)) : (0d, 0d),
            FlexJustify.SpaceAround => (free / count / 2, free / count),
            FlexJustify.SpaceEvenly => (free / (count + 1), free / (count + 1)),
            _ => (atEnd ? free : 0d, 0d)
        };
    }

    // align-content: the cross offsets of the lines from the cross start (stretch grows them).
    // reverse is wrap-reverse, whose cross start is the physical end.
    private static void DistributeLines(FlexLineAlign align, double free, double[] cross, double[] offsets,
        double gap, bool reverse)
    {
        var count = cross.Length;
        double leading = 0, between = 0;
        if (free > Epsilon)
        {
            switch (align)
            {
                case FlexLineAlign.Stretch:
                    for (var i = 0; i < count; i++) cross[i] += free / count;
                    break;
                case FlexLineAlign.FlexEnd: leading = free; break;
                case FlexLineAlign.Start: leading = reverse ? free : 0; break;
                case FlexLineAlign.End: leading = reverse ? 0 : free; break;
                case FlexLineAlign.Center: leading = free / 2; break;
                case FlexLineAlign.SpaceBetween: between = count > 1 ? free / (count - 1) : 0; break;
                case FlexLineAlign.SpaceAround: leading = free / count / 2; between = free / count; break;
                case FlexLineAlign.SpaceEvenly: leading = between = free / (count + 1); break;
            }
        }
        var position = leading;
        for (var i = 0; i < count; i++)
        {
            offsets[i] = position;
            position += cross[i] + gap + between;
        }
    }

    private static MeasuredFlex Combine(List<List<Item>> lines, double height, bool wrapReverse, PdfOptions options,
        LayoutBudget budget, CancellationToken cancellation)
    {
        if (lines.Count == 1)
            return Assemble(lines[0], height, options, budget, cancellation, baseline: BaselineItem(lines, wrapReverse, row: true));
        var all = new List<Item>();
        foreach (var items in lines) all.AddRange(items);
        // A browser breaks between the lines of a container that does not fit the page.
        return Assemble(all, height, options, budget, cancellation, keepWhole: false, baseline: BaselineItem(lines, wrapReverse, row: true));
    }

    private static MeasuredFlex MeasureRowLines(List<List<Item>> lines, double[] cross, double[] offsets, double height,
        bool wrapReverse, PdfOptions options, LayoutBudget budget, CancellationToken cancellation)
    {
        for (var i = 0; i < lines.Count; i++)
        {
            var top = wrapReverse ? height - offsets[i] - cross[i] : offsets[i];
            foreach (var item in lines[i]) item.LineTop = top;
        }
        return Combine(lines, height, wrapReverse, options, budget, cancellation);
    }

    private static List<MeasuredFlex> MeasureRow(LayoutFlexLine line, List<Item> ordered, bool moved, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation, out double unitGap)
    {
        var container = line.Container;
        var containerBox = container.BoxStyle;
        var flex = containerBox.Flex;
        var offset = container.SourceOffset;
        var width = line.ContentWidth;
        var usableHeight = options.ContentHeight;
        var reverse = flex.Direction == FlexFlowDirection.RowReverse;
        var fromRight = reverse != container.Style.RightToLeft;
        var multiLine = flex.Wrap != FlexWrapMode.NoWrap;
        var wrapReverse = flex.Wrap == FlexWrapMode.WrapReverse;
        var gap = Checked(flex.ColumnGap?.Resolve(width) ?? 0, offset);
        var definite = DefiniteHeight(containerBox, line.VerticalEdges);
        var minimum = MinimumHeight(containerBox, line.VerticalEdges);
        var lineGap = multiLine ? BlockGap(flex.RowGap, definite, offset) : 0;

        // Flex base and hypothetical main sizes (content-box widths).
        foreach (var item in ordered)
        {
            cancellation.ThrowIfCancellationRequested();
            SizeItem(item, width, options, resolved, cancellation);
            item.MainExtra = item.Edges + item.MarginLeft + item.MarginRight;
            item.Align = item.Box.Flex.AlignSelf ?? flex.AlignItems;
            if (wrapReverse && item.Align == FlexAlign.LastBaseline)
                throw new FactsPdfException("FPDF1201",
                    "last baseline alignment in a wrap-reverse flex container is not supported.", item.SourceOffset);
        }
        var lines = CollectLines(ordered, multiLine, width, gap);
        RankPaint(lines, reverse, wrapReverse);
        var cross = new double[lines.Count];
        var ascents = new double[lines.Count];
        for (var l = 0; l < lines.Count; l++)
        {
            var items = lines[l];
            var available = width - gap * Math.Max(0, items.Count - 1);
            ResolveFlexibleLengths(items, available, cancellation);
            var used = 0d;
            foreach (var item in items) used += item.Outer;
            var free = available - used;
            // Items that cannot shrink further overflow the line, as in a browser: justify-content
            // places them (unsafe center and end move them past the start edge, safe falls back to
            // start). space-around and space-evenly fall back to a centring that is not probed.
            if (free < -0.001 && flex.JustifyContent is FlexJustify.SpaceAround or FlexJustify.SpaceEvenly)
                throw new FactsPdfException("FPDF1302",
                    "Flex items that overflow their line with justify-content space-around or space-evenly are not supported.", offset);
            if (free > -0.001 && free < 0) free = 0;

            // Main-axis placement: auto margins take the free space first, then justify-content.
            var autoMargins = 0;
            foreach (var item in items) autoMargins += (item.AutoLeft ? 1 : 0) + (item.AutoRight ? 1 : 0);
            if (autoMargins > 0 && free > 0)
            {
                var share = free / autoMargins;
                foreach (var item in items)
                {
                    if (item.AutoLeft) item.MarginLeft = share;
                    if (item.AutoRight) item.MarginRight = share;
                }
                free = 0;
            }
            var (leading, between) = Distribute(flex.JustifyContent, free, items.Count, reverse, column: false, fromRight, flex.JustifySafe);

            // Lay every item out at its resolved width to find its height and baselines.
            var position = leading;
            foreach (var item in items)
            {
                cancellation.ThrowIfCancellationRequested();
                item.X = fromRight ? line.X + width - position - item.Outer : line.X + position;
                position += item.Outer + gap + between;
                item.LayoutWidth = item.Target;
                LayoutItem(item, options, resolved, usableHeight, stretchedHeight: null, cancellation);
            }
            (cross[l], ascents[l]) = NaturalCross(items);
        }

        // Cross sizes: a single line fills the container's definite height (or its minimum); the
        // lines of a multi-line container keep their own sizes and share any free space by
        // align-content.
        var offsets = new double[lines.Count];
        double height;
        var freeCross = 0d;
        if (!multiLine)
        {
            // Items taller than a fixed-height container overflow it, aligned unsafely as in a browser.
            if (definite is { } fixedHeight) cross[0] = fixedHeight;
            else cross[0] = Math.Max(cross[0], minimum);
            height = cross[0];
        }
        else
        {
            var content = lineGap * (lines.Count - 1);
            foreach (var size in cross) content += size;
            height = definite ?? Math.Max(content, minimum);
            freeCross = height - content;
            if (freeCross < -Epsilon)
                throw new FactsPdfException("FPDF1302",
                    "Flex lines are taller than their fixed-height flex container.", offset);
            DistributeLines(flex.AlignContent, freeCross, cross, offsets, lineGap, wrapReverse);
        }
        // The lines of an automatic-height container in document order are page units of their own,
        // and so is the one line of an automatic-height single-line container: a unit that does not
        // fit the page is split between pages (Splittable). Any other container is one unit.
        var ownUnits = definite is null && (multiLine && !moved && !wrapReverse && freeCross <= Epsilon
            || !multiLine && minimum <= cross[0] + Epsilon);
        for (var l = 0; l < lines.Count; l++)
        {
            if (!ownUnits && cross[l] > usableHeight + Epsilon)
                throw new FactsPdfException("FPDF1302",
                    "A flex line of a container a browser would keep together is taller than the usable page height.", offset);
            AlignCross(lines[l], cross[l], ascents[l], options, resolved, usableHeight, cancellation, wrapReverse);
        }

        var result = new List<MeasuredFlex>(lines.Count);
        if (ownUnits)
        {
            for (var l = 0; l < lines.Count; l++)
                result.Add(Splittable(Assemble(lines[l], cross[l], options, budget, cancellation, baseline: l == 0 ? BaselineItem(lines, wrapReverse: false, row: true) : null), lines[l], options, resolved, budget, cancellation));
            unitGap = lines.Count > 1 ? lineGap : 0;
            return result;
        }
        if (height > usableHeight + Epsilon)
            throw new FactsPdfException("FPDF1302",
                "A flex container whose lines a browser would keep together is taller than the usable page height.", offset);
        result.Add(MeasureRowLines(lines, cross, offsets, height, wrapReverse, options, budget, cancellation));
        unitGap = 0;
        return result;
    }

    private static List<MeasuredFlex> MeasureColumn(LayoutFlexLine line, List<Item> ordered, bool moved, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation, out double unitGap)
    {
        var container = line.Container;
        var containerBox = container.BoxStyle;
        var flex = containerBox.Flex;
        var offset = container.SourceOffset;
        var width = line.ContentWidth;
        var usableHeight = options.ContentHeight;
        var reverse = flex.Direction == FlexFlowDirection.ColumnReverse;
        var multiLine = flex.Wrap != FlexWrapMode.NoWrap;
        var wrapReverse = flex.Wrap == FlexWrapMode.WrapReverse;
        var definite = DefiniteHeight(containerBox, line.VerticalEdges);
        var minimum = MinimumHeight(containerBox, line.VerticalEdges);
        double? maximum = containerBox.MaxHeight is { } max
            ? Math.Max(0, max.Value - (containerBox.BorderBoxSizing ? line.VerticalEdges : 0)) : null;
        if (multiLine && definite is null && maximum is not null)
            throw new FactsPdfException("FPDF1201",
                "max-height on a multi-line column flex container with an automatic height is not supported.", offset);
        var mainGap = BlockGap(flex.RowGap, definite, offset);
        var crossGap = Checked(flex.ColumnGap?.Resolve(width) ?? 0, offset);

        // The column of a fieldset with a legend (FieldsetLegend) is padded to the fieldset's content box,
        // which holds the legend; the body is the fieldset's border box, so it lies over that padding.
        var legendFirst = flex.LegendFirst && ordered.Count == 2;
        var bodyInset = legendFirst ? containerBox.PaddingLeft.Value : 0;
        foreach (var item in ordered)
        {
            cancellation.ThrowIfCancellationRequested();
            item.Align = item.Box.Flex.AlignSelf ?? flex.AlignItems;
            SizeColumnItem(item, legendFirst && item == ordered[1] ? width + bodyInset + containerBox.PaddingRight.Value : width,
                definite, multiLine, options, resolved, usableHeight, cancellation);
        }

        // Lines break only at a definite height; an automatic height holds every item in one line.
        var lines = CollectLines(ordered, multiLine && definite is not null, definite ?? 0, mainGap);
        RankPaint(lines, reverse, wrapReverse);
        double innerMain;
        if (definite is { } fixedHeight) innerMain = fixedHeight;
        else
        {
            var sum = mainGap * Math.Max(0, ordered.Count - 1);
            foreach (var item in ordered) sum += item.Hypothetical + item.MainExtra;
            innerMain = Math.Max(minimum, maximum is { } cap ? Math.Min(sum, cap) : sum);
        }
        var anyFree = false;
        foreach (var items in lines)
        {
            var available = innerMain - mainGap * Math.Max(0, items.Count - 1);
            ResolveFlexibleLengths(items, available, cancellation);
            var used = 0d;
            foreach (var item in items) used += item.OuterMain;
            var free = available - used;
            if (free < -0.001)
                throw new FactsPdfException("FPDF1302",
                    "Flex items cannot shrink below their content heights to fit the column flex container.", offset);
            free = Math.Max(0, free);
            anyFree |= free > Epsilon;
            var (leading, between) = Distribute(flex.JustifyContent, free, items.Count, reverse, column: true, fromRight: false);
            var position = leading;
            foreach (var item in items)
            {
                cancellation.ThrowIfCancellationRequested();
                item.LineTop = reverse ? innerMain - position - item.OuterMain : position;
                position += item.OuterMain + mainGap + between;
                // The item takes its used main size as a definite height.
                if (Math.Abs(item.Target - item.ContentHeight) > Epsilon)
                    LayoutItem(item, options, resolved, usableHeight, item.Target + item.VerticalEdges, cancellation,
                        definiteHeight: true);
            }
        }

        // Cross axis: a single line is the container's width; the lines of a multi-line container are
        // as wide as their widest item and share the free width by align-content.
        var cross = new double[lines.Count];
        var offsets = new double[lines.Count];
        if (!multiLine) cross[0] = width;
        else
        {
            var content = crossGap * (lines.Count - 1);
            for (var l = 0; l < lines.Count; l++)
            {
                foreach (var item in lines[l]) cross[l] = Math.Max(cross[l], item.OuterCross);
                content += cross[l];
            }
            if (content > width + 0.001)
                throw new FactsPdfException("FPDF1302",
                    "The lines of a column flex container are wider than the container.", offset);
            DistributeLines(flex.AlignContent, Math.Max(0, width - content), cross, offsets, crossGap, wrapReverse);
        }
        for (var l = 0; l < lines.Count; l++)
        {
            var lineLeft = line.X + (wrapReverse ? width - offsets[l] - cross[l] : offsets[l]);
            foreach (var item in lines[l]) item.X = lineLeft + ColumnCrossOffset(item, cross[l], wrapReverse);
        }

        if (legendFirst)
        {
            var legend = ordered[0];
            ordered[1].X = line.X - bodyInset;
            // Without auto margins a physical text-align (left, center, right; not start, end or -webkit-*) places the
            // legend's box: Chrome moves it by half the room its border box leaves in the fieldset's content
            // box, keeping its left margin, or puts its margin box at the right edge.
            if (!legend.AutoLeft && !legend.AutoRight && legend.Child is BlockNode { Style: { Alignment: var alignment } style }
                && (style.Direction & (TextDirection.PhysicalAlign | TextDirection.BlockAlign)) == TextDirection.PhysicalAlign)
            {
                var box = legend.LayoutWidth + legend.Edges;
                if (alignment == TextAlignment.Center) legend.X = line.X + (width - box) / 2;
                else if (alignment == TextAlignment.Right) legend.X = line.X + width - legend.MarginRight - box - legend.MarginLeft;
            }
            innerMain = PlaceLegend(legend, ordered[1], mainGap);
        }
        var result = new List<MeasuredFlex>(ordered.Count);
        // The items of an automatic-height column in document order are page units of their own.
        if (!multiLine && !moved && !reverse && definite is null && !anyFree && !legendFirst)
        {
            var one = new List<Item>(1);
            foreach (var item in ordered)
            {
                if (item.OuterMain > usableHeight + Epsilon)
                    throw new FactsPdfException("FPDF1302",
                        "A flex item is taller than the usable page height; flex items are not split across pages.", item.SourceOffset);
                item.LineTop = 0;
                one.Clear();
                one.Add(item);
                result.Add(Assemble(one, item.OuterMain, options, budget, cancellation, baseline: result.Count == 0 ? item : null));
            }
            unitGap = mainGap;
            return result;
        }
        if (innerMain > usableHeight + Epsilon)
            throw new FactsPdfException("FPDF1302",
                "A column flex container whose items a browser would keep together is taller than the usable page height.", offset);
        var all = new List<Item>(ordered.Count);
        foreach (var items in lines) all.AddRange(items);
        result.Add(Assemble(all, innerMain, options, budget, cancellation, all.Count > 1 ? false : null, baseline: BaselineItem(lines, wrapReverse, row: false)));
        unitGap = 0;
        return result;
    }

    // A fieldset's legend and body (FieldsetLegend), laid out one below the other: moves the body up so that
    // its top border is centred on the legend, with its content still below the legend and the legend's
    // bottom margin, and cuts the top border behind the legend. Returns the height of the two.
    private static double PlaceLegend(Item legend, Item body, double marginBottom)
    {
        var border = body.Box.BorderTop.EffectiveWidth;
        var height = legend.OuterMain;
        // Chrome reserves the taller of the legend and the border, and centres the other on it.
        var boxTop = Math.Max(0, (height - border) / 2);
        legend.LineTop = Math.Max(0, (border - height) / 2);
        body.LineTop = Math.Max(height, border) + marginBottom - border;
        // The legend is painted over the body.
        legend.PaintRank = 1;
        var rise = body.LineTop - boxTop;
        if (body.Output is { Page: var page })
        {
            var at = -1;
            for (var i = 0; i < page.PaintBoxes.Count; i++)
                if (page.PaintBoxes[i].SourceOffset == body.SourceOffset && (at < 0 || page.PaintBoxes[i].Order < page.PaintBoxes[at].Order)) at = i;
            if (at >= 0)
            {
                var box = page.PaintBoxes[at];
                box = box with { Top = box.Top - rise, Height = box.Height + rise };
                var gapLeft = legend.X + legend.MarginLeft - body.X;
                var gapRight = gapLeft + legend.LayoutWidth + legend.Edges;
                if (border > 0 && !box.Style.BorderTop.Transparent && gapRight > gapLeft + Epsilon)
                {
                    // The border is painted on both sides of the legend: the box keeps its background and its
                    // other borders, and two copies without a background are clipped to the band of the top
                    // border on either side. The copies keep every border, so the top one is drawn as it is
                    // in the whole box (its dashes, and its corners with the side borders).
                    var top = box.Style.BorderTop;
                    var clips = page.WritableClips;
                    var only = box.Style with
                    {
                        BackgroundColor = null, Gradient = null, BackgroundImage = null, Outline = BorderEdge.Initial,
                        Effects = BoxStyle.Initial.Effects, ControlMark = BoxStyle.Initial.ControlMark,
                    };
                    page.PaintBoxes[at] = box with { Style = box.Style with { BorderTop = top with { Transparent = true } } };
                    clips.Add(new ClipRegion(box.X - 1, box.Top - 1, gapLeft - box.X + 1, border + 2, true, true, 0, 0, 0, 0, 0, 0));
                    page.PaintBoxes.Add(box with { Style = only, Clip = clips.Count });
                    clips.Add(new ClipRegion(gapRight, box.Top - 1, box.X + box.Width + 1 - gapRight, border + 2, true, true, 0, 0, 0, 0, 0, 0));
                    page.PaintBoxes.Add(box with { Style = only, Clip = clips.Count });
                }
                else page.PaintBoxes[at] = box;
            }
        }
        return body.LineTop + body.OuterMain;
    }

    // The horizontal offset of a column item's margin box in its line: cross auto margins take the
    // free width, otherwise align-self places it (baselines run across the cross axis here, so
    // first baseline is flex-start and last baseline flex-end).
    private static double ColumnCrossOffset(Item item, double lineWidth, bool wrapReverse)
    {
        var free = lineWidth - item.OuterCross;
        if (free > Epsilon && (item.AutoLeft || item.AutoRight))
            return item.AutoLeft ? (item.AutoRight ? free / 2 : free) : 0;
        var align = item.Align;
        if (free < -Epsilon && align is FlexAlign.SafeCenter or FlexAlign.SafeEnd or FlexAlign.SafeFlexStart or FlexAlign.SafeFlexEnd)
            return 0;
        return align switch
        {
            FlexAlign.Start => 0,
            FlexAlign.End or FlexAlign.SafeEnd => free,
            FlexAlign.Center or FlexAlign.SafeCenter => free / 2,
            FlexAlign.FlexEnd or FlexAlign.SafeFlexEnd or FlexAlign.LastBaseline => wrapReverse ? 0 : free,
            // flex-start, first baseline and a stretch that cannot stretch (a definite width).
            _ => wrapReverse ? free : 0
        };
    }

    // A column item: its width (stretched, specified or fit-content), its content height at that
    // width, and its flex base, hypothetical, minimum and maximum main sizes (content-box heights).
    private static void SizeColumnItem(Item item, double width, double? definite, bool multiLine, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, double usableHeight,
        CancellationToken cancellation)
    {
        if (item.Child is ImageNode or TableNode)
            throw new FactsPdfException("FPDF1201",
                "Images and tables are not supported as items of a column flex container.", item.SourceOffset);
        var box = item.Box;
        var offset = item.SourceOffset;
        var flex = box.Flex;
        item.ContainerWidth = width;
        item.Edges = item.Child is BlockNode
            ? Checked(box.PaddingLeft.Resolve(width), offset) + Checked(box.PaddingRight.Resolve(width), offset)
                + box.BorderLeft.EffectiveWidth + box.BorderRight.EffectiveWidth
            : 0;
        item.VerticalEdges = item.Child is BlockNode ? BorderAndPaddingHeight(box, width) : 0;
        var align = item.Align;
        var sizing = box.BorderBoxSizing ? item.Edges : 0;
        double WidthOf(CssLength length) => Math.Max(0, Checked(length.Resolve(width), offset) - sizing);
        var available = Math.Max(0, width - item.MarginLeft - item.MarginRight - item.Edges);
        var stretched = align == FlexAlign.Stretch && box.Width is null && !item.AutoLeft && !item.AutoRight;
        if (stretched && multiLine)
            throw new FactsPdfException("FPDF1201",
                "A stretched item (align-self stretch with an automatic width) in a multi-line column flex container is not supported; give it a width or another align-self.",
                offset);
        double used;
        if (box.Width is { } specified) used = WidthOf(specified);
        else if (stretched) used = available;
        else
        {
            var (min, max) = item.Child is BlockNode node ? ContentSizes(node, options, resolved, cancellation)
                : Intrinsic.Of(item.Child, options, resolved, cancellation);
            used = Math.Min(max, Math.Max(min, available));
        }
        if (box.MaxWidth is { } upper) used = Math.Min(used, WidthOf(upper));
        if (box.MinWidth is { } lower) used = Math.Max(used, WidthOf(lower));
        item.LayoutWidth = used;

        // The content height at that width, without the item's own height constraints.
        LayoutItem(item, options, resolved, usableHeight, stretchedHeight: null, cancellation, definiteHeight: true);
        item.ContentHeight = Math.Max(0, item.OuterHeight - item.MarginTop - item.MarginBottom - item.VerticalEdges);
        item.MainExtra = item.VerticalEdges + item.MarginTop + item.MarginBottom;
        var verticalSizing = box.BorderBoxSizing ? item.VerticalEdges : 0;
        double? HeightOf(CssLength? length) => length is not { } value ? null
            : value.IsPercent && definite is null ? null
            : (double?)Math.Max(0, Checked(value.Resolve(definite ?? 0), offset) - verticalSizing);
        var specifiedHeight = HeightOf(box.Height);
        // flex-basis (a percentage of an automatic height is content), else a definite height, else the content.
        item.Base = flex.Basis is { } basis && !flex.BasisContent && HeightOf(basis) is { } basisHeight ? basisHeight
            : !flex.BasisContent && flex.Basis is null && specifiedHeight is { } heightBasis ? heightBasis
            : item.ContentHeight;
        item.Max = HeightOf(box.MaxHeight) ?? double.PositiveInfinity;
        if (HeightOf(box.MinHeight) is { } minHeight) item.Min = minHeight;
        else if (box.IsScrollContainer) item.Min = 0;
        else
        {
            // The automatic minimum size: the content height, or the specified height when smaller.
            var suggestion = item.ContentHeight;
            if (specifiedHeight is { } specifiedMin) suggestion = Math.Min(suggestion, specifiedMin);
            item.Min = Math.Min(suggestion, item.Max);
        }
        item.Hypothetical = Math.Max(item.Min, Math.Min(item.Max, item.Base));
    }

    // The line's natural cross size: its tallest item, or the extents of its first- and
    // last-baseline-aligned items, and the largest first baseline among them.
    private static (double Natural, double MaxAscent) NaturalCross(List<Item> items)
    {
        double natural = 0, maxAscent = 0, maxDescent = 0, lastAscent = 0, lastDescent = 0;
        foreach (var item in items)
        {
            natural = Math.Max(natural, item.OuterHeight);
            if (item.Align == FlexAlign.Baseline)
            {
                maxAscent = Math.Max(maxAscent, item.Baseline);
                maxDescent = Math.Max(maxDescent, item.OuterHeight - item.Baseline);
            }
            else if (item.Align == FlexAlign.LastBaseline)
            {
                lastAscent = Math.Max(lastAscent, item.LastBaseline);
                lastDescent = Math.Max(lastDescent, item.OuterHeight - item.LastBaseline);
            }
        }
        return (Math.Max(natural, Math.Max(maxAscent + maxDescent, lastAscent + lastDescent)), maxAscent);
    }

    // Cross-axis placement within a row line; a stretched item is laid out again at the line's
    // height so its own box (and any nested flex line) takes the definite size. wrapReverse swaps
    // the line's cross start (flex-start) to its bottom; start and end stay top and bottom.
    private static void AlignCross(List<Item> items, double crossSize, double maxAscent, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        double usableHeight, CancellationToken cancellation, bool wrapReverse = false)
    {
        var lastDescent = 0d;
        foreach (var item in items)
            if (item.Align == FlexAlign.LastBaseline) lastDescent = Math.Max(lastDescent, item.OuterHeight - item.LastBaseline);
        foreach (var item in items)
        {
            cancellation.ThrowIfCancellationRequested();
            var free = crossSize - item.OuterHeight;
            var align = item.Align;
            // A safe alignment of an item that overflows its line falls back to start.
            if (free < -Epsilon && align is FlexAlign.SafeCenter or FlexAlign.SafeEnd or FlexAlign.SafeFlexStart or FlexAlign.SafeFlexEnd)
                align = FlexAlign.Start;
            switch (align)
            {
                case FlexAlign.Stretch:
                    if (free > Epsilon && CanStretch(item))
                    {
                        LayoutItem(item, options, resolved, usableHeight,
                            crossSize - item.MarginTop - item.MarginBottom, cancellation);
                        item.CrossOffset = 0;
                    }
                    else item.CrossOffset = wrapReverse ? free : 0; // behaves as flex-start
                    break;
                case FlexAlign.Start: item.CrossOffset = 0; break;
                case FlexAlign.End or FlexAlign.SafeEnd: item.CrossOffset = free; break;
                case FlexAlign.Center or FlexAlign.SafeCenter: item.CrossOffset = free / 2; break;
                case FlexAlign.FlexStart or FlexAlign.SafeFlexStart: item.CrossOffset = wrapReverse ? free : 0; break;
                case FlexAlign.FlexEnd or FlexAlign.SafeFlexEnd: item.CrossOffset = wrapReverse ? 0 : free; break;
                case FlexAlign.Baseline: item.CrossOffset = maxAscent - item.Baseline; break;
                case FlexAlign.LastBaseline: item.CrossOffset = crossSize - lastDescent - item.LastBaseline; break;
            }
        }
        if (!wrapReverse) return;
        // wrap-reverse flips the cross start: the baseline-aligned group keeps its shared baseline
        // and moves down until its lowest margin edge meets the bottom of the line.
        var after = double.PositiveInfinity;
        foreach (var item in items)
            if (item.Align == FlexAlign.Baseline) after = Math.Min(after, crossSize - item.CrossOffset - item.OuterHeight);
        if (double.IsPositiveInfinity(after) || after <= 0) return;
        foreach (var item in items)
            if (item.Align == FlexAlign.Baseline) item.CrossOffset += after;
    }

    internal static ClipRegion ShiftClip(ClipRegion clip, double dx, double dy, bool clampTop,
        int runBase, int discBase, int imageBase, int clipBase)
    {
        var top = clip.Top + dy;
        var height = clip.Height;
        if (clampTop && top < 0) { height = Math.Max(0, height + top); top = 0; }
        return new ClipRegion(clip.X + dx, top, clip.Width, height, clip.ClipX, clip.ClipY,
            clip.RunStart + runBase, clip.RunEnd + runBase,
            clip.DiscStart + discBase, clip.DiscEnd + discBase,
            clip.ImageStart + imageBase, clip.ImageEnd + imageBase,
            clip.Radii, clip.Outline)
        {
            Parent = clip.Parent > 0 ? clip.Parent + clipBase : 0
        };
    }

    // Assembles laid-out items at their positions and charges their display commands, item by
    // item. Boxes are in the given (order-modified document) order; text, markers and figures
    // follow document order, the reading order Tagged PDF takes from the content order.
    private static MeasuredFlex Assemble(List<Item> items, double height, PdfOptions options,
        LayoutBudget budget, CancellationToken cancellation, bool? keepWhole = null, Item? baseline = null)
    {
        var runs = new List<PlacedText>();
        var boxes = new List<PaintedBox>();
        var images = new List<PlacedImage>();
        var discs = new List<PlacedDisc>();
        Dictionary<int, int>? clipBases = null;
        var clipCount = 0;
        var whole = true;
        var charged = 0;
        var boxStarts = new int[items.Count + 1];
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            boxStarts[i] = boxes.Count;
            cancellation.ThrowIfCancellationRequested();
            whole &= item.Unsplittable;
            var top = item.LineTop + item.CrossOffset;
            if (item.Child is ImageNode imageNode)
            {
                var box = new PaintedBox(item.X + item.MarginLeft, top + item.MarginTop, item.ImageWidth + item.Edges,
                    item.ImageHeight + item.Image.OuterHeight - item.Image.Height,
                    imageNode.BoxStyle, imageNode.Style.Color, 0, SourceOffset: imageNode.SourceOffset);
                budget.Charge(imageNode.CommandCount + box.CommandCount, imageNode.SourceOffset, options);
                charged += imageNode.CommandCount + box.CommandCount;
                if (box.CommandCount > 0) boxes.Add(box);
            }
            else if (item.Output is { } output)
            {
                var page = output.Page;
                var commands = page.Discs.Count + page.Images.Count;
                foreach (var run in page.Runs)
                    commands += 1 + TextDecorationCommands.Count(run.Style.Decoration) + (run.Style.LinkUri is null ? 0 : 1);
                foreach (var box in page.PaintBoxes) commands += box.CommandCount;
                budget.Charge(commands, item.SourceOffset, options);
                charged += commands;
                var clipBase = 0;
                if (page.Clips.Count > 0)
                {
                    clipBase = clipCount;
                    clipCount += page.Clips.Count;
                    (clipBases ??= [])[i] = clipBase;
                }
                // The fragment was laid out with the item's left margin at x = 0 and its top at y = 0.
                foreach (var box in page.PaintBoxes.OrderBy(box => box.Order))
                    boxes.Add(box with { X = box.X + item.X, Top = box.Top + top, Clip = box.Clip > 0 ? box.Clip + clipBase : 0 });
            }
        }
        boxStarts[items.Count] = boxes.Count;
        List<ClipRegion>? clips = null;
        if (clipCount > 0)
        {
            clips = new List<ClipRegion>(clipCount);
            for (var c = 0; c < clipCount; c++) clips.Add(null!);
        }
        var content = DocumentOrder(items);
        var extents = new Extent[items.Count];
        List<EffectRegion>?[]? inner = null;
        Holds? holds = null;
        var layoutRight = double.NegativeInfinity;
        for (var i = 0; i < content.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            var item = content[i];
            var top = item.LineTop + item.CrossOffset;
            var itemIndex = ReferenceEquals(content, items) ? i : items.IndexOf(item);
            var extent = new Extent(runs.Count, runs.Count, discs.Count, discs.Count, images.Count, images.Count,
                boxStarts[itemIndex], boxStarts[itemIndex + 1], 0, 0);
            if (item.Child is ImageNode imageNode)
            {
                var itemX = item.X + item.MarginLeft;
                var imageTop = top + item.MarginTop;
                images.Add(new PlacedImage(imageNode.Image, itemX + item.Image.Left, imageTop + item.Image.Top,
                    item.ImageWidth, item.ImageHeight, imageNode.Vector, Placement: imageNode.Placement)
                    .In(imageNode.BoxStyle, item.Image.Left, item.Image.Top,
                        item.ImageWidth + item.Edges, item.ImageHeight + item.Image.OuterHeight - item.Image.Height));
            }
            else if (item.Output is { } output)
            {
                var page = output.Page;
                var dx = item.X;
                var runBase = runs.Count;
                var discBase = discs.Count;
                var imageBase = images.Count;
                foreach (var run in page.Runs)
                    runs.Add(run with { X = run.X + dx, Baseline = run.Baseline - output.PageHeight - top });
                foreach (var image in page.Images)
                    images.Add(image with { X = image.X + dx, Top = image.Top + top });
                foreach (var disc in page.Discs)
                    discs.Add(disc with { X = disc.X + dx, Y = disc.Y - output.PageHeight - top });
                if (page.Clips.Count > 0)
                {
                    var clipBase = clipBases![itemIndex];
                    for (var c = 0; c < page.Clips.Count; c++)
                        clips![clipBase + c] = ShiftClip(page.Clips[c], dx, top, clampTop: false,
                            runBase, discBase, imageBase, clipBase);
                    extent = extent with { ClipStart = clipBase, ClipEnd = clipBase + page.Clips.Count };
                }
                if (InnerRegions(page, extent) is { } own) (inner ??= new List<EffectRegion>?[items.Count])[itemIndex] = own;
                if (page.Holds is { } held) (holds ??= new()).Add(held, dx, top);
                layoutRight = Math.Max(layoutRight, page.LayoutRight + dx);
            }
            extents[itemIndex] = extent with { RunEnd = runs.Count, DiscEnd = discs.Count, ImageEnd = images.Count };
        }
        var unit = new MeasuredFlex(height, runs, boxes, images, discs, keepWhole ?? whole, Charged: charged, Clips: clips)
        {
            FirstBaseline = baseline is null ? double.NaN : baseline.LineTop + baseline.CrossOffset + baseline.Baseline,
            Holds = holds, LayoutRight = layoutRight
        };
        return PaintLayers(items, extents, unit, inner, cancellation) is { } regions ? unit with { Regions = regions } : unit;
    }

    // The item that gives a flex container its first baseline (CSS Flexible Box Layout 1 section 8.5):
    // on the line at the cross start (the last line under wrap-reverse), the first item that is
    // baseline aligned, else the first item; an item without text gives the bottom of its border box.
    // In a column container no item is baseline aligned, so it is the line's first item.
    private static Item? BaselineItem(List<List<Item>> lines, bool wrapReverse, bool row)
    {
        var line = lines[wrapReverse ? ^1 : 0];
        if (line.Count == 0) return null;
        if (row)
            foreach (var item in line)
                if (item.Align == FlexAlign.Baseline) return item;
        return line[0];
    }

    // The items in document order: the same list when already in it.
    private static List<Item> DocumentOrder(List<Item> items)
    {
        for (var i = 1; i < items.Count; i++)
        {
            if (items[i].DomIndex >= items[i - 1].DomIndex) continue;
            var sorted = new List<Item>(items);
            sorted.Sort(static (a, b) => a.DomIndex.CompareTo(b.DomIndex));
            return sorted;
        }
        return items;
    }

    private static Item CreateItem(BlockChild child, double width, CancellationToken cancellation)
    {
        switch (child)
        {
            case Paragraph paragraph:
                return new Item { Child = paragraph, SourceOffset = paragraph.SourceOffset, Box = BoxStyle.Initial };
            case ImageNode image:
            {
                var box = image.BoxStyle;
                if (box.MarginTop.IsPercent || box.MarginBottom.IsPercent)
                    throw new FactsPdfException("FPDF1201",
                        "Percentage vertical margins are not supported on flex items.", image.SourceOffset);
                return new Item
                {
                    Child = image, SourceOffset = image.SourceOffset, Box = box,
                    AutoLeft = box.MarginLeftAuto, AutoRight = box.MarginRightAuto,
                    MarginLeft = box.MarginLeftAuto ? 0 : Checked(box.MarginLeft.Resolve(width), image.SourceOffset),
                    MarginRight = box.MarginRightAuto ? 0 : Checked(box.MarginRight.Resolve(width), image.SourceOffset),
                    MarginTop = Checked(box.MarginTop.Value, image.SourceOffset),
                    MarginBottom = Checked(box.MarginBottom.Value, image.SourceOffset),
                };
            }
            case BlockNode node:
            {
                var box = node.BoxStyle;
                if (box.MarginTop.IsPercent || box.MarginBottom.IsPercent ||
                    node.Children.Count == 1 && node.Children[0] is Paragraph { Style: var text } &&
                    (text.PercentMarginBefore is not null || text.PercentMarginAfter is not null))
                    throw new FactsPdfException("FPDF1201",
                        "Percentage vertical margins are not supported on flex items.", node.SourceOffset);
                var item = new Item
                {
                    Child = node, SourceOffset = node.SourceOffset, Box = box,
                    AutoLeft = box.MarginLeftAuto, AutoRight = box.MarginRightAuto,
                    MarginLeft = box.MarginLeftAuto ? 0 : Checked(box.MarginLeft.Resolve(width), node.SourceOffset),
                    MarginRight = box.MarginRightAuto ? 0 : Checked(box.MarginRight.Resolve(width), node.SourceOffset),
                };
                // Paragraph and heading margins are held in their text style.
                if (ParagraphTag(node.Name) && node.Children.Count == 1 && node.Children[0] is Paragraph content)
                {
                    item.MarginTop = content.Style.MarginBefore;
                    item.MarginBottom = content.Style.MarginAfter;
                }
                else
                {
                    item.MarginTop = Checked(box.MarginTop.Value, node.SourceOffset);
                    item.MarginBottom = Checked(box.MarginBottom.Value, node.SourceOffset);
                }
                cancellation.ThrowIfCancellationRequested();
                return item;
            }
            case TableNode table:
            {
                // The table's own box is the item (a browser wraps it in an anonymous table wrapper
                // box): only its vertical margins exist, and its width follows the table's sizing.
                var box = table.LayoutBox;
                if (box.MarginTop.IsPercent || box.MarginBottom.IsPercent)
                    throw new FactsPdfException("FPDF1201",
                        "Percentage vertical margins are not supported on flex items.", table.SourceOffset);
                return new Item
                {
                    Child = table, SourceOffset = table.SourceOffset, Box = box,
                    MarginTop = Checked(box.MarginTop.Value, table.SourceOffset),
                    MarginBottom = Checked(box.MarginBottom.Value, table.SourceOffset),
                };
            }
            default:
                throw new InvalidOperationException("Unexpected flex item.");
        }
    }

    // A flex or grid item whose width would come from its height through aspect-ratio: the ratio then also
    // decides the item's content sizes and what stretching does, which is not laid out.
    private static void RefuseRatioWidth(Item item)
    {
        if (item.Child is BlockNode && BlockLayout.RatioWidth(item.Box, 0) is not null)
            throw new FactsPdfException("FPDF1201",
                "aspect-ratio on a flex or grid item with a height and no width is not supported: give the item its width.", item.SourceOffset);
    }

    private static bool ParagraphTag(string name) => name is "p" or "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6";

    // Flex base size, hypothetical main size and min/max main sizes of a row item, all content-box widths.
    private static void SizeItem(Item item, double width, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
    {
        var box = item.Box;
        var offset = item.SourceOffset;
        var flex = box.Flex;
        item.ContainerWidth = width;
        double minContent, maxContent;
        if (item.Child is ImageNode image)
        {
            // A replaced item: its natural size within the container, after its own width,
            // min-width and max-width; percentages use the flex container's width.
            item.Image = ImageLayout.Resolve(image, width);
            item.Edges = item.Image.OuterWidth - item.Image.Width;
            minContent = maxContent = item.Image.Width;
        }
        else
        {
            item.Edges = item.Child is BlockNode or TableNode
                ? Checked(box.PaddingLeft.Resolve(width), offset) + Checked(box.PaddingRight.Resolve(width), offset)
                    + box.BorderLeft.EffectiveWidth + box.BorderRight.EffectiveWidth
                : 0;
            (minContent, maxContent) = (-1, -1);
        }
        // A collapsed table width, like border-box, includes the halves of its collapsed borders.
        var sizing = box.BorderBoxSizing || item.Child is TableNode { Collapsed: not null } ? item.Edges : 0;
        double ContentOf(CssLength length) => Math.Max(0, Checked(length.Resolve(width), offset) - sizing);
        (double Min, double Max) Content()
        {
            if (minContent < 0)
            {
                var sizes = item.Child switch
                {
                    BlockNode node => ContentSizes(node, options, resolved, cancellation),
                    TableNode table => Intrinsic.TableContent(table, options, resolved, cancellation),
                    _ => Intrinsic.Of(item.Child, options, resolved, cancellation)
                };
                (minContent, maxContent) = sizes;
            }
            return (minContent, maxContent);
        }
        var specifiedWidth = item.Child is ImageNode ? (double?)null
            : box.Width is { } w ? ContentOf(w) : null;
        // flex-basis, else a definite width, else the max-content size.
        item.Base = flex.Basis is { } basis && !flex.BasisContent ? ContentOf(basis)
            : !flex.BasisContent && specifiedWidth is { } specified ? specified
            : Content().Max;
        item.Max = box.MaxWidth is { } max ? ContentOf(max) : double.PositiveInfinity;
        if (box.MinWidth is { } min) item.Min = ContentOf(min);
        else if (item.Child is not ImageNode && box.IsScrollContainer) item.Min = 0;
        else
        {
            // The automatic minimum size: the content size suggestion (min-content), or the
            // specified width when smaller, never above the maximum.
            var suggestion = Content().Min;
            if (specifiedWidth is { } specifiedMin) suggestion = Math.Min(suggestion, specifiedMin);
            item.Min = Math.Min(suggestion, item.Max);
        }
        item.Hypothetical = Math.Max(item.Min, Math.Min(item.Max, item.Base));
    }

    // CSS Flexbox §9.7, on outer main sizes (Target plus MainExtra): freeze inflexible items, then
    // repeatedly distribute the remaining free space by grow factors or scaled shrink factors and
    // freeze the items each round clamps.
    private static void ResolveFlexibleLengths(List<Item> items, double available, CancellationToken cancellation)
    {
        var hypothetical = 0d;
        foreach (var item in items) hypothetical += item.Hypothetical + item.MainExtra;
        var grow = hypothetical < available;
        foreach (var item in items)
        {
            var factor = grow ? item.Box.Flex.Grow : item.Box.Flex.Shrink;
            item.Frozen = factor == 0 || (grow ? item.Base > item.Hypothetical : item.Base < item.Hypothetical);
            item.Target = item.Frozen ? item.Hypothetical : item.Base;
        }
        double FreeSpace()
        {
            var sum = 0d;
            foreach (var item in items) sum += (item.Frozen ? item.Target : item.Base) + item.MainExtra;
            return available - sum;
        }
        var initialFree = FreeSpace();
        for (var round = 0; round <= items.Count; round++)
        {
            cancellation.ThrowIfCancellationRequested();
            double factors = 0, scaled = 0;
            var unfrozen = 0;
            foreach (var item in items)
            {
                if (item.Frozen) continue;
                unfrozen++;
                factors += grow ? item.Box.Flex.Grow : item.Box.Flex.Shrink;
                scaled += item.Box.Flex.Shrink * item.Base;
            }
            if (unfrozen == 0) break;
            var remaining = FreeSpace();
            if (factors < 1 && Math.Abs(initialFree * factors) < Math.Abs(remaining))
                remaining = initialFree * factors;
            foreach (var item in items)
            {
                if (item.Frozen) continue;
                item.Target = grow
                    ? item.Base + (factors > 0 ? remaining * item.Box.Flex.Grow / factors : 0)
                    : item.Base - (scaled > 0 ? Math.Abs(remaining) * item.Box.Flex.Shrink * item.Base / scaled : 0);
            }
            var violation = 0d;
            foreach (var item in items)
            {
                if (item.Frozen) continue;
                var clamped = Math.Max(Math.Max(0, item.Min), Math.Min(item.Max, item.Target));
                violation += clamped - item.Target;
                item.Hypothetical = clamped; // reused as the clamped target of this round
            }
            foreach (var item in items)
            {
                if (item.Frozen) continue;
                var minViolation = item.Hypothetical > item.Target + Epsilon;
                var maxViolation = item.Hypothetical < item.Target - Epsilon;
                if (Math.Abs(violation) <= Epsilon || violation > 0 && minViolation || violation < 0 && maxViolation)
                    item.Frozen = true;
                item.Target = item.Hypothetical;
            }
        }
    }

    private static bool CanStretch(Item item) =>
        item.Child is ImageNode image ? image.BoxStyle.Height is null
        : item.Child is TableNode table ? table.BoxStyle.Height is null
        : item.Child is BlockNode node && node.BoxStyle.Height is null;

    // Lays the item out at its LayoutWidth (and, when stretched, at a definite outer height
    // without margins) and records its outer height, first and last baselines and output. With
    // definiteHeight (column items) the item's own height, min-height and max-height give way: to
    // stretchedHeight when one is given, else to the content (the content height measurement).
    private static void LayoutItem(Item item, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        double usableHeight, double? stretchedHeight, CancellationToken cancellation, bool definiteHeight = false)
    {
        if (item.Child is ImageNode image)
        {
            var geometry = item.Image;
            var verticalEdges = geometry.OuterHeight - geometry.Height;
            item.ImageWidth = item.LayoutWidth;
            item.ImageHeight = stretchedHeight is { } stretched ? Math.Max(0, stretched - verticalEdges)
                : image.BoxStyle.Height is not null || Math.Abs(item.LayoutWidth - geometry.Width) <= Epsilon ? geometry.Height
                : item.LayoutWidth * image.RatioHeight / image.RatioWidth;
            if (item.ImageWidth <= 0 || item.ImageHeight <= 0)
                throw new FactsPdfException("FPDF1302", "A flex item image needs a positive width and height.", image.SourceOffset);
            // An image has no baseline: synthesize it from the bottom of its border box.
            item.Baseline = item.LastBaseline = item.MarginTop + item.ImageHeight + verticalEdges;
            item.OuterHeight = item.Baseline + item.MarginBottom;
            return;
        }
        var outerWidth = item.OuterCross;
        var (fragment, node) = BuildFragment(item, stretchedHeight, definiteHeight);
        var fragmentOptions = options with
        {
            PageWidth = outerWidth,
            PageHeight = usableHeight,
            Margin = 0,
            SideMargins = null,
            MaxPages = 1,
            // Charged once the line is assembled, so a stretched item is not charged twice.
            MaxDisplayCommands = int.MaxValue,
        };
        var end = new FragmentEnd();
        List<LayoutPage> pages;
        // A stretched height taller than usableHeight skips straight to TallPage so BeginBlock does not
        // reject the stretched fixed height before the item's overflowing lines can be measured and split.
        var pageHeight = stretchedHeight > usableHeight ? TallPage : usableHeight;
        try
        {
            pages = TextLayout.LayoutFragment(fragment,
                pageHeight == usableHeight ? fragmentOptions : fragmentOptions with { PageHeight = pageHeight },
                resolved, new LayoutBudget(), end, cancellation);
        }
        catch (FactsPdfException error) when (error.Code == "FPDF1303" && pageHeight == usableHeight)
        {
            // A browser fragments an item taller than a page. It is measured here on one tall page
            // and its row is split between pages when placed (MeasuredFlex.Split).
            pageHeight = TallPage;
            end = new FragmentEnd();
            try
            {
                pages = TextLayout.LayoutFragment(fragment, fragmentOptions with { PageHeight = TallPage }, resolved,
                    new LayoutBudget(), end, cancellation);
            }
            catch (FactsPdfException tall) when (tall.Code == "FPDF1303")
            {
                throw new FactsPdfException("FPDF1302",
                    "A flex or grid item holds a forced page break or is taller than the largest PDF page; such items are not supported.", item.SourceOffset);
            }
        }
        var page = pages[0];
        item.Output = new FragmentOutput { Page = page, PageHeight = pageHeight };
        item.OuterHeight = node is null || ParagraphTag(node.Name)
            ? end.EndY
            : Math.Max(0, end.RootBlockEnd) + item.MarginBottom;
        // The first and last baselines: the topmost and lowest text baselines, else the bottom of
        // the border box.
        var first = double.PositiveInfinity;
        var last = double.NegativeInfinity;
        var baselines = new HashSet<double>();
        foreach (var run in page.Runs)
        {
            var below = pageHeight - run.Baseline;
            first = Math.Min(first, below);
            last = Math.Max(last, below);
            baselines.Add(Math.Round(below, 6));
        }
        var synthesized = item.OuterHeight - item.MarginBottom;
        // The layout's own record also knows the lines of hidden text, which leave no run, and the
        // first baseline of a flex container inside the item.
        item.Baseline = !double.IsNaN(end.FirstLineBaseline) ? end.FirstLineBaseline
            : double.IsPositiveInfinity(first) ? synthesized : first;
        item.LastBaseline = double.IsNegativeInfinity(last) ? synthesized : last;
        // A browser keeps a single paragraph of up to three lines together (orphans and widows of
        // two) and never breaks inside an image; anything more could be split between pages.
        item.Unsplittable = Leaves(item.Child, cancellation) <= 1 && baselines.Count <= 3;
    }

    // The one-box document an item is laid out as: a block item at its resolved width and margins
    // (and stretched height), a table at its outer width, a paragraph as it is.
    private static (DocumentRoot Fragment, BlockNode? Node) BuildFragment(Item item, double? stretchedHeight, bool definiteHeight)
    {
        var fragment = new DocumentRoot { HasLists = true };
        BlockNode? node = null;
        if (item.Child is BlockNode original)
        {
            var box = original.BoxStyle;
            var percentBasis = item.ContainerWidth;
            // The box is laid out as content-box, so an authored border-box height gives up its edges.
            var edges = box.BorderBoxSizing ? BorderAndPaddingHeight(box, percentBasis) : 0;
            CssLength? Content(CssLength? height) => height is { IsPercent: false } length && edges > 0
                ? new CssLength(Math.Max(0, length.Value - edges)) : height;
            var sized = box with
            {
                Width = new CssLength(item.LayoutWidth),
                BorderBoxSizing = false,
                MinWidth = null,
                MaxWidth = null,
                MarginLeft = new CssLength(item.MarginLeft),
                MarginRight = new CssLength(item.MarginRight),
                MarginLeftAuto = false,
                MarginRightAuto = false,
                PaddingLeft = new CssLength(box.PaddingLeft.Resolve(percentBasis)),
                PaddingRight = new CssLength(box.PaddingRight.Resolve(percentBasis)),
                PaddingTop = new CssLength(box.PaddingTop.Resolve(percentBasis)),
                PaddingBottom = new CssLength(box.PaddingBottom.Resolve(percentBasis)),
                Height = stretchedHeight is { } stretched
                    ? new CssLength(Math.Max(0, stretched - BorderAndPaddingHeight(box, percentBasis)))
                    : definiteHeight ? null : Content(box.Height),
                MinHeight = definiteHeight ? null : Content(box.MinHeight),
                MaxHeight = definiteHeight ? null : Content(box.MaxHeight),
            };
            node = original is ContainingBlock host
                ? new ContainingBlock(original.Name, original.Style, sized, original.SourceOffset) { Absolutes = host.Absolutes, Layers = host.Layers }
                : new BlockNode(original.Name, original.Style, sized, original.SourceOffset);
            foreach (var child in original.Children) node.Add(child);
            fragment.Children.Add(node);
        }
        else if (item.Child is TableNode table)
            fragment.Children.Add(table with
            {
                FixedOuterWidth = item.LayoutWidth + item.Edges,
                // A browser stretches the table box itself (its rows grow) to the line height.
                StretchHeight = stretchedHeight
            });
        else fragment.Children.Add(item.Child);
        return (fragment, node);
    }

    private static double BorderAndPaddingHeight(BoxStyle box, double width) =>
        box.PaddingTop.Resolve(width) + box.PaddingBottom.Resolve(width)
        + box.BorderTop.EffectiveWidth + box.BorderBottom.EffectiveWidth;

    private static int Leaves(BlockChild child, CancellationToken cancellation)
    {
        var count = 0;
        var pending = new Stack<BlockChild>();
        pending.Push(child);
        while (pending.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            switch (pending.Pop())
            {
                case Paragraph paragraph:
                    if (TextLines.HasTextContent(paragraph, cancellation) || paragraph.Runs.HasBreak()) count++;
                    break;
                case BlockNode node:
                    foreach (var nested in node.Children) pending.Push(nested);
                    break;
                default:
                    count++;
                    break;
            }
        }
        return count;
    }

    // The content-box min-content and max-content widths of a block's children.
    internal static (double Min, double Max) ContentSizes(BlockNode node, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation,
        Intrinsic.Cache? cache = null)
        => Intrinsic.Content(node, options, resolved, cancellation, cache);

    /// <summary>
    /// html{display:flex} makes body its only flex item. A browser then sizes body to its
    /// max-content width, capped at the page: when that fills the page the layout is exactly the
    /// block layout and every flex property places nothing. A narrower body would be centred or
    /// shrunk, which is not implemented, so it fails.
    /// </summary>
    internal static void CheckRootFlexNoOp(DocumentRoot root, PdfOptions options, CancellationToken cancellation)
    {
        var width = options.ContentWidth;
        if (root.Children.Count != 1 || root.Children[0] is not BlockNode { Name: "body" } body)
            throw new FactsPdfException("FPDF1201",
                "html display:flex is supported only with a single body element as its flex item.", root.FlexRootOffset);
        var resolved = new Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)>();
        if (body.BoxStyle.SizeKeywords.Any)
            throw new FactsPdfException("FPDF1201",
                "html display:flex with a body sized by min-content, max-content, fit-content or stretch is not supported.",
                root.FlexRootOffset);
        if (body.BoxStyle.Width is { } specified && specified.Resolve(width) >= width - 0.001)
        {
            if (specified.Resolve(width) <= width + 0.001) return;
            // A wider body shrinks to the page (flex-shrink 1), never below its min-content width
            // (min-width:auto), and then fills it exactly like an auto-width block.
            if (body.BoxStyle.Flex.Shrink <= 0 || body.BoxStyle.MinWidth is not null)
                throw new FactsPdfException("FPDF1201",
                    "html display:flex with a body wider than the page is supported only where the body can shrink to the page.",
                    root.FlexRootOffset);
            var shrunk = BlockLayout.ResolveBox(body.BoxStyle with { Width = null }, width, body.SourceOffset, width);
            var shrunkEdges = shrunk.OuterWidth - shrunk.Inner;
            foreach (var child in body.Children)
            {
                cancellation.ThrowIfCancellationRequested();
                var (min, _) = Intrinsic.Of(child, options, resolved, cancellation);
                if (!double.IsNaN(min) && min + shrunkEdges > width + 0.001)
                    throw new FactsPdfException("FPDF1201",
                        "html display:flex: the body's min-content width exceeds the page, so it would overflow it.",
                        root.FlexRootOffset);
            }
            root.ShrunkBody = body;
            return;
        }
        var box = BlockLayout.ResolveBox(body.BoxStyle, width, body.SourceOffset, width);
        var edges = box.OuterWidth - box.Inner;
        foreach (var child in body.Children)
        {
            cancellation.ThrowIfCancellationRequested();
            var (_, max) = Intrinsic.Of(child, options, resolved, cancellation);
            if (!double.IsNaN(max) && max + edges >= width - 0.001) return;
        }
        throw new FactsPdfException("FPDF1201",
            "html display:flex would shrink a body narrower than the page to its content and centre it; it is accepted only when the body fills the page width.",
            root.FlexRootOffset);
    }

    private static double Checked(double value, int offset)
    {
        if (!double.IsFinite(value) || value < 0 || value > 14_400)
            throw new FactsPdfException("FPDF1302", "Resolved flex length exceeds supported bounds.", offset);
        return value;
    }

    /// <summary>
    /// Min-content and max-content contributions (margin boxes) of block children, measured with
    /// the glyph widths the line wrapper uses. Percentages of an indefinite size count as auto (and
    /// percentage insets as zero), as browsers do when sizing from content. A table has no content
    /// size here (NaN).
    /// </summary>
    internal static class Intrinsic
    {
        /// <summary>
        /// The content sizes of the block boxes one layout pass has measured, so nested and repeated
        /// measurements (a min-content box inside a fit-content box inside ...) measure each box once and
        /// stay linear in the document size. Every fresh measurement is charged against the element limit.
        /// </summary>
        internal sealed class Cache(PdfOptions options)
        {
            private readonly Dictionary<BlockNode, (double Min, double Max)> sizes = new(ReferenceEqualityComparer.Instance);
            private int measured;

            internal bool TryGet(BlockNode node, out (double Min, double Max) size) => sizes.TryGetValue(node, out size);

            internal void Add(BlockNode node, (double Min, double Max) size)
            {
                if (++measured > options.MaxElements)
                    throw new FactsPdfException("FPDF1002", "Element limit exceeded while sizing boxes from their content.", node.SourceOffset);
                sizes[node] = size;
            }
        }

        internal static (double Min, double Max) Of(BlockChild child, PdfOptions options,
            Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation,
            Cache? cache = null)
        {
            cancellation.ThrowIfCancellationRequested();
            switch (child)
            {
                case Paragraph paragraph:
                    if (paragraph.Style.FirstLineIndent.IsPercent && paragraph.Style.FirstLineIndent.Value != 0)
                        throw new FactsPdfException("FPDF1201",
                            "A percentage text-indent cannot size a flex item from its content.", paragraph.SourceOffset);
                    return TextLines.IntrinsicWidths(paragraph, options, resolved, cancellation);
                case ImageNode image:
                {
                    var style = image.BoxStyle;
                    var percent = style.Width is { IsPercent: true } || style.MaxWidth is { IsPercent: true }
                        || style.MinWidth is { IsPercent: true };
                    // Margins exist on a replaced flex item only; elsewhere they are zero.
                    var margins = (style.MarginLeftAuto || style.MarginLeft.IsPercent ? 0 : style.MarginLeft.Value)
                        + (style.MarginRightAuto || style.MarginRight.IsPercent ? 0 : style.MarginRight.Value);
                    if (!percent)
                    {
                        var geometry = ImageLayout.Resolve(image, 14_400);
                        return (geometry.OuterWidth + margins, geometry.OuterWidth + margins);
                    }
                    var edges = style.PaddingLeft.Value * (style.PaddingLeft.IsPercent ? 0 : 1)
                        + style.PaddingRight.Value * (style.PaddingRight.IsPercent ? 0 : 1)
                        + style.BorderLeft.EffectiveWidth + style.BorderRight.EffectiveWidth;
                    var natural = image.NaturalWidth + edges;
                    // A percentage width or max-width makes a replaced box compressible: its
                    // min-content contribution is zero.
                    var compressible = style.Width is { IsPercent: true } || style.MaxWidth is { IsPercent: true };
                    return ((compressible ? 0 : natural) + margins, natural + margins);
                }
                case BlockNode node:
                {
                    var style = node.BoxStyle;
                    double Fixed(CssLength length) => length.IsPercent ? 0 : length.Value;
                    var padding = Fixed(style.PaddingLeft) + Fixed(style.PaddingRight)
                        + style.BorderLeft.EffectiveWidth + style.BorderRight.EffectiveWidth;
                    var margins = (style.MarginLeftAuto ? 0 : Fixed(style.MarginLeft))
                        + (style.MarginRightAuto ? 0 : Fixed(style.MarginRight));
                    var sizing = style.BorderBoxSizing ? padding : 0;
                    var keywords = style.SizeKeywords;
                    double min, max;
                    double contentMin = 0, contentMax = 0;
                    // The box's content sizes, measured at most once per call (and once per pass with a cache):
                    // measuring twice per level would grow exponentially with the nesting depth.
                    var needsContent = keywords.Any || style.Width is not { IsPercent: false };
                    if (needsContent)
                    {
                        (contentMin, contentMax) = Content(node, options, resolved, cancellation, cache);
                        if (double.IsNaN(contentMax)) return (double.NaN, double.NaN);
                    }
                    // A sizing keyword contributes the content size it names (CSS Box Sizing 3, section 5):
                    // min-content and max-content both sizes, fit-content and stretch the box's own range
                    // as auto does. As a minimum stretch is auto (no floor), as a maximum none (no cap).
                    (double Min, double Max)? KeywordRange(SizeKeyword keyword) => keyword switch
                    {
                        SizeKeyword.MinContent => (contentMin, contentMin),
                        SizeKeyword.MaxContent => (contentMax, contentMax),
                        SizeKeyword.FitContent => (contentMin, contentMax),
                        _ => null
                    };
                    if (KeywordRange(keywords.Width) is { } named)
                        (min, max) = named;
                    else if (keywords.Width == SizeKeyword.Stretch)
                        (min, max) = (contentMin, contentMax);
                    else if (style.Width is { IsPercent: false } width)
                        min = max = Math.Max(0, width.Value - sizing);
                    else
                        (min, max) = (contentMin, contentMax);
                    if (style.MaxWidth is { IsPercent: false } upper)
                    {
                        min = Math.Min(min, Math.Max(0, upper.Value - sizing));
                        max = Math.Min(max, Math.Max(0, upper.Value - sizing));
                    }
                    else if (KeywordRange(keywords.MaxWidth) is { } cap)
                    {
                        min = Math.Min(min, cap.Min);
                        max = Math.Min(max, cap.Max);
                    }
                    // A percentage in a minimum is of zero here (CSS Sizing 3, section 5.2.1).
                    if (style.MinWidth is { } lower)
                    {
                        min = Math.Max(min, Math.Max(0, lower.Resolve(0) - sizing));
                        max = Math.Max(max, Math.Max(0, lower.Resolve(0) - sizing));
                    }
                    else if (KeywordRange(keywords.MinWidth) is { } floor)
                    {
                        min = Math.Max(min, floor.Min);
                        max = Math.Max(max, floor.Max);
                    }
                    return (min + padding + margins, max + padding + margins);
                }
                case TableNode table:
                {
                    // The table border box: its columns content widths plus its own padding and
                    // borders (a table has no horizontal margins), unless its width fixes it.
                    var (min, max) = TableContent(table, options, resolved, cancellation);
                    var style = table.LayoutBox;
                    double Fixed(CssLength length) => length.IsPercent ? 0 : length.Value;
                    var edges = Fixed(style.PaddingLeft) + Fixed(style.PaddingRight)
                        + style.BorderLeft.EffectiveWidth + style.BorderRight.EffectiveWidth;
                    var sizing = style.BorderBoxSizing || table.Collapsed is not null ? edges : 0;
                    if (style.Width is { IsPercent: false } width)
                        min = max = Math.Max(min, Math.Max(0, width.Value - sizing));
                    if (style.MaxWidth is { IsPercent: false } upper)
                    {
                        var cap = Math.Max(min, Math.Max(0, upper.Value - sizing));
                        max = Math.Min(max, cap);
                    }
                    if (style.MinWidth is { } lower)
                    {
                        var floor = Math.Max(0, lower.Resolve(0) - sizing);
                        min = Math.Max(min, floor);
                        max = Math.Max(max, floor);
                    }
                    return (min + edges, max + edges);
                }
                default:
                    return (double.NaN, double.NaN);
            }
        }

        /// <summary>A table content-box min-content and max-content widths (its columns sums).</summary>
        internal static (double Min, double Max) TableContent(TableNode table, PdfOptions options,
            Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
            => TableAutoLayout.Content(table, options, resolved, cancellation);

        internal static (double Min, double Max) Content(BlockNode node, PdfOptions options,
            Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation,
            Cache? cache = null)
        {
            if (cache is not null && cache.TryGet(node, out var known)) return known;
            var size = Measure(node, options, resolved, cache, cancellation);
            cache?.Add(node, size);
            return size;
        }

        private static (double Min, double Max) Measure(BlockNode node, PdfOptions options,
            Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
            Cache? cache, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            double min = 0, max = 0;
            if (node.BoxStyle.Flex.IsMultiColumn)
                throw new FactsPdfException("FPDF1201",
                    "A multi-column container cannot be sized from its content (in a flex or grid item, an automatic table column or an inline-block); give it a width.",
                    node.SourceOffset);
            // A grid is as wide as its column tracks sized under a min-content or max-content constraint.
            if (node.BoxStyle.IsGridContainer)
                return GridContentWidths(node, options, resolved, cancellation);
            if (node.BoxStyle.IsFlexContainer)
            {
                // A single-line row container is as wide as its items side by side; a multi-line
                // row can put each item on a line of its own (min-content); a column is as wide as
                // its widest item. A multi-line column with a height has columns of items side by
                // side whose count depends on that height, which is not implemented.
                var flex = node.BoxStyle.Flex;
                var column = flex.Direction is FlexFlowDirection.Column or FlexFlowDirection.ColumnReverse;
                if (column && flex.Wrap != FlexWrapMode.NoWrap && node.BoxStyle.Height is not null)
                    throw new FactsPdfException("FPDF1201",
                        "A multi-line column flex container with a height cannot be sized from its content.", node.SourceOffset);
                var wrap = flex.Wrap != FlexWrapMode.NoWrap;
                var gap = flex.ColumnGap?.Resolve(0) ?? 0;
                var widest = 0d;
                for (var i = 0; i < node.Children.Count; i++)
                {
                    var (childMin, childMax) = Of(node.Children[i], options, resolved, cancellation, cache);
                    if (double.IsNaN(childMax)) return (double.NaN, double.NaN);
                    var spacing = i > 0 ? gap : 0;
                    if (column)
                    {
                        min = Math.Max(min, childMin);
                        max = Math.Max(max, childMax);
                        continue;
                    }
                    min = wrap ? Math.Max(min, childMin) : min + childMin + spacing;
                    if (node.BoxStyle.FloatRunStarts is { } starts && Array.IndexOf(starts, i) >= 0)
                    {
                        widest = Math.Max(widest, max);
                        max = 0;
                    }
                    max += childMax + spacing;
                }
                return (min, Math.Max(widest, max));
            }
            var floats = 0d;
            for (var i = 0; i < node.Children.Count; i++)
            {
                var child = node.Children[i];
                var (childMin, childMax) = Of(child, options, resolved, cancellation, cache);
                if (double.IsNaN(childMax)) return (double.NaN, double.NaN);
                min = Math.Max(min, childMin);
                max = Math.Max(max, childMax + (i > 0 && BesideFloats(node.Children[i - 1], child) ? floats : 0));
                floats = childMax;
            }
            return (min, max);
        }

        /// <summary>
        /// A table that follows a run of floats without clearing them. The box around the two is as wide as the
        /// floats and the table side by side when it is sized from its content, though the table then stands below
        /// the floats wherever it does not fit beside them.
        /// </summary>
        internal static bool BesideFloats(BlockChild before, BlockChild child) =>
            before is BlockNode { BoxStyle.Floats: FloatRole.Row } && child is TableNode { LayoutBox.Clear: BoxClear.None };
    }
}
