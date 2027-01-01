namespace FactsPDF;

/// <summary>
/// Atomic inline-level blocks: display:inline-block, inline-flex and inline-grid (CSS 2.1 sections
/// 9.2.4, 10.3.9 and 10.8.1; CSS Flexbox and Grid for the inline-level containers). The box is one
/// block formatting context: its content is laid out by the ordinary block layout as a one-page
/// fragment at the box's used width, and the line places the whole box like an inline image.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>An automatic width is shrink-to-fit: min(max(min-content, available), max-content), where
/// available is the containing block's width less the box's own margins, borders and padding, so the
/// box never depends on where in the line it falls.</item>
/// <item>The baseline of an inline-block is the baseline of its last line box; one without a line box
/// aligns its bottom margin edge to the baseline. An inline-flex or inline-grid box takes its first
/// baseline (a flex box: of the first baseline-aligned item on its first line, else of its first item; a
/// grid: of its first row), else its bottom margin edge (all measured in Chrome).</item>
/// <item>Text decorations of the inline ancestors do not reach its content (the reader computes its
/// style without them).</item>
/// </list>
/// What the line cannot place fails: overflow other than visible (Chrome clips the content and drops
/// the baseline to the margin edge; clipping inside a line is not implemented), relative positioning on
/// or inside the box, effects inside the box, percentage heights and vertical margins, a box taller than
/// the page, and lists inside a box that sits in a table cell. Opacity and transforms on the atomic box
/// itself are applied by the outer line's effect layer around everything the box paints.
/// </remarks>
internal static class InlineBlocks
{
    /// <summary>
    /// One laid-out inline-block at a containing block width: its margin box size, its baseline below
    /// the margin box top, and the fragment output (coordinates relative to the margin box's top left;
    /// PDF baselines and disc centres relative to <see cref="PageHeight"/>).
    /// </summary>
    internal sealed class Laid
    {
        internal required double ContainingWidth;
        internal required double OuterWidth;
        internal required double OuterHeight;
        internal required double Baseline;
        internal required LayoutPage Page;
        internal required double PageHeight;
        internal required int SourceOffset;
        internal required InlineVerticalAlign Align;
        internal required PaintEffects Effects;
        internal required double MarginLeft;
        internal required double MarginRight;
        internal required double BorderWidth;
        internal required double BorderHeight;
    }

