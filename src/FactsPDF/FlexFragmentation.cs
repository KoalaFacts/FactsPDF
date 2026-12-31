namespace FactsPDF;

/// <summary>
/// Splitting a flex line or grid row between pages (CSS Fragmentation 3 applied to flex and grid
/// rows, as Chrome prints them): when a row of items that are not all short does not fit the rest
/// of the page, every item is laid out again across pages on its own, the first slice taking the
/// space left on the page and each later slice a fresh page. Each item keeps the orphans, widows
/// and break rules of ordinary block layout inside it. The row's slice on a page is as tall as the
/// page (every slice but the last) or as its tallest item's last fragment; a stretched item's box
/// is extended to the end of every slice of its row, as Chrome extends it.
/// </summary>
/// <remarks>
/// Only rows of block and text items placed at the start of the row (start, flex-start, a
/// baseline group at offset zero) or stretched are split; a row with an image or table item, or
/// with an item that is centred or moved down, fails (FPDF1302, FPDF1201) where Chrome would split it.
/// </remarks>
internal static partial class FlexLayout
{
    // Attaches the split to a unit of one row; a unit of short items that fits a page is moved
    // whole instead.
    private static MeasuredFlex Splittable(MeasuredFlex unit, List<Item> items, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation)
    {
        if (unit.KeepWhole && unit.Height <= options.ContentHeight + Epsilon) return unit;
        var charged = unit.Charged;
        return unit with
        {
            Split = (first, fresh) => SplitRow(items, charged, first, fresh, options, resolved, budget, cancellation)
        };
    }

