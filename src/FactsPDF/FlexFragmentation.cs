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
/// Only rows of block and text items are split; a row with an image or table item fails (FPDF1302)
/// where Chrome would split it.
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

    // A row of floats that does not fit the rest of the page, as Chrome prints it: every float is placed on its
    // own, so one that fits stays and one that does not moves to the next page (never above an earlier float),
    // and on each page the floats that are there go to their side afresh, whatever stood beside them before.
    // The unit moved whole before this was done; it still does where the split is not supported.
    private static MeasuredFlex SplittableFloats(MeasuredFlex unit, List<Item> items, double rowX, double rowWidth, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation)
    {
        var whole = unit.KeepWhole && unit.Height <= options.ContentHeight + Epsilon;
        var charged = unit.Charged;
        return unit with
        {
            KeepWhole = false,
            Split = (first, fresh) =>
            {
                var before = budget.DisplayCommands;
                try
                {
                    return SplitRow(items, charged, first, fresh, options, resolved, budget, cancellation, (rowX, rowWidth));
                }
                catch (FactsPdfException) when (whole)
                {
                    budget.DisplayCommands = before;
                    return [new MeasuredFlex(0, [], [], [], [], KeepWhole: false), unit];
                }
            }
        };
    }

    private static bool Used(LayoutPage page) =>
        page.Runs.Count > 0 || page.PaintBoxes.Count > 0 || page.Images.Count > 0 || page.Discs.Count > 0;

    private static int FirstUsed(List<LayoutPage> pages)
    {
        for (var i = 0; i < pages.Count; i++)
            if (Used(pages[i])) return i;
        return 0;
    }

    private static List<MeasuredFlex> SplitRow(List<Item> items, int charged, double first, double fresh, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation, (double X, double Width)? floats = null)
    {
        foreach (var item in items)
        {
            if (item.Child is ImageNode or TableNode)
                throw new FactsPdfException("FPDF1302",
                    "A flex or grid row with an image or table item does not fit the rest of the page; Chrome would split the row between pages, which is supported only for rows of block and text items.",
                    item.SourceOffset);
            if (item.LineTop + item.CrossOffset is var moved && (moved < -Epsilon || floats is not null && moved > Epsilon))
                throw new FactsPdfException("FPDF1201",
                    "A flex or grid row split between pages does not support an item that overflows its row at the top.",
                    item.SourceOffset);
        }
        // The unit is placed as these slices instead, which are charged below.
        budget.DisplayCommands -= charged;
        var offset = Math.Max(0, fresh - first);
        var laid = new (List<LayoutPage> Pages, double End, bool OnlyMargins)[items.Count];
        var count = 1;
        // The slice of the row an item's first page stands on: a float never starts above an earlier one.
        var skip = new int[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            cancellation.ThrowIfCancellationRequested();
            // An item moved down in the unbroken row keeps that distance from the row's top, across the page end.
            var start = offset + Math.Max(0, items[i].LineTop + items[i].CrossOffset);
            for (; start >= fresh - Epsilon && start > offset; start = Math.Max(0, start - fresh)) skip[i]++;
            laid[i] = LayoutItemPages(items[i], options, resolved, fresh, start, cancellation);
            count = Math.Max(count, laid[i].Pages.Count + skip[i]);
        }
        if (floats is not null)
        {
            var start = 0;
            count = 1;
            for (var i = 0; i < items.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var own = FirstUsed(laid[i].Pages);
                // A bottom margin that does not fit the page takes its float to the next one.
                if (start == 0 && own == 0 && offset > 0 && laid[i].Pages.Count == 1 && laid[i].End > fresh + Epsilon) start = 1;
                if (own < start)
                {
                    laid[i] = LayoutItemPages(items[i], options, resolved, fresh, 0, cancellation);
                    skip[i] = start;
                    own = start + FirstUsed(laid[i].Pages);
                }
                start = own;
                count = Math.Max(count, laid[i].Pages.Count + skip[i]);
            }
        }
        // Every slice but the last fills its page; the last ends with the items that reach it.
        var heights = new double[count];
        for (var s = 0; s < count - 1; s++) heights[s] = s == 0 ? first : fresh;
        var last = 0d;
        for (var i = 0; i < items.Count; i++)
            if (laid[i].Pages.Count + skip[i] == count) last = Math.Max(last, laid[i].End - (count == 1 ? offset : 0));
        heights[count - 1] = Math.Max(0, last);
        var cutsMargins = false;
        if (floats is null && count == 1 && last > first + Epsilon
            && Enumerable.Range(0, items.Count).All(i => laid[i].End <= fresh + Epsilon || laid[i].OnlyMargins))
        {
            // Only bottom margins inside the items cross the page end. A stretched item's box goes on below it for the
            // rest of the margin; any other item ends with the page.
            var rest = 0d;
            for (var i = 0; i < items.Count; i++)
                if (items[i].Align == FlexAlign.Stretch && CanStretch(items[i])) rest = Math.Max(rest, laid[i].End - fresh);
            cutsMargins = rest <= Epsilon;
            heights = cutsMargins ? [first] : [first, rest];
            count = heights.Length;
        }
        // Nothing stays on the first page: it takes no room there.
        if (floats is not null && count > 1 && !Enumerable.Range(0, items.Count).Any(i => skip[i] == 0 && Used(laid[i].Pages[0])))
            heights[0] = 0;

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
            var xs = new double[items.Count];
            double leftEdge = 0, rightEdge = floats?.Width ?? 0;
            for (var i = 0; i < items.Count; i++)
            {
                xs[i] = items[i].X;
                if (floats is not { } row || s < skip[i] || s - skip[i] >= laid[i].Pages.Count || !Used(laid[i].Pages[s - skip[i]])) continue;
                var outer = items[i].Outer;
                if (items[i].Box.Float == BoxFloat.Right) xs[i] = row.X + (rightEdge -= outer);
                else
                {
                    xs[i] = row.X + leftEdge;
                    leftEdge += outer;
                }
            }
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                extents[i] = new(0, 0, 0, 0, 0, 0, boxes.Count, boxes.Count, 0, 0);
                if (s < skip[i]) continue;
                var pages = laid[i].Pages;
                var stretched = item.Align == FlexAlign.Stretch && CanStretch(item);
                var bottom = heights[s] - (final ? item.MarginBottom : 0);
                if (s - skip[i] >= pages.Count)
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
                var page = pages[s - skip[i]];
                var clipBase = 0;
                if (page.Clips.Count > 0)
                {
                    clipBase = clipCount;
                    clipCount += page.Clips.Count;
                    (clipBases ??= [])[i] = clipBase;
                }
                var ends = s - skip[i] == pages.Count - 1;
                foreach (var box in page.PaintBoxes.OrderBy(box => box.Order))
                {
                    var placed = box with
                    {
                        X = box.X + xs[i], Top = box.Top - shift,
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
            var layoutRight = double.NegativeInfinity;
            foreach (var item in content)
            {
                var index = items.IndexOf(item);
                var pages = laid[index].Pages;
                if (s < skip[index] || s - skip[index] >= pages.Count) continue;
                var page = pages[s - skip[index]];
                var dx = xs[index];
                layoutRight = Math.Max(layoutRight, page.LayoutRight + dx);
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
            var slice = new MeasuredFlex(heights[s], runs, boxes, images, discs, KeepWhole: false, Clips: clips) 
            {
                Holds = holds, LayoutRight = layoutRight, CutsMargins = cutsMargins,
            };
            slices.Add(PaintLayers(items, extents, slice, inner, cancellation) is { } regions ? slice with { Regions = regions } : slice);
        }
        return slices;
    }

    // Lays an item out (unstretched) across pages of the given height, the first page shortened by
    // firstOffset from the top; End is where it ends on its last page, and OnlyMargins whether nothing but its
    // content's bottom margin reaches past that page.
    private static (List<LayoutPage> Pages, double End, bool OnlyMargins) LayoutItemPages(Item item, PdfOptions options,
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
        return (pages, finish, finish > fresh + Epsilon && end.RootMarginTop <= fresh + Epsilon);
    }
}