    /// <summary>The box's outer (margin box) width in a line whose containing block is <paramref name="containingWidth"/> wide; NaN (automatic table layout and other intrinsic measures) gives the max-content contribution.</summary>
    internal static double OuterWidth(InlineBlockRun run, double containingWidth, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
        => double.IsNaN(containingWidth)
            ? IntrinsicOuter(run, options, resolved, cancellation).Max
            : Layout(run, containingWidth, options, resolved, cancellation).OuterWidth;

    /// <summary>The box's min-content contribution: its min-content outer width (a definite width when it has one).</summary>
    internal static double MinOuterWidth(InlineBlockRun run, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
        => IntrinsicOuter(run, options, resolved, cancellation).Min;

    private static (double Min, double Max) IntrinsicOuter(InlineBlockRun run, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
    {
        if (run.Intrinsic is { } cached) return cached;
        var node = run.Node;
        var box = node.BoxStyle;
        if (box.Width is { IsPercent: true } || box.MinWidth is { IsPercent: true } || box.MaxWidth is { IsPercent: true }
            || box.PaddingLeft.IsPercent || box.PaddingRight.IsPercent || box.MarginLeft.IsPercent || box.MarginRight.IsPercent)
            throw new FactsPdfException("FPDF1302",
                "Percentage widths, margins and padding of an inline-block are not supported where the line is measured for its content size (automatic table layout, flex and grid content sizes); give the box a length.",
                node.SourceOffset);
        var edges = box.PaddingLeft.Value + box.PaddingRight.Value + box.BorderLeft.EffectiveWidth + box.BorderRight.EffectiveWidth;
        var margins = (box.MarginLeftAuto ? 0 : box.MarginLeft.Value) + (box.MarginRightAuto ? 0 : box.MarginRight.Value);
        double min, max;
        if (box.Width is { } width)
            min = max = Clamp(box, Math.Max(0, width.Value - (box.BorderBoxSizing ? edges : 0)), edges, double.NaN);
        else if (BlockLayout.RatioWidth(box, edges) is { } ratioWidth) min = max = Clamp(box, ratioWidth, edges, double.NaN);
        else
        {
            var content = FlexLayout.ContentSizes(node, options, resolved, cancellation);
            min = Clamp(box, content.Min, edges, double.NaN);
            max = Clamp(box, content.Max, edges, double.NaN);
        }
        var result = (Checked(min + edges + margins, node.SourceOffset), Checked(Math.Max(min, max) + edges + margins, node.SourceOffset));
        run.Intrinsic = result;
        return result;
    }

    // min-width and max-width bound a content-box width (CSS 2.1 section 10.4).
    private static double Clamp(BoxStyle box, double content, double edges, double containingWidth)
    {
        var sizing = box.BorderBoxSizing ? edges : 0;
        if (box.MaxWidth is { } max) content = Math.Min(content, Math.Max(0, max.Resolve(containingWidth) - sizing));
        if (box.MinWidth is { } min) content = Math.Max(content, Math.Max(0, min.Resolve(containingWidth) - sizing));
        return content;
    }

    /// <summary>Lays the box out for a containing block width (cached on the run for the passes of one wrap).</summary>
    internal static Laid Layout(InlineBlockRun run, double containingWidth, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
    {
        if (run.Laid is { } cached && cached.ContainingWidth.Equals(containingWidth)) return cached;
        var original = run.Node;
        var box = original.BoxStyle;
        var offset = original.SourceOffset;
        if (box.OverflowX != OverflowKind.Visible || box.OverflowY != OverflowKind.Visible)
            throw new FactsPdfException("FPDF1201",
                "overflow other than visible on an inline-block, inline-flex or inline-grid box is not supported: Chrome clips its content inside the line, which is not implemented.",
                offset);
        if (box.RelativePosition)
            throw new FactsPdfException("FPDF1201", "position:relative on an inline-block, inline-flex or inline-grid box is not supported.", offset);
        if (box.MarginTop.IsPercent || box.MarginBottom.IsPercent || box.Height is { IsPercent: true }
            || box.MinHeight is { IsPercent: true } || box.MaxHeight is { IsPercent: true })
            throw new FactsPdfException("FPDF1201",
                "Percentage heights and vertical margins on an inline-block, inline-flex or inline-grid box are not supported.", offset);
        double Of(CssLength length) => Checked(length.Resolve(containingWidth), offset);
        var paddingLeft = Math.Max(0, Of(box.PaddingLeft));
        var paddingRight = Math.Max(0, Of(box.PaddingRight));
        var paddingTop = Math.Max(0, Of(box.PaddingTop));
        var paddingBottom = Math.Max(0, Of(box.PaddingBottom));
        var edges = paddingLeft + paddingRight + box.BorderLeft.EffectiveWidth + box.BorderRight.EffectiveWidth;
        var verticalEdges = paddingTop + paddingBottom + box.BorderTop.EffectiveWidth + box.BorderBottom.EffectiveWidth;
        var marginLeft = box.MarginLeftAuto ? 0 : Of(box.MarginLeft);
        var marginRight = box.MarginRightAuto ? 0 : Of(box.MarginRight);
        if (marginLeft < 0 || marginRight < 0)
            throw new FactsPdfException("FPDF1201", "A negative horizontal margin on an inline-block box is not supported.", offset);
        var marginBottom = Checked(box.MarginBottom.Value, offset);
        double content;
        if (box.Width is { } width) content = Math.Max(0, Of(width) - (box.BorderBoxSizing ? edges : 0));
        else if (BlockLayout.RatioWidth(box, edges) is { } fromHeight) content = fromHeight;
        else
        {
            var (min, max) = FlexLayout.ContentSizes(original, options, resolved, cancellation);
            var available = containingWidth - marginLeft - marginRight - edges;
            content = Math.Min(Math.Max(min, available), Math.Max(min, max));
        }
        content = Clamp(box, content, edges, containingWidth);
        var outerWidth = Checked(content + edges + marginLeft + marginRight, offset);
        var verticalSizing = box.BorderBoxSizing ? verticalEdges : 0;
        CssLength? ContentHeight(CssLength? length) =>
            length is { } value ? new CssLength(Math.Max(0, value.Value - verticalSizing)) : null;
        var sized = box with
        {
            Width = new CssLength(content),
            BorderBoxSizing = false,
            MinWidth = null,
            MaxWidth = null,
            MarginLeft = new CssLength(marginLeft),
            MarginRight = new CssLength(marginRight),
            MarginLeftAuto = false,
            MarginRightAuto = false,
            PaddingLeft = new CssLength(paddingLeft),
            PaddingRight = new CssLength(paddingRight),
            PaddingTop = new CssLength(paddingTop),
            PaddingBottom = new CssLength(paddingBottom),
            Height = ContentHeight(box.Height),
            MinHeight = ContentHeight(box.MinHeight),
            MaxHeight = ContentHeight(box.MaxHeight),
            // vertical-align places the box in its line; inside the fragment it is a plain block.
            InlineAlign = default,
        };
        // The atomic box's own opacity/transform belongs to the outer line page; applying it inside
        // this one-box fragment would check it against the box's own width instead of the sheet.
        if (box.Effects.CreatesStackingContext)
            sized = sized with
            {
                Effects = box.Effects with
                {
                    Opacity = 1,
                    Transform = null,
                    Translate = null,
                    Rotate = null,
                    Scale = null
                }
            };
        var node = new BlockNode(original.Name, original.Style, sized, offset);
        foreach (var child in original.Children) node.Add(child);
        var fragment = new DocumentRoot { HasLists = true };
        fragment.Children.Add(node);
        var usableHeight = options.ContentHeight;
        var fragmentOptions = options with
        {
            PageWidth = outerWidth,
            PageHeight = usableHeight,
            Margin = 0,
            SideMargins = null,
            MaxPages = 1,
            // Charged when the line places the box.
            MaxDisplayCommands = int.MaxValue,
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
                "An inline-block is taller than the usable page height; inline-blocks are not split across pages.", offset);
        }
        var page = pages[0];
        if (page.Clips.Count > 0)
            throw new FactsPdfException("FPDF1201",
                "Clipped content (overflow other than visible) inside an inline-block, inline-flex or inline-grid box is not supported.", offset);
        if (page.Effects.Exists(region => region.HoldsItems))
            throw new FactsPdfException("FPDF1201",
                "Flex items, grid items or floats that overlap one another inside an inline-block, inline-flex or inline-grid box are not supported. Give the content room, or clip it with overflow:hidden.", page.Effects[0].SourceOffset);
        if (page.Effects.Count > 0)
            throw new FactsPdfException("FPDF1201",
                "opacity below 1, transforms and relative positioning inside an inline-block, inline-flex or inline-grid box are not supported.",
                page.Effects[0].SourceOffset);
        var outerHeight = Math.Max(0, end.RootBlockEnd) + marginBottom;
        // The last (inline-block) or first (inline-flex, inline-grid) line-box baseline below the
        // margin box top; without one, the bottom margin edge.
        var baseline = original is ControlNode control ? Math.Min(control.InlineBaseline, outerHeight)
            : box.Flex.InlineTable ? double.IsNaN(end.TableBaseline) ? outerHeight : end.TableBaseline
            : box.HasItems
            ? double.IsNaN(end.FirstLineBaseline) ? outerHeight : end.FirstLineBaseline
            : double.IsNaN(end.LastLineBaseline) ? outerHeight : end.LastLineBaseline;
        var laid = new Laid
        {
            ContainingWidth = containingWidth,
            OuterWidth = outerWidth,
            OuterHeight = Checked(outerHeight, offset),
            Baseline = baseline,
            Page = page,
            PageHeight = usableHeight,
            SourceOffset = offset,
            Align = box.InlineAlign,
            Effects = box.Effects,
            MarginLeft = marginLeft,
            MarginRight = marginRight,
            BorderWidth = Math.Max(0, content + paddingLeft + paddingRight + box.BorderLeft.EffectiveWidth + box.BorderRight.EffectiveWidth),
            BorderHeight = Math.Max(0, end.RootBlockEnd),
        };
        run.Laid = laid;
        return laid;
    }

    /// <summary>
    /// Places a laid-out box whose margin box starts at <paramref name="x"/> and whose margin box top is
    /// at PDF y <paramref name="top"/> (measured upward like the line's baseline); images and paint go
    /// to <paramref name="images"/> with tops measured downward from <paramref name="topOrigin"/>.
    /// The box's backgrounds and borders travel as image decorations (with no source offset, so Tagged
    /// PDF writes them as artifacts), so they paint in line order above the block backgrounds and the
    /// inline box fragments around them, as inline content does.
    /// </summary>
    internal static void Place(Laid laid, double x, double top, double topOrigin, List<PlacedText> runs,
        List<PlacedImage>? images, List<PlacedDisc>? discs, Action<int, int> charge, CancellationToken cancellation,
        LayoutPage? effectPage = null, Func<int>? nextPaintOrder = null)
    {
        var page = laid.Page;
        if (images is null)
            throw new FactsPdfException("FPDF1201",
                "An inline-block, inline-flex or inline-grid box is not supported here (table captions and page headers and footers).",
                laid.SourceOffset);
        if (discs is null && page.Discs.Count > 0)
            throw new FactsPdfException("FPDF1201",
                "A list inside an inline-block, inline-flex or inline-grid box in a table cell is not supported.", laid.SourceOffset);
        charge(TableCellBlocks.Commands(page), laid.SourceOffset);
        var outerTop = topOrigin - top;
        var shift = top - laid.PageHeight;
        var runStart = runs.Count;
        var discStart = discs?.Count ?? 0;
        var imageStart = images.Count;
        var boxes = page.PaintBoxes;
        var ordered = boxes.Count > 1 ? boxes.OrderBy(static box => box.Order).ToList() : boxes;
        foreach (var box in ordered)
        {
            cancellation.ThrowIfCancellationRequested();
            images.Add(new PlacedImage(null, x + box.X, outerTop + box.Top, box.Width, box.Height,
                Decoration: box with { X = 0, Top = 0 }));
        }
        foreach (var image in page.Images)
            images.Add(image with { X = image.X + x, Top = image.Top + outerTop });
        foreach (var run in page.Runs)
            runs.Add(run with { X = run.X + x, Baseline = run.Baseline + shift });
        if (discs is not null)
            foreach (var disc in page.Discs)
                discs.Add(disc with { X = disc.X + x, Y = disc.Y + shift });
        if (laid.Effects.CreatesStackingContext)
        {
            if (effectPage is null || images is null)
                throw new FactsPdfException("FPDF1201",
                    "opacity and transforms on an inline-block, inline-flex or inline-grid box are not supported in this layout context.", laid.SourceOffset);
            PdfMatrix? matrix = null;
            if (laid.Effects.HasTransform)
            {
                var borderLeft = x + laid.MarginLeft;
                var (_, pdf) = CssEffects.Resolve(laid.Effects, borderLeft, outerTop, laid.BorderWidth, laid.BorderHeight,
                    topOrigin, laid.SourceOffset);
                matrix = pdf;
            }
            var order = nextPaintOrder is null ? effectPage.Effects.Count + 1 : nextPaintOrder();
            effectPage.WritableEffects.Add(new EffectRegion(laid.Effects.Alpha, matrix, order, laid.SourceOffset,
                runStart, runs.Count, discStart, discs?.Count ?? 0, imageStart, images.Count, 0, 0, effectPage.Clips.Count));
        }
    }

    private static double Checked(double value, int offset) =>
        double.IsFinite(value) ? value
        : throw new FactsPdfException("FPDF1302", "An inline-block length is outside the supported range.", offset);
}
