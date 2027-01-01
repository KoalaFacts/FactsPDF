namespace FactsPDF;

/// <summary>
/// The paint order of the items of a flex container, a grid or a row of floats. Chrome paints each item
/// whole (its boxes, then its text and images) before the next one, so an item covers what an earlier one
/// lets overflow onto it. A FactsPDF page paints every box first and text after. Where that shows, the unit
/// gets one <see cref="EffectRegion"/> per item, in Chrome's order, inside one region for the whole unit.
/// </summary>
/// <remarks>
/// The order, read from Chrome 159: items from the main start to the main end of the page, so a reversed
/// container paints its last item first, and lines likewise under wrap-reverse; then the items that are
/// relatively positioned or have a z-index, by z-index and then in order-modified document order.
/// </remarks>
internal static partial class FlexLayout
{
    // Where one item's output lies in the lists of its unit.
    private readonly record struct Extent(int RunStart, int RunEnd, int DiscStart, int DiscEnd, int ImageStart, int ImageEnd,
        int BoxStart, int BoxEnd, int ClipStart, int ClipEnd);

    private readonly record struct InkRect(double Left, double Top, double Right, double Bottom)
    {
        internal static readonly InkRect Empty = new(double.PositiveInfinity, double.PositiveInfinity, double.NegativeInfinity, double.NegativeInfinity);
        internal bool IsEmpty => Left >= Right || Top >= Bottom;
        // Edges that only touch do not overlap.
        internal bool Meets(InkRect other) => !IsEmpty && !other.IsEmpty
            && Left < other.Right - 0.01 && other.Left < Right - 0.01 && Top < other.Bottom - 0.01 && other.Top < Bottom - 0.01;
        internal InkRect Union(InkRect other) => new(Math.Min(Left, other.Left), Math.Min(Top, other.Top),
            Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
    }

    // The items of the lines get the place Chrome paints them at.
    private static void RankPaint(List<List<Item>> lines, bool reverse, bool wrapReverse)
    {
        if (!reverse && !wrapReverse) return;
        var rank = 0;
        for (var l = 0; l < lines.Count; l++)
        {
            var line = lines[wrapReverse ? lines.Count - 1 - l : l];
            for (var i = 0; i < line.Count; i++) line[reverse ? line.Count - 1 - i : i].PaintRank = rank++;
        }
    }

    // The regions of a unit: those the items' own pages hold (inner), and one per item when the paint of one
    // item lies on another's. Null when there are none, which is the usual case.
    private static List<EffectRegion>? PaintLayers(List<Item> items, Extent[] extents, MeasuredFlex unit,
        List<EffectRegion>?[]? inner, CancellationToken cancellation)
    {
        var touching = Touching(items, extents, unit, cancellation);
        if (touching is null && inner is null) return null;
        var regions = new List<EffectRegion>();
        if (touching is null)
        {
            foreach (var own in inner!) if (own is not null) Nest(own, 0);
            return regions;
        }
        for (var i = 0; i < items.Count; i++)
            if (touching[i] && (items[i].Box.ZIndex < 0 || items[i].BesidePositioned || HasPositioned(items[i].Child)))
                throw new FactsPdfException("FPDF1201",
                    "A flex item, grid item or float that overlaps another one and holds a positioned box is not supported: Chrome paints that box above all the items. Give the content room, or clip it with overflow:hidden.",
                    items[i].SourceOffset);
        regions.Add(Whole(unit, items[0].SourceOffset));
        var sequence = Enumerable.Range(0, items.Count)
            .OrderBy(i => Stacked(items[i]) ? 1 : 0)
            .ThenBy(i => Stacked(items[i]) ? items[i].Box.ZIndex ?? 0 : items[i].PaintRank);
        foreach (var i in sequence)
        {
            cancellation.ThrowIfCancellationRequested();
            var extent = extents[i];
            regions.Add(new(255, null, regions.Count, items[i].SourceOffset, extent.RunStart, extent.RunEnd, extent.DiscStart, extent.DiscEnd,
                extent.ImageStart, extent.ImageEnd, extent.BoxStart, extent.BoxEnd, extent.ClipEnd) { ClipStart = extent.ClipStart, Parent = 1 });
            if (inner?[i] is { } own) Nest(own, regions.Count);
        }
        return regions;

        void Nest(List<EffectRegion> own, int parent)
        {
            var start = regions.Count;
            foreach (var region in own) regions.Add(region with { Parent = region.Parent == 0 ? parent : region.Parent + start });
        }

        static bool Stacked(Item item) => item.Box.RelativePosition || item.Box.ZIndex is not null && item.Box.Float == BoxFloat.None;
    }

    /// <summary>
    /// The lines of a wrapping container and the items of a column are units of their own, which the page places one
    /// by one. A unit whose content reaches below it onto the paint of the next one gets a region, and so does the
    /// next one, so that they are painted in turn.
    /// </summary>
    internal static void OrderUnits(List<MeasuredFlex> units, double gap, int sourceOffset, CancellationToken cancellation)
    {
        for (var u = 0; u + 1 < units.Count; u++)
        {
            cancellation.ThrowIfCancellationRequested();
            var (unit, next) = (units[u], units[u + 1]);
            var below = unit.Height + gap;
            if (!Reaches()) continue;
            units[u] = InRegion(unit);
            units[u + 1] = InRegion(next);

            bool Reaches()
            {
                if (next.PaintBoxes.Count == 0) return false;
                var content = ContentInk(unit, new(0, unit.Runs.Count, 0, unit.Discs.Count, 0, unit.Images.Count, 0, 0, 0, unit.Clips?.Count ?? 0),
                    cancellation);
                var bounds = InkRect.Empty;
                foreach (var rect in content) bounds = bounds.Union(rect);
                if (bounds.IsEmpty) return false;
                foreach (var box in next.PaintBoxes)
                {
                    var area = Area(next, box);
                    // The ink of text is an estimate from the font size, which a line box rounded to whole pixels
                    // can fall short of by a fraction of a pixel. Less than half a pixel onto the next unit is no
                    // overlap: it changes no pixel that the next unit's paint does not cover in Chrome too.
                    area = area with { Top = area.Top + below + 0.375, Bottom = area.Bottom + below };
                    if (!bounds.Meets(area)) continue;
                    cancellation.ThrowIfCancellationRequested();
                    foreach (var rect in content) if (rect.Meets(area)) return true;
                }
                return false;
            }
        }

        MeasuredFlex InRegion(MeasuredFlex unit)
        {
            if (unit.Regions is [{ HoldsItems: true, Parent: 0 } whole, ..]
                && whole.BoxEnd - whole.BoxStart == unit.PaintBoxes.Count && whole.RunEnd - whole.RunStart == unit.Runs.Count
                && whole.DiscEnd - whole.DiscStart == unit.Discs.Count && whole.ImageEnd - whole.ImageStart == unit.Images.Count) return unit;
            var regions = new List<EffectRegion> { Whole(unit, sourceOffset) };
            foreach (var region in unit.Regions ?? []) regions.Add(region with { Parent = region.Parent + 1 });
            return unit with { Regions = regions };
        }
    }

    private static EffectRegion Whole(MeasuredFlex unit, int sourceOffset) =>
        new(255, null, 0, sourceOffset, 0, unit.Runs.Count, 0, unit.Discs.Count, 0, unit.Images.Count,
            0, unit.PaintBoxes.Count, unit.Clips?.Count ?? 0) { HoldsItems = true };

    // An item's page regions at the item's place in the unit's lists. The unit takes the page's boxes in paint
    // order, in which the boxes of a region stay together. Real effects are refused inside items.
    private static List<EffectRegion>? InnerRegions(LayoutPage page, Extent extent)
    {
        if (page.Effects.Count == 0) return null;
        if (page.Effects.Find(region => region.IsEffect) is { } effect)
            throw new FactsPdfException("FPDF1201",
                "opacity below 1 and transforms are not supported inside flex and grid items.", effect.SourceOffset);
        var places = new int[page.PaintBoxes.Count];
        var place = 0;
        foreach (var index in Enumerable.Range(0, places.Length).OrderBy(index => page.PaintBoxes[index].Order)) places[index] = place++;
        var regions = new List<EffectRegion>(page.Effects.Count);
        foreach (var region in page.Effects)
        {
            var boxStart = region.BoxEnd > region.BoxStart ? places.AsSpan(region.BoxStart, region.BoxEnd - region.BoxStart).ToArray().Min() : 0;
            regions.Add(region with
            {
                RunStart = region.RunStart + extent.RunStart, RunEnd = region.RunEnd + extent.RunStart,
                DiscStart = region.DiscStart + extent.DiscStart, DiscEnd = region.DiscEnd + extent.DiscStart,
                ImageStart = region.ImageStart + extent.ImageStart, ImageEnd = region.ImageEnd + extent.ImageStart,
                BoxStart = boxStart + extent.BoxStart, BoxEnd = boxStart + region.BoxEnd - region.BoxStart + extent.BoxStart,
                ClipStart = region.ClipStart + extent.ClipStart, ClipCount = region.ClipCount + extent.ClipStart,
            });
        }
        return regions;
    }

    // Which items paint on one another in a way one layer cannot show: text, a marker or an image of one on
    // the background or border of another, or the boxes of two items. Null when none do.
    private static bool[]? Touching(List<Item> items, Extent[] extents, MeasuredFlex unit, CancellationToken cancellation)
    {
        if (items.Count < 2 || unit.PaintBoxes.Count == 0) return null;
        bool[]? touching = null;
        var content = new List<InkRect>[items.Count];
        var contentBounds = new InkRect[items.Count];
        var boxBounds = new InkRect[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            content[i] = ContentInk(unit, extents[i], cancellation);
            contentBounds[i] = boxBounds[i] = InkRect.Empty;
            foreach (var rect in content[i]) contentBounds[i] = contentBounds[i].Union(rect);
            for (var b = extents[i].BoxStart; b < extents[i].BoxEnd; b++)
                if (Area(unit.PaintBoxes[b]) is { IsEmpty: false } area) boxBounds[i] = boxBounds[i].Union(area);
        }
        for (var i = 0; i < items.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            for (var j = 0; j < items.Count; j++)
            {
                if (i == j || touching is not null && touching[i] && touching[j]) continue;
                if (contentBounds[i].Meets(boxBounds[j]) && Covered(i, j) || i < j && boxBounds[i].Meets(boxBounds[j]) && BoxesMeet(i, j))
                {
                    touching ??= new bool[items.Count];
                    touching[i] = touching[j] = true;
                }
            }
        }
        return touching;

        // Content of item i on a background or border of item j.
        bool Covered(int i, int j)
        {
            for (var b = extents[j].BoxStart; b < extents[j].BoxEnd; b++)
            {
                var box = unit.PaintBoxes[b];
                var area = Area(box);
                if (!contentBounds[i].Meets(area)) continue;
                cancellation.ThrowIfCancellationRequested();
                var fill = box.Style.BackgroundColor.HasValue || box.Style.BackgroundImage is not null || PdfGradients.Count(box.Style) > 0;
                foreach (var rect in content[i])
                    if (rect.Meets(area) && (fill
                        || rect.Meets(new(box.X, box.Top, box.X + box.Width, box.Top + box.TopBorderHeight))
                            || rect.Meets(new(box.X, box.Top + box.Height - box.BottomBorderHeight, box.X + box.Width, box.Top + box.Height))
                            || rect.Meets(new(box.X, box.Top, box.X + box.LeftBorderWidth, box.Top + box.Height))
                            || rect.Meets(new(box.X + box.Width - box.RightBorderWidth, box.Top, box.X + box.Width, box.Top + box.Height))))
                        return true;
            }
            return false;
        }

        bool BoxesMeet(int i, int j)
        {
            for (var a = extents[i].BoxStart; a < extents[i].BoxEnd; a++)
            {
                var first = Area(unit.PaintBoxes[a]);
                if (!first.Meets(boxBounds[j])) continue;
                cancellation.ThrowIfCancellationRequested();
                for (var b = extents[j].BoxStart; b < extents[j].BoxEnd; b++)
                    if (first.Meets(Area(unit.PaintBoxes[b]))) return true;
            }
            return false;
        }

        InkRect Area(PaintedBox box) => FlexLayout.Area(unit, box);
    }

    // What an item draws after its boxes: the rectangles of its text, markers and images, cut by its own clips.
    // A run's glyphs reach from 0.8em above to 0.25em below its baseline, as the positioned-box check takes them.
    private static List<InkRect> ContentInk(MeasuredFlex unit, Extent extent, CancellationToken cancellation)
    {
        var rects = new List<InkRect>();
        for (var r = extent.RunStart; r < extent.RunEnd; r++)
        {
            var run = unit.Runs[r];
            if (run.Width <= 0 || run.Style.Decoration == TextDecoration.None && string.IsNullOrWhiteSpace(run.Text)) continue;
            Add(new(run.X, -run.Baseline - 0.8 * run.Style.FontSize, run.X + run.Width, -run.Baseline + 0.25 * run.Style.FontSize), 0, r);
        }
        for (var d = extent.DiscStart; d < extent.DiscEnd; d++)
        {
            var disc = unit.Discs[d];
            Add(new(disc.X - disc.Radius, -disc.Y - disc.Radius, disc.X + 2 * disc.Radius, -disc.Y + disc.Radius), 1, d);
        }
        for (var m = extent.ImageStart; m < extent.ImageEnd; m++)
        {
            var image = unit.Images[m];
            Add(new(image.X, image.Top, image.X + image.Width, image.Top + image.Height), 2, m);
        }
        return rects;

        // kind: 0 run, 1 marker, 2 image.
        void Add(InkRect rect, int kind, int index)
        {
            if ((index & 255) == 0) cancellation.ThrowIfCancellationRequested();
            for (var c = extent.ClipStart; c < extent.ClipEnd; c++)
            {
                var clip = unit.Clips![c];
                var (start, end) = kind switch
                {
                    0 => (clip.RunStart, clip.RunEnd), 1 => (clip.DiscStart, clip.DiscEnd), _ => (clip.ImageStart, clip.ImageEnd)
                };
                if (index < start || index >= end) continue;
                rect = Cut(rect, clip);
            }
            if (!rect.IsEmpty) rects.Add(rect);
        }
    }

    // What a box paints, cut by the clips around it.
    private static InkRect Area(MeasuredFlex unit, PaintedBox box)
    {
        if (box.CommandCount == 0) return InkRect.Empty;
        var area = new InkRect(box.X, box.Top, box.X + box.Width, box.Top + box.Height);
        for (var id = box.Clip; id != 0; id = unit.Clips![id - 1].Parent) area = Cut(area, unit.Clips![id - 1]);
        return area;
    }

    private static InkRect Cut(InkRect rect, ClipRegion clip)
    {
        if (clip.ClipX) rect = rect with { Left = Math.Max(rect.Left, clip.X), Right = Math.Min(rect.Right, clip.X + clip.Width) };
        if (clip.ClipY) rect = rect with { Top = Math.Max(rect.Top, clip.Top), Bottom = Math.Min(rect.Bottom, clip.Top + clip.Height) };
        return rect;
    }

    // Whether a box inside the item is positioned or has a z-index: Chrome paints it above every item.
    internal static bool HasPositioned(BlockChild child)
    {
        switch (child)
        {
            case BlockNode block:
                if (block.HoldsPositionedInline) return true;
                for (var i = 0; i < block.Children.Count; i++)
                    if (block.Children[i] is BlockNode { BoxStyle: var box } && (box.RelativePosition || box.ZIndex is not null)
                        || HasPositioned(block.Children[i])) return true;
                return false;
            case TableNode table:
                foreach (var row in table.Rows)
                    foreach (var cell in row.Cells)
                        foreach (var content in cell.Contents)
                            if (content is TableCellBlock { Node: var node } && (node.BoxStyle.RelativePosition || HasPositioned(node))) return true;
                return false;
            default: return false;
        }
    }
}