    private static List<MeasuredFlex> SplitRow(List<Item> items, int charged, double first, double fresh, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation)
    {
        foreach (var item in items)
        {
            if (item.Child is ImageNode or TableNode)
                throw new FactsPdfException("FPDF1302",
                    "A flex or grid row with an image or table item does not fit the rest of the page; Chrome would split the row between pages, which is supported only for rows of block and text items.",
                    item.SourceOffset);
            if (Math.Abs(item.LineTop + item.CrossOffset) > Epsilon)
                throw new FactsPdfException("FPDF1201",
                    "A flex or grid row split between pages supports only items placed at the start of the row or stretched; this item is centred or moved down in its row.",
                    item.SourceOffset);
        }
        // The unit is placed as these slices instead, which are charged below.
        budget.DisplayCommands -= charged;
        var offset = Math.Max(0, fresh - first);
        var laid = new (List<LayoutPage> Pages, double End)[items.Count];
        var count = 1;
        for (var i = 0; i < items.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            laid[i] = LayoutItemPages(items[i], options, resolved, fresh, offset, cancellation);
            count = Math.Max(count, laid[i].Pages.Count);
        }
        // Every slice but the last fills its page; the last ends with the items that reach it.
        var heights = new double[count];
        for (var s = 0; s < count - 1; s++) heights[s] = s == 0 ? first : fresh;
        var last = 0d;
        for (var i = 0; i < items.Count; i++)
            if (laid[i].Pages.Count == count) last = Math.Max(last, laid[i].End - (count == 1 ? offset : 0));
        heights[count - 1] = Math.Max(0, last);

        var slices = new List<MeasuredFlex>(count);
        var roots = new PaintedBox?[items.Count];
        var content = DocumentOrder(items);
        for (var s = 0; s < count; s++)
        {
            cancellation.ThrowIfCancellationRequested();
            var shift = s == 0 ? offset : 0;
            var final = s == count - 1;
            var runs = new List<PlacedText>();
            var boxes = new List<PaintedBox>();
            var images = new List<PlacedImage>();
            var discs = new List<PlacedDisc>();
            Dictionary<int, int>? clipBases = null;
            var clipCount = 0;
            var commands = 0;
            var extents = new Extent[items.Count];
            List<EffectRegion>?[]? inner = null;
            Holds? holds = null;
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                extents[i] = new(0, 0, 0, 0, 0, 0, boxes.Count, boxes.Count, 0, 0);
                var pages = laid[i].Pages;
                var stretched = item.Align == FlexAlign.Stretch && CanStretch(item);
                var bottom = heights[s] - (final ? item.MarginBottom : 0);
                if (s >= pages.Count)
                {
                    // The item ended on an earlier page: its stretched box continues to the row's end.
                    if (stretched && roots[i] is { } root)
                    {
                        var continued = root with
                        {
                            Top = 0, Height = Math.Max(0, bottom), IsFirstFragment = false, IsLastFragment = final, Clip = 0
                        };
                        commands += continued.CommandCount;
                        if (continued.CommandCount > 0) boxes.Add(continued);
                        extents[i] = extents[i] with { BoxEnd = boxes.Count };
                    }
                    continue;
                }
                var page = pages[s];
                var clipBase = 0;
                if (page.Clips.Count > 0)
                {
                    clipBase = clipCount;
                    clipCount += page.Clips.Count;
                    (clipBases ??= [])[i] = clipBase;
                }
                var ends = s == pages.Count - 1;
                foreach (var box in page.PaintBoxes.OrderBy(box => box.Order))
                {
                    var placed = box with
                    {
                        X = box.X + item.X, Top = box.Top - shift,
                        Clip = box.Clip > 0 ? box.Clip + clipBase : 0
                    };
                    if (placed.Top < 0)
                        placed = placed with { Height = Math.Max(0, placed.Height + placed.Top), Top = 0 };
                    if (stretched && item.Child is BlockNode && box.SourceOffset == item.SourceOffset)
                    {
                        if (ends)
                            placed = placed with { Height = Math.Max(placed.Height, bottom - placed.Top), IsLastFragment = final };
                        roots[i] = placed;
                    }
                    commands += placed.CommandCount;
                    boxes.Add(placed);
                }
                extents[i] = extents[i] with { BoxEnd = boxes.Count };
            }
            List<ClipRegion>? clips = null;
            if (clipCount > 0)
            {
                clips = new List<ClipRegion>(clipCount);
                for (var c = 0; c < clipCount; c++) clips.Add(null!);
            }
            foreach (var item in content)
            {
                var index = items.IndexOf(item);
                var pages = laid[index].Pages;
                if (s >= pages.Count) continue;
                var page = pages[s];
                var dx = item.X;
                var runBase = runs.Count;
                var discBase = discs.Count;
                var imageBase = images.Count;
                var extent = extents[index] with { RunStart = runBase, DiscStart = discBase, ImageStart = imageBase };
                foreach (var run in page.Runs)
                {
                    commands += 1 + TextDecorationCommands.Count(run.Style.Decoration) + (run.Style.LinkUri is null ? 0 : 1);
                    runs.Add(run with { X = run.X + dx, Baseline = run.Baseline - fresh + shift });
                }
                foreach (var image in page.Images)
                {
                    commands++;
                    images.Add(image with { X = image.X + dx, Top = image.Top - shift });
                }
                foreach (var disc in page.Discs)
                {
                    commands++;
                    discs.Add(disc with { X = disc.X + dx, Y = disc.Y - fresh + shift });
                }
                if (page.Clips.Count > 0)
                {
                    var clipBase = clipBases![index];
                    for (var c = 0; c < page.Clips.Count; c++)
                        clips![clipBase + c] = ShiftClip(page.Clips[c], dx, -shift, clampTop: true,
                            runBase, discBase, imageBase, clipBase);
                    extent = extent with { ClipStart = clipBase, ClipEnd = clipBase + page.Clips.Count };
                }
                if (InnerRegions(page, extent) is { } own) (inner ??= new List<EffectRegion>?[items.Count])[index] = own;
                if (page.Holds is { } held)
                {
                    if (held.Boxes.Count > 0)
                        throw new FactsPdfException("FPDF1202",
                            "An absolutely positioned box in a flex or grid item or a float that is split between pages is not supported; keep the row on one page (break-inside:avoid).",
                            held.Boxes[0].Box.SourceOffset);
                    (holds ??= new()).Add(held, dx, -shift);
                }
                extents[index] = extent with { RunEnd = runs.Count, DiscEnd = discs.Count, ImageEnd = images.Count };
            }
            budget.Charge(commands, items[0].SourceOffset, options);
            var slice = new MeasuredFlex(heights[s], runs, boxes, images, discs, KeepWhole: false, Clips: clips) { Holds = holds };
            slices.Add(PaintLayers(items, extents, slice, inner, cancellation) is { } regions ? slice with { Regions = regions } : slice);
        }
        return slices;
    }

    // Lays an item out (unstretched) across pages of the given height, the first page shortened by
    // firstOffset from the top; End is where it ends on its last page.
    private static (List<LayoutPage> Pages, double End) LayoutItemPages(Item item, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        double fresh, double firstOffset, CancellationToken cancellation)
    {
        var (fragment, node) = BuildFragment(item, stretchedHeight: null, definiteHeight: false);
        var fragmentOptions = options with
        {
            PageWidth = item.OuterCross,
            PageHeight = fresh,
            Margin = 0,
            SideMargins = null,
            // Charged slice by slice by the caller.
            MaxDisplayCommands = int.MaxValue,
        };
        var end = new FragmentEnd();
        var pages = TextLayout.LayoutFragment(fragment, fragmentOptions, resolved, new LayoutBudget(), end, cancellation,
            index => index == 0 ? firstOffset : 0);
        var finish = node is null || ParagraphTag(node.Name) ? end.EndY : Math.Max(0, end.RootBlockEnd) + item.MarginBottom;
        return (pages, finish);
    }
}
