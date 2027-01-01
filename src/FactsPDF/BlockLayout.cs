namespace FactsPDF;

internal abstract record BlockLayoutStep;
internal sealed record BeginBlockExtras(
    double? FixedOuterHeight = null,
    double? IndivisibleEmptyClosingMargin = null,
    double? MaximumOuterHeight = null,
    RelativeShift? Relative = null);
internal sealed record BeginBlock(double PaddingTop, BoxStyle Style, double X,
    double OuterWidth, Rgb TextColor, int SourceOffset, bool IsParagraph,
    double MarginTop = 0, double RequiredRuleHeight = 0,
    double MinimumOuterHeight = 0, double TrailingSpace = 0,
    double DeferredBlankParagraphMargin = 0,
    TextVisibility Visibility = TextVisibility.Visible, double BottomEdges = 0,
    BeginBlockExtras? Extras = null) : BlockLayoutStep
{
    internal double? FixedOuterHeight => Extras?.FixedOuterHeight;
    internal double? IndivisibleEmptyClosingMargin => Extras?.IndivisibleEmptyClosingMargin;
    internal double? MaximumOuterHeight => Extras?.MaximumOuterHeight;
    internal RelativeShift? Relative => Extras?.Relative;
}
/// <summary>
/// The offset of a position:relative box (CSS 2.1 section 9.4.3), in points: right and down are positive.
/// NegativeZ: the box has a negative z-index, so it paints below the in-flow content around it. A class, so a
/// layout step of a box that is not relatively positioned carries only a null reference.
/// </summary>
internal sealed record RelativeShift(double Dx, double Dy, bool NegativeZ)
{
    internal bool Moves => Dx != 0 || Dy != 0;
}
internal sealed record EndBlock(double PaddingBottom, double MarginBottom = 0) : BlockLayoutStep
{
    /// <summary>The absolutely positioned boxes whose containing block closes here.</summary>
    internal List<AbsoluteBox>? Absolutes => Block?.Absolutes;

    /// <summary>The closing block, when positioned boxes can refer to it.</summary>
    internal ContainingBlock? Block { get; init; }
}
internal sealed record LayoutParagraph(Paragraph Paragraph, double ContentX, double ContentWidth,
    ListMarker? Marker = null, double MarkerRightX = 0, bool Ellipsis = false) : BlockLayoutStep
{
    /// <summary>The bottom padding and border of the boxes that end with this paragraph: Chrome keeps them on
    /// the page of the paragraph's last line, so the line moves to the next page when they do not fit.</summary>
    internal double ClosingEdges { get; init; }
}
internal sealed record LayoutImage(ImageNode Node, double X, double ContentX, double ContentTop,
    double Width, double Height, double OuterWidth, double OuterHeight, double MarginTop = 0, double MarginBottom = 0) : BlockLayoutStep;
internal sealed record LayoutHeadingGroup(IReadOnlyList<BlockChild> Children, int Start, int End,
    double ContentWidth) : BlockLayoutStep;
internal sealed record LayoutTable(TableNode Node, double X, double AvailableWidth,
    double MarginTop = 0, double MarginBottom = 0) : BlockLayoutStep
{
    /// <summary>The share of the room the table's used width leaves that an auto left margin takes:
    /// 1 for margin-left:auto alone, 0.5 for both sides (the table is centred), otherwise 0.</summary>
    internal double AutoLeftShare { get; init; }
    /// <summary>Whether the block around the table is right-to-left.</summary>
    internal bool RightToLeft { get; init; }

    /// <summary>The content width of the containing block, which percentages resolve against; the available width
    /// is this less the table's own fixed margins.</summary>
    internal double ContainingWidth { get; init; } = AvailableWidth;

    /// <summary>How wide a table with a width of its own may be: it overflows its containing block to the right, as
    /// in Chrome, but not the page area (or the cell or item) all of it is laid out in.</summary>
    internal double Room { get; init; } = AvailableWidth;
}
internal sealed record LayoutFlexLine(BlockNode Container, double X, double ContentWidth,
    double VerticalEdges) : BlockLayoutStep
{
    /// <summary>A row of floats that reaches below the boxes it ends: it takes no room in them.</summary>
    internal bool Below { get; init; }

    /// <summary>The bottom padding and border of the boxes that end with the container's last row (not a row of floats):
    /// Chrome keeps them on the page of that row, so the row moves to the next page when they do not fit.</summary>
    internal double ClosingEdges { get; init; }

    /// <summary>Whether the container itself has such an edge.</summary>
    internal bool OwnEdge { get; init; }
}
/// <summary>The end of the boxes that floats reach below: what follows starts below those floats.</summary>
internal sealed record FloatFloor : BlockLayoutStep;
internal sealed record LayoutGrid(BlockNode Container, double X, double ContentWidth, double VerticalEdges) : BlockLayoutStep
{
    /// <summary>As for a flex line.</summary>
    internal double ClosingEdges { get; init; }
}
/// <summary>An empty box no margin collapses through: the blank display:table box of a clearfix.</summary>
internal sealed record LayoutBarrier(int SourceOffset) : BlockLayoutStep;
internal sealed record LayoutColumns(BlockNode Container, double X, double ContentWidth, double VerticalEdges) : BlockLayoutStep;

/// <summary>
/// Iterative, lazy containing-block resolution. All positions are PDF points;
/// percentages (even vertical padding) use the parent content-box width.
/// M8 adds per-page box fragments with sliced background and side borders.
/// </summary>
internal static class BlockLayout
{
    // The frames on top of the stack that have no child left end right after the content being laid out.
    private static double ClosingEdges(Stack<Frame> frames)
    {
        var edges = 0d;
        foreach (var frame in frames)
        {
            if (frame.IsRoot || frame.Index != frame.Children.Count || frame.DefiniteHeight is not null) break;
            edges += frame.Bottom;
        }
        return edges;
    }

    private readonly record struct Frame(IReadOnlyList<BlockChild> Children, int Index, double X,
        double ContentWidth, double Bottom, bool IsRoot,
        double MarkerRightX = 0, int KeepUntil = 0, double MarginBottom = 0, bool IsDocumentBody = false,
        double? ParagraphMarginBasis = null, bool Ellipsis = false, double? DefiniteHeight = null, bool RightToLeft = false, double? BlockShare = null,
        ContainingBlock? Block = null, bool Leaky = false);

    // fragment: the root is a self-contained fragment (a flex item, a table cell's block content), whose
    // containing block height is not known here. resolved: the font cache intrinsic widths are measured with.
    internal static IEnumerable<BlockLayoutStep> Steps(DocumentRoot root, PdfOptions options,
        CancellationToken cancellation, ListLayout? lists = null,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)>? resolved = null, bool fragment = false)
    {
        ArgumentNullException.ThrowIfNull(root);
        resolved ??= new();
        // Created by the first box sized from its content, so a page without one allocates nothing.
        FlexLayout.Intrinsic.Cache? intrinsic = null;
        var frames = new Stack<Frame>();
        if (root.FlexRootOffset >= 0)
            FlexLayout.CheckRootFlexNoOp(root, options, cancellation);
        if (!fragment) CheckRootWidth(root, options);
        var bodyPresent = !fragment && root.Children.Count == 1 && root.Children[0] is BlockNode { Name: "body" };
        // CSS Writing Modes 4, section 8: the body's direction is the one of the block around it as well.
        var pageDirection = root.Children.Count == 1 && root.Children[0] is BlockNode { Name: "body" } pageBody ? pageBody.Style : root.RootStyle;
        frames.Push(new(root.Children, 0, options.MarginLeft, options.ContentWidth, 0, true,
            DefiniteHeight: bodyPresent ? RootHeight(root, options) : null, RightToLeft: pageDirection is { RightToLeft: true }, BlockShare: TextDirection.BlockShare(root.RootStyle)));
        while (frames.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var frame = frames.Pop();
            if (frame.Index == frame.Children.Count)
            {
                if (!frame.IsRoot) yield return new EndBlock(frame.Bottom, frame.MarginBottom) { Block = frame.Block };
                // The outermost of the boxes that floats reach below is closed.
                if (frame.Leaky && !(frames.Count > 0 && frames.Peek() is { Leaky: true } around && around.Index == around.Children.Count))
                    yield return new FloatFloor();
                continue;
            }
            if (frame.Index >= frame.KeepUntil && frame.Children[frame.Index] is BlockNode candidate &&
                HeadingKeep.IsHeading(candidate.Name) && candidate.Style.KeepWithNext)
            {
                var (end, valid) = HeadingKeep.Find(frame.Children, frame.Index, cancellation);
                frame = frame with { KeepUntil = end };
                if (valid) yield return new LayoutHeadingGroup(frame.Children, frame.Index, end, frame.ContentWidth);
            }
            frames.Push(frame with { Index = frame.Index + 1 });
            var child = frame.Children[frame.Index];
            // A table that could not stay whole on a page is laid out as the boxes that stand for it (TableAsBlocks).
            if (child is TableNode { AsBlocks: { } asBlocks }) child = asBlocks;
            switch (child)
            {
                case TableNode table:
                {
                    // An inline-table is the first inline-level box of its block: the block's
                    // text-indent moves its left edge, and a percentage width still resolves against
                    // the containing block, so the table can extend past the page as in Chrome.
                    var inlineX = frame.X;
                    if (table.BoxStyle.Flex is { InlineTable: true, InlineTableIndent: { } indent } && frame.Index == 0)
                        inlineX += Checked(indent.Resolve(frame.ContentWidth), table.SourceOffset);
                    var (marginLeft, marginRight, autoShare) = TableLayout.HorizontalMargins(table, frame.ContentWidth, frame.RightToLeft, frame.BlockShare);
                    yield return new LayoutTable(table, inlineX + marginLeft, frame.ContentWidth - marginLeft - marginRight,
                        Checked(table.BoxStyle.MarginTop.Resolve(frame.ContentWidth), table.SourceOffset),
                        Checked(table.BoxStyle.MarginBottom.Resolve(frame.ContentWidth), table.SourceOffset))
                    {
                        AutoLeftShare = autoShare, RightToLeft = frame.RightToLeft, ContainingWidth = frame.ContentWidth,
                        Room = Math.Max(frame.ContentWidth - marginLeft - marginRight,
                            options.MarginLeft + options.ContentWidth - inlineX - marginLeft)
                    };
                    break;
                }
                case ImageNode image:
                {
                    var geometry = ImageLayout.Resolve(image, frame.ContentWidth);
                    // A block image is placed like a block of its own width: auto margins share the room left.
                    var box = image.BoxStyle;
                    var marginLeft = box.MarginLeftAuto ? 0 : Checked(box.MarginLeft.Resolve(frame.ContentWidth), image.SourceOffset);
                    var marginRight = box.MarginRightAuto ? 0 : Checked(box.MarginRight.Resolve(frame.ContentWidth), image.SourceOffset);
                    var free = Math.Max(0, frame.ContentWidth - geometry.OuterWidth - marginLeft - marginRight);
                    if (frame.RightToLeft && geometry.OuterWidth + marginLeft + marginRight > frame.ContentWidth + 0.000001)
                        throw new FactsPdfException("FPDF1201", "An image wider than its right-to-left block is not supported.", image.SourceOffset);
                    if (box.MarginLeftAuto) marginLeft = box.MarginRightAuto ? free / 2 : free;
                    else if (!box.MarginRightAuto) marginLeft += free * (frame.BlockShare ?? (frame.RightToLeft ? 1 : 0));
                    var x = frame.X + marginLeft;
                    yield return new LayoutImage(image, x, x + geometry.Left, geometry.Top,
                        geometry.Width, geometry.Height, geometry.OuterWidth, geometry.OuterHeight,
                        Checked(box.MarginTop.Resolve(frame.ContentWidth), image.SourceOffset),
                        Checked(box.MarginBottom.Resolve(frame.ContentWidth), image.SourceOffset));
                    break;
                }
                case FlexLine line:
                    yield return new LayoutFlexLine(line.Container, frame.X, frame.ContentWidth, line.VerticalEdges)
                    {
                        Below = line.Container.FloatsBelow,
                        ClosingEdges = line.Container.BoxStyle.Floats == FloatRole.Row ? 0 : ClosingEdges(frames),
                        OwnEdge = frame.Bottom > 0,
                    };
                    break;
                case GridRows rows:
                    yield return new LayoutGrid(rows.Container, frame.X, frame.ContentWidth, rows.VerticalEdges) { ClosingEdges = ClosingEdges(frames) };
                    break;
                case ColumnRows columns:
                    yield return new LayoutColumns(columns.Container, frame.X, frame.ContentWidth, columns.VerticalEdges);
                    break;
                case Paragraph paragraph:
                    yield return new LayoutParagraph(
                        ResolveParagraphMargins(paragraph, frame.ParagraphMarginBasis ?? frame.ContentWidth, options),
                        frame.X, frame.ContentWidth,
                        lists?.Marker(paragraph), frame.MarkerRightX, frame.Ellipsis) { ClosingEdges = ClosingEdges(frames) };
                    break;
                case BlockNode { BoxStyle.Floats: FloatRole.Barrier } barrier:
                    yield return new LayoutBarrier(barrier.SourceOffset);
                    break;
                case BlockNode node:
                {
                    var style = ReferenceEquals(node, root.ShrunkBody) ? node.BoxStyle with { Width = null } : node.BoxStyle;
                    // Chrome prints the scrollbars of a scrolling box and gives them room; they are not drawn here.
                    if (style.OverflowX == OverflowKind.Scroll || style.OverflowY == OverflowKind.Scroll)
                        throw new FactsPdfException("FPDF1201",
                            "overflow:scroll prints scrollbars, which are not supported; use hidden, clip or visible.", node.SourceOffset);
                    var containing = frame.ContentWidth;
                    // A percentage height refers to the containing block's definite height; without one it
                    // computes to auto (height), 0 (min-height) or none (max-height). A fragment's root does
                    // not know its containing block height, so a percentage there fails.
                    var percentHeights = style.Height is { IsPercent: true } || style.MinHeight is { IsPercent: true }
                        || style.MaxHeight is { IsPercent: true };
                    if (percentHeights && style.HasItems)
                        throw new FactsPdfException("FPDF1201",
                            "Percentage heights on a flex or grid container are not supported; use a length.", node.SourceOffset);
                    if (percentHeights && frame.DefiniteHeight is null && fragment)
                        throw new FactsPdfException("FPDF1201",
                            "A percentage height inside a flex item, grid item or table cell refers to a containing block height that is not supported; use a length.",
                            node.SourceOffset);
                    if (style.MaxHeight is not null && style.HasItems)
                        throw new FactsPdfException("FPDF1201",
                            "max-height is not supported on a flex or grid container.", node.SourceOffset);
                    if (percentHeights)
                        style = style with
                        {
                            Height = ResolveHeight(style.Height, frame.DefiniteHeight, node.SourceOffset),
                            MinHeight = ResolveHeight(style.MinHeight, frame.DefiniteHeight, node.SourceOffset),
                            MaxHeight = ResolveHeight(style.MaxHeight, frame.DefiniteHeight, node.SourceOffset)
                        };
                    (double Min, double Max)? contentSizes = NeedsContentSizes(style)
                        ? ContentSizes(node, options, resolved, cancellation, intrinsic ??= new(options)) : null;
                    var (marginLeft, marginRight, width) = ResolveMargins(style, containing, node.SourceOffset, contentSizes);
                    var box = ResolveBox(style, width, node.SourceOffset, containing, contentSizes);
                    // CSS 2.1 section 10.3.3: a right-to-left containing block gives up the left margin, so the box
                    // stands at the right and one that is too wide reaches out of the left.
                    if (frame.RightToLeft && containing - marginLeft - marginRight - box.OuterWidth is var spare
                        && (spare < -0.000001 || spare > 0.000001 && !style.MarginLeftAuto && !style.MarginRightAuto && frame.BlockShare is null))
                        marginLeft += spare;
                    if (frame.RightToLeft && (options.RightToLeft && marginLeft < -0.000001 || style.Flex.JustifySelf is not null))
                        throw new FactsPdfException("FPDF1201", style.Flex.JustifySelf is not null
                            ? "justify-self in right-to-left content is not supported."
                            : "A box that reaches out of the left of its block is not supported with a right-to-left root element; set the direction on the body.",
                            node.SourceOffset);
                    // Chrome applies justify-self to a block-level box in normal flow: centre or end
                    // align its margin box in the containing block when the width leaves free space.
                    if (style.Flex.JustifySelf is { } justify && justify is FlexAlign.Center or FlexAlign.End or FlexAlign.FlexEnd or FlexAlign.SafeEnd or FlexAlign.SafeFlexEnd)
                    {
                        var free = containing - box.OuterWidth - marginLeft - marginRight;
                        if (free > 0) marginLeft += justify == FlexAlign.Center ? free / 2 : free;
                    }
                    // text-align:-webkit-center and its siblings place the block, unless a margin or justify-self does.
                    else if (frame.BlockShare is > 0 and var share && !style.MarginLeftAuto && !style.MarginRightAuto && style.Flex.JustifySelf is null)
                        marginLeft += Math.Max(0, containing - box.OuterWidth - marginLeft - marginRight) * share;
                    var x = frame.X + marginLeft;
                    // Chrome cuts what a negative margin moves out of the page area; nothing is cut here.
                    if ((marginLeft < 0 || marginRight < 0)
                        && (x < options.MarginLeft - 0.01 || x + box.OuterWidth > options.MarginLeft + options.ContentWidth + 0.01))
                        throw new FactsPdfException("FPDF1201",
                            frame.RightToLeft ? "A box that reaches out of the left of its right-to-left block and out of the page area is not supported."
                                : "A negative margin that moves the box out of the area it is laid out in is not supported.", node.SourceOffset);
                    // An outside marker box ends where its item's border box starts (Chrome); the marker's
                    // own width and suffix space set how far left it is painted (see ListMarker).
                    var markerRight = node.Name == "li" ? x : frame.MarkerRightX;
                    if (node.Name == "li") lists?.EnterItem(node, x);
                    // Margins live outside the painted box. They advance the
                    // vertical cursor once, unlike continuation-page padding.
                    var marginTop = Checked(style.MarginTop.Resolve(containing), node.SourceOffset);
                    var marginBottom = Checked(style.MarginBottom.Resolve(containing), node.SourceOffset);
                    // A percentage outside margin is indivisible: even a
                    // multi-page panel cannot place one margin taller than
                    // a fresh page. Reject before deferred empty spacing can
                    // be discarded when the next paragraph starts a new page.
                    var usablePageHeight = options.ContentHeight;
                    if ((style.MarginTop.IsPercent && marginTop > usablePageHeight + 0.000001) ||
                        (style.MarginBottom.IsPercent && marginBottom > usablePageHeight + 0.000001))
                        throw new FactsPdfException("FPDF1302",
                            "Percentage outside margin cannot fit on a usable PDF page.", node.SourceOffset);
                    // Empty report placeholders may contain explicit, zero-height
                    // <p></p> slots. They still have no fragment in which to
                    // split an outside percentage margin; do not silently drop
                    // the closing gap when their successor starts a new page.
                    // A paragraph with text, breaks, authored spacing or paint
                    // is not an empty slot and retains normal layout.
                    // Even content-free nested wrappers can reserve real vertical
                    // padding. Measure their mandatory geometry before a blank
                    // percentage-margin panel chooses its page, rather than
                    // dropping its closing gap when a following line paginates.
                    var blankNestedHeight = 0d;
                    var blankParagraphMargin = 0d;
                    var blankNested = (style.MarginTop.IsPercent || style.MarginBottom.IsPercent) &&
                        TryMeasureUnpaintedBlankContents(node, box.Inner, cancellation,
                            out blankNestedHeight, out blankParagraphMargin);
                    var noOccupiedChildren = node.Children.Count == 0 ||
                        node.Children.All(child => child is BlockNode paragraph &&
                            paragraph.Name == "p" && paragraph.Children.Count == 1 &&
                            paragraph.Children[0] is Paragraph content &&
                            content.Runs.Count == 0 &&
                            HasNoParagraphOutsideMargin(paragraph.Style) &&
                            !paragraph.Style.BreakBefore && !paragraph.Style.BreakAfter &&
                            !paragraph.BoxStyle.BreakBefore && !paragraph.BoxStyle.BreakAfter &&
                            !paragraph.BoxStyle.HasLayoutPaint &&
                            paragraph.BoxStyle.PaddingTop.Value == 0 &&
                            paragraph.BoxStyle.PaddingBottom.Value == 0 &&
                            paragraph.BoxStyle.MinHeight is null &&
                            paragraph.BoxStyle.Height is null) ||
                        blankNested;
                    // Border/padding and blank nested padding belong to the
                    // same indivisible footprint as the closing outside margin.
                    var emptyOuterHeight = box.Top + box.Bottom +
                        (blankNested ? blankNestedHeight : 0);
                    var requiredEmptyPaintHeight = node.Name == "hr" ||
                        (noOccupiedChildren && (style.HasLayoutPaint || blankNestedHeight > 0))
                        ? emptyOuterHeight : 0;
                    // min-height is genuine reserved page space, height a fixed one and max-height a cap
                    // TextLayout applies when the content is taller. Content-box adds the vertical
                    // decoration; border-box counts it inside. min-height wins over max-height and both
                    // constrain height (CSS 2.1 section 10.7).
                    var decoration = box.Top + box.Bottom;
                    double ContentHeight(CssLength length) =>
                        Math.Max(0, length.Value - (style.BorderBoxSizing ? decoration : 0));
                    var minimumContent = style.MinHeight is { } minimum ? ContentHeight(minimum) : 0;
                    double? maximumContent = style.MaxHeight is { } maximum ? ContentHeight(maximum) : null;
                    double? fixedContent = style.Height is { } fixedHeight
                        ? Math.Max(minimumContent, Math.Min(ContentHeight(fixedHeight), maximumContent ?? double.PositiveInfinity))
                        : null;
                    // aspect-ratio with an auto height is a preferred height from the used inline size;
                    // content taller than the ratio still grows the box, so it acts as a minimum height.
                    var aspectContent = style.Height is null && style.AspectRatioWidth > 0 && style.AspectRatioHeight > 0
                        ? (style.BorderBoxSizing
                            ? Math.Max(0, (box.Inner + decoration) * style.AspectRatioHeight / style.AspectRatioWidth - decoration)
                            : box.Inner * style.AspectRatioHeight / style.AspectRatioWidth)
                        : 0;
                    if (!double.IsFinite(aspectContent) || aspectContent > 14_400)
                        throw new FactsPdfException("FPDF1302", "Aspect-ratio height exceeds supported bounds.", node.SourceOffset);
                    if (aspectContent > 0)
                    {
                        aspectContent = Math.Max(aspectContent, minimumContent);
                        if (maximumContent is { } cap) aspectContent = Math.Min(aspectContent, cap);
                        minimumContent = aspectContent;
                    }
                    var minimumOuterHeight = style.MinHeight is not null || aspectContent > 0 ? minimumContent + decoration : 0;
                    if (!double.IsFinite(minimumOuterHeight) || minimumOuterHeight > 14_400)
                        throw new FactsPdfException("FPDF1302",
                            "Computed minimum panel height exceeds supported bounds.", node.SourceOffset);
                    double? fixedOuterHeight = fixedContent + decoration;
                    if (!double.IsFinite(fixedOuterHeight ?? 0) || fixedOuterHeight > 14_400)
                        throw new FactsPdfException("FPDF1302",
                            "Computed fixed panel height exceeds supported bounds.", node.SourceOffset);
                    // A height on body or html does not hold the content back: what overflows the box is printed
                    // on the pages that follow, and nothing comes after the box that its height could place. Without
                    // a border, a bottom padding or a clip the box is then one with that height as its minimum.
                    if (fixedOuterHeight is { } rootHeight && node.Name is "body" or "html" && !style.ClipsY && box.Bottom == 0
                        && style.BorderTop.EffectiveWidth == 0 && style.BorderLeft.EffectiveWidth == 0 && style.BorderRight.EffectiveWidth == 0)
                    {
                        minimumOuterHeight = Math.Max(minimumOuterHeight, rootHeight);
                        fixedOuterHeight = null;
                    }
                    double? maximumOuterHeight = fixedContent is null ? maximumContent + decoration : null;
                    if (maximumOuterHeight > 14_400) maximumOuterHeight = null;
                    // Empty blocks (including hr) have no content fragment
                    // over which their percentage outside margins can split.
                    // Preflight both margins and the full empty box together,
                    // including when they fit a fresh page but not the
                    // remaining space of the current page.
                    double? indivisibleClosingMargin = noOccupiedChildren &&
                        (style.MarginTop.IsPercent || style.MarginBottom.IsPercent)
                        ? marginBottom : null;
                    if (indivisibleClosingMargin.HasValue &&
                        marginTop + Math.Max(emptyOuterHeight,
                            Math.Max(minimumOuterHeight, fixedOuterHeight ?? 0)) + marginBottom
                            > usablePageHeight + 0.000001)
                        throw new FactsPdfException("FPDF1302",
                            "Empty report box and percentage outside margins cannot fit on a page.", node.SourceOffset);
                    var relative = style.RelativePosition ? ResolveRelative(style, containing, node.SourceOffset) : null;
                    BeginBlockExtras? extras = fixedOuterHeight.HasValue || indivisibleClosingMargin.HasValue
                        || maximumOuterHeight.HasValue || relative is not null
                        ? new(fixedOuterHeight, indivisibleClosingMargin, maximumOuterHeight, relative)
                        : null;
                    yield return new BeginBlock(box.Top, style, x,
                        box.OuterWidth, node.Style.Color, node.SourceOffset,
                        node.Name is "p" or "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6",
                        marginTop,
                        // A blank wrapper's padding and sized leaves occupy
                        // the current page too; reserve that measured height
                        // with the parent's opening and closing outside margins.
                        indivisibleClosingMargin.HasValue ? emptyOuterHeight : requiredEmptyPaintHeight,
                        minimumOuterHeight, box.Bottom + marginBottom,
                        DeferredBlankParagraphMargin: blankNested ? blankParagraphMargin : 0,
                        Visibility: node.Style.Visibility, BottomEdges: box.Bottom,
                        Extras: extras);
                    // A multi-column container lays its content out in columns (MultiColumnLayout);
                    // headings and lists keep their own margins and markers, which is not implemented. The reader
                    // makes a panel of a paragraph in columns.
                    if (style.Flex.IsMultiColumn && node.Name is "p" or "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
                        or "ul" or "ol" or "menu" or "li")
                        throw new FactsPdfException("FPDF1201",
                            "Multi-column layout is supported on report panels (div, section, ...), paragraphs and body, not on headings, lists or list items.",
                            node.SourceOffset);
                    IReadOnlyList<BlockChild> children = style.Flex.IsMultiColumn && node.Children.Count != 0
                        ? [new ColumnRows(node, box.Top + box.Bottom)]
                        : node.Children.Count != 0 && style.IsFlexContainer
                        ? [new FlexLine(node, box.Top + box.Bottom)]
                        : style.IsGridContainer ? [new GridRows(node, box.Top + box.Bottom)]
                        : style.HasItems ? node.Children : lists?.Children(node) ?? node.Children;
                    frames.Push(new(children, 0, x + style.BorderLeft.EffectiveWidth + box.PaddingLeft, box.Inner, box.Bottom, false,
                        markerRight,
                         MarginBottom: marginBottom, Block: node as ContainingBlock, IsDocumentBody: node.Name == "body" && frame.IsRoot,
                        ParagraphMarginBasis: node.Name is "p" or "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6"
                            ? containing : null,
                        Ellipsis: style.TextOverflowEllipsis && style.ClipsX,
                        // The used content height is the percentage basis of the children when it is definite.
                        DefiniteHeight: fixedContent, RightToLeft: node.Style.RightToLeft, BlockShare: TextDirection.BlockShare(node.Style),
                        Leaky: node.LeaksFloats));
                    break;
                }
                default:
                    throw new InvalidOperationException("Unexpected block layout child.");
            }
        }
    }

    // The used offset of a relatively positioned box (CSS 2.1 section 9.4.3): left wins over right and top
    // over bottom (left-to-right, horizontal-tb), auto on both sides is zero, and one side alone moves the
    // box by its opposite. Left and right percentages refer to the containing block's width.
    internal static RelativeShift ResolveRelative(BoxStyle style, double containingWidth, int sourceOffset)
    {
        if (style.InsetTop is { IsPercent: true } || style.InsetTop is null && style.InsetBottom is { IsPercent: true })
            throw new FactsPdfException("FPDF1201",
                "A percentage top or bottom on a relatively positioned box refers to its containing block's height, which is not supported; use a length.",
                sourceOffset);
        var dx = style.InsetLeft is { } left ? left.Resolve(containingWidth)
            : style.InsetRight is { } right ? -right.Resolve(containingWidth) : 0;
        var dy = style.InsetTop is { } top ? top.Value : style.InsetBottom is { } bottom ? -bottom.Value : 0;
        if (!double.IsFinite(dx) || !double.IsFinite(dy) || Math.Abs(dx) > 14_400 || Math.Abs(dy) > 14_400)
            throw new FactsPdfException("FPDF1302", "Resolved box offset exceeds supported bounds.", sourceOffset);
        return new(dx, dy, style.ZIndex < 0);
    }

    // An exact zero percent is zero at every containing width. Treat it like
    // 0pt for empty-slot preflight; nonzero percentages must keep their
    // deferred layout geometry and cannot be mistaken for an empty slot.
    private static bool HasNoParagraphOutsideMargin(TextStyle style) =>
        style.MarginBefore == 0 && style.MarginAfter == 0 &&
        style.PercentMarginBefore.GetValueOrDefault().Value == 0 &&
        style.PercentMarginAfter.GetValueOrDefault().Value == 0;

    // Resolve only when the actual containing width is known; never turn 10% into 10pt.
    // Keep/heading preflight uses the same conversion as ordinary paragraph placement.
    internal static Paragraph ResolveParagraphMargins(Paragraph paragraph, double containingWidth, PdfOptions options)
    {
        var style = paragraph.Style;
        if (style.PercentMarginBefore is null && style.PercentMarginAfter is null)
            return paragraph;
        var before = Checked(style.PercentMarginBefore?.Resolve(containingWidth) ?? style.MarginBefore,
            paragraph.SourceOffset);
        var after = Checked(style.PercentMarginAfter?.Resolve(containingWidth) ?? style.MarginAfter,
            paragraph.SourceOffset);
        var usableHeight = options.ContentHeight;
        if (before > usableHeight + 0.000001 || after > usableHeight + 0.000001)
            throw new FactsPdfException("FPDF1302",
                "Percentage paragraph outside margin cannot fit on a usable PDF page.",
                paragraph.SourceOffset);
        return paragraph with
        {
            Style = style with
            {
                MarginBefore = before, MarginAfter = after,
                PercentMarginBefore = null, PercentMarginAfter = null
            }
        };
    }

    // Iterative, bounded, and using the same containing widths as Steps.
    // Painted, breaking or text-bearing descendants are not blank. Sized
    // leaves with no children reserve their bounded fixed/minimum height.
    private static bool TryMeasureUnpaintedBlankContents(BlockNode node,
        double containingWidth, CancellationToken cancellation, out double mandatoryHeight,
        out double paragraphMargin)
    {
        mandatoryHeight = 0;
        paragraphMargin = 0;
        var largestBlankParagraphMargin = 0d;
        var pending = new Stack<(BlockChild Child, double Width)>();
        foreach (var child in node.Children)
            pending.Push((child, containingWidth));
        while (pending.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var (item, width) = pending.Pop();
            if (item is not BlockNode child)
                return false;
            var box = child.BoxStyle;
            if (box.Height is { IsPercent: true } || box.MinHeight is { IsPercent: true } || box.MaxHeight is not null
                || box.SizeKeywords.Any)
                return false;
            if (box.HasLayoutPaint || box.DisplayNone || box.BreakBefore || box.BreakAfter ||
                box.AvoidBreakInside ||
                ((box.MinHeight.HasValue || box.Height.HasValue) && child.Children.Count != 0) ||
                child.Style.BreakBefore || child.Style.BreakAfter)
                return false;
            if (child.Name is "p" or "pre" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
            {
                if (box.PaddingTop.Value != 0 || box.PaddingBottom.Value != 0 ||
                    child.Children.Count != 1 ||
                    child.Children[0] is not Paragraph content ||
                    content.Runs.Count != 0)
                    return false;
                // A blank, unpainted paragraph can still have a nonzero outside
                // margin. TextLayout defers the largest such margin, including
                // percentages based on this paragraph's containing content width.
                // Count it when deciding whether the blank parent's two outside
                // margins can fit on one physical page.
                var paragraph = content;
                var before = Checked(paragraph.Style.PercentMarginBefore?.Resolve(width) ??
                    paragraph.Style.MarginBefore, paragraph.SourceOffset);
                var after = Checked(paragraph.Style.PercentMarginAfter?.Resolve(width) ??
                    paragraph.Style.MarginAfter, paragraph.SourceOffset);
                largestBlankParagraphMargin = Math.Max(largestBlankParagraphMargin,
                    Math.Max(before, after));
            }
            else if (child.Name is "div" or "section" or "article" or "header" or "footer" or "main" or "nav" or "aside" or "hgroup" or "search" or "blockquote" or "figure" or "figcaption" or "address" or "dl" or "dt" or "dd")
            {
                var (_, _, available) = ResolveMargins(box, width, child.SourceOffset);
                var resolved = ResolveBox(box, available, child.SourceOffset, width);
                var decoration = resolved.Top + resolved.Bottom;
                var reserved = decoration;
                if (box.MinHeight is { } minimum)
                    reserved = Math.Max(reserved, minimum.Value +
                        (box.BorderBoxSizing ? 0 : decoration));
                if (box.Height is { } fixedHeight)
                    reserved = Math.Max(reserved, fixedHeight.Value +
                        (box.BorderBoxSizing ? 0 : decoration));
                // Empty nested report wrappers still reserve their own outside
                // margins. Omitting them can make an enclosing percentage-margin
                // panel appear to fit even though its indivisible empty footprint
                // exceeds the entire usable page.
                var outsideTop = Checked(box.MarginTop.Resolve(width), child.SourceOffset);
                var outsideBottom = Checked(box.MarginBottom.Resolve(width), child.SourceOffset);
                mandatoryHeight += reserved + outsideTop + outsideBottom;
                if (!double.IsFinite(mandatoryHeight) || mandatoryHeight > 14_400)
                    throw new FactsPdfException("FPDF1302",
                        "Nested blank report geometry exceeds supported bounds.", child.SourceOffset);
                foreach (var descendant in child.Children)
                    pending.Push((descendant, resolved.Inner));
            }
            else return false;
        }
        paragraphMargin = largestBlankParagraphMargin;
        mandatoryHeight += largestBlankParagraphMargin;
        if (!double.IsFinite(mandatoryHeight) || mandatoryHeight > 14_400)
            throw new FactsPdfException("FPDF1302",
                "Blank report content with paragraph spacing exceeds supported bounds.", node.SourceOffset);
        return true;
    }

    internal readonly record struct ResolvedBox(double PaddingLeft, double Top, double Bottom, double Inner, double OuterWidth);

    internal static (double Left, double Right, double Available) ResolveMargins(
        BoxStyle style, double containingWidth, int offset, (double Min, double Max)? content = null)
    {
        // A negative margin moves that edge of the box out of its containing block.
        var left = style.MarginLeftAuto ? 0 : CheckedMargin(style.MarginLeft.Resolve(containingWidth), offset);
        var right = style.MarginRightAuto ? 0 : CheckedMargin(style.MarginRight.Resolve(containingWidth), offset);
        // Margins wider than the containing block leave the box no width and overflow it, as in a browser.
        var available = Math.Max(0, containingWidth - left - right);
        if (!style.MarginLeftAuto && !style.MarginRightAuto)
            return (left, right, available);

        // Auto margins consume the *remaining outer-box* width, after the
        // explicit content width, padding and borders have been resolved.
        // With width:auto, the box already fills the available width, so an
        // auto side resolves to zero, preserving existing full-width behavior.
        var box = ResolveBox(style, available, offset, containingWidth, content);
        // A box wider than its block leaves nothing for an auto margin, which then computes to zero.
        var free = Math.Max(0, available - box.OuterWidth);
        if (style.MarginLeftAuto && style.MarginRightAuto)
        {
            left += free / 2;
            right += free / 2;
        }
        else if (style.MarginLeftAuto) left += free;
        else right += free;
        return (left, right, Math.Max(0, containingWidth - left - right));
    }

    // content: the box's content-box min-content and max-content widths, required when width, min-width or
    // max-width is min-content, max-content or fit-content (see NeedsContentSizes and ContentSizes).
    internal static ResolvedBox ResolveBox(BoxStyle style, double width, int offset,
        double? percentageBasis = null, (double Min, double Max)? content = null)
    {
        double Resolve(CssLength length) => Checked(length.Resolve(percentageBasis ?? width), offset);
        var left = Resolve(style.PaddingLeft);
        var right = Resolve(style.PaddingRight);
        var top = Resolve(style.PaddingTop);
        var bottom = Resolve(style.PaddingBottom);
        var bLeft = style.BorderLeft.EffectiveWidth;
        var bRight = style.BorderRight.EffectiveWidth;
        var bTop = style.BorderTop.EffectiveWidth;
        var bBottom = style.BorderBottom.EffectiveWidth;
        var edges = left + right + bLeft + bRight;
        var keywords = style.SizeKeywords;
        if (NeedsContentSizes(style) && content is null)
            throw new InvalidOperationException("A content-sized box needs its intrinsic widths.");
        // A sizing keyword names a content-box width whatever box-sizing says (CSS Box Sizing 3):
        // fit-content is max-content clamped to the available space, but never below min-content, and
        // stretch fills the containing block like auto.
        var sizes = content ?? default;
        double KeywordContent(SizeKeyword keyword) => keyword switch
        {
            SizeKeyword.MinContent => sizes.Min,
            SizeKeyword.MaxContent => sizes.Max,
            SizeKeyword.FitContent => Math.Max(sizes.Min, Math.Min(sizes.Max, width - edges)),
            _ => width - edges
        };
        // Explicit border-box width includes border and padding, unlike the
        // legacy content-box contract. Auto width still fills available space.
        var inner = keywords.Width != SizeKeyword.None ? KeywordContent(keywords.Width)
            : style.Width.HasValue
            ? Resolve(style.Width.Value) - (style.BorderBoxSizing ? edges : 0)
            : RatioWidth(style, edges) ?? width - edges;
        if (style.MinWidth.HasValue || style.MaxWidth.HasValue
            || keywords.MinWidth != SizeKeyword.None || keywords.MaxWidth != SizeKeyword.None)
        {
            // CSS min/max constrain the used content or border-box measure,
            // not just the explicitly declared width. This includes width:auto
            // and lets max-width create real free space for auto margins.
            var sizing = style.BorderBoxSizing ? edges : 0;
            var measure = inner + sizing;
            if (style.MaxWidth.HasValue)
                measure = Math.Min(measure, Resolve(style.MaxWidth.Value));
            else if (keywords.MaxWidth != SizeKeyword.None)
                measure = Math.Min(measure, KeywordContent(keywords.MaxWidth) + sizing);
            if (style.MinWidth.HasValue)
                measure = Math.Max(measure, Resolve(style.MinWidth.Value)); // min wins over max
            else if (keywords.MinWidth != SizeKeyword.None)
                measure = Math.Max(measure, KeywordContent(keywords.MinWidth) + sizing);
            inner = measure - sizing;
        }
        // A box wider than its containing block overflows it; a negative content width computes to zero.
        inner = Math.Max(0, inner);
        return new(left, top + bTop, bottom + bBottom, inner, inner + left + right + bLeft + bRight);
    }

    // aspect-ratio on a box with an automatic width and a height that is a length: the width comes from the
    // height, on the box that box-sizing names (CSS Sizing 4 section 5.1). Null when the ratio does not decide
    // the width.
    internal static double? RatioWidth(BoxStyle style, double horizontalEdges)
    {
        if (style.AspectRatioWidth <= 0 || style.AspectRatioHeight <= 0 || style.Width.HasValue
            || style.SizeKeywords.Width != SizeKeyword.None || style.Height is not { IsPercent: false } height)
            return null;
        var width = height.Value * style.AspectRatioWidth / style.AspectRatioHeight;
        return Math.Max(0, style.BorderBoxSizing ? width - horizontalEdges : width);
    }

    /// <summary>Whether width, min-width or max-width is min-content, max-content or fit-content.</summary>
    internal static bool NeedsContentSizes(BoxStyle style)
    {
        var keywords = style.SizeKeywords;
        return keywords.Width is SizeKeyword.MinContent or SizeKeyword.MaxContent or SizeKeyword.FitContent
            || keywords.MinWidth is SizeKeyword.MinContent or SizeKeyword.MaxContent or SizeKeyword.FitContent
            || keywords.MaxWidth is SizeKeyword.MinContent or SizeKeyword.MaxContent or SizeKeyword.FitContent;
    }

    /// <summary>
    /// A block box's content-box min-content and max-content widths, measured with the glyph widths the line
    /// wrapper uses (the flex and table intrinsic sizes). Fails when the content has no content size.
    /// </summary>
    internal static (double Min, double Max) ContentSizes(BlockNode node, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation,
        FlexLayout.Intrinsic.Cache? cache = null)
    {
        var (min, max) = FlexLayout.ContentSizes(node, options, resolved, cancellation, cache);
        if (double.IsNaN(max) || !double.IsFinite(min) || !double.IsFinite(max))
            throw new FactsPdfException("FPDF1202",
                "min-content, max-content and fit-content need content that can be sized from its content.", node.SourceOffset);
        return (min, max);
    }

    // The definite height of html's content box, which body's percentage heights refer to: html's height
    // resolved against the initial containing block (the page area), constrained by its min-height and
    // max-height. Null when html's height is auto (Chrome reference pack c11: h-pct-root, h-pct-body-only).
    // html is laid out as wide as the page area. A width that says the same (100%, or the page's own width on
    // a page without margins, as print style sheets write it) changes nothing; any other would narrow the
    // root box or overflow the page, which Chrome answers by scaling the page down.
    private static void CheckRootWidth(DocumentRoot root, PdfOptions options)
    {
        if (root.RootBox is not { Width: { } width } box) return;
        var used = width.Resolve(options.ContentWidth);
        // Half a CSS pixel: Chrome lays the page out in whole pixels.
        if (!double.IsFinite(used) || Math.Abs(used - options.ContentWidth) > 0.375)
            throw new FactsPdfException("FPDF1201",
                "A width on html other than the width of the page area is not supported.", Math.Max(root.FlexRootOffset, 0));
    }

    private static double? RootHeight(DocumentRoot root, PdfOptions options)
    {
        if (root.RootBox is not { Height: { } height } box) return null;
        var area = options.ContentHeight;
        var used = Math.Max(0, height.Resolve(area));
        if (box.MaxHeight is { } maximum) used = Math.Min(used, Math.Max(0, maximum.Resolve(area)));
        if (box.MinHeight is { } minimum) used = Math.Max(used, Math.Max(0, minimum.Resolve(area)));
        return double.IsFinite(used) && used <= 14_400 ? used : null;
    }

    // A percentage height of a definite containing block height, as points; a percentage of an indefinite
    // one is null (auto, 0 or none for height, min-height and max-height); a length stays as it is.
    private static CssLength? ResolveHeight(CssLength? length, double? basis, int offset)
    {
        if (length is not { IsPercent: true } percent) return length;
        if (basis is not { } definite) return null;
        var resolved = percent.Resolve(definite);
        if (!double.IsFinite(resolved) || resolved > 14_400)
            throw new FactsPdfException("FPDF1302", "Resolved box height exceeds supported bounds.", offset);
        return new CssLength(Math.Max(0, resolved));
    }

    private static double CheckedMargin(double value, int offset) => value < 0 ? -Checked(-value, offset) : Checked(value, offset);

    private static double Checked(double value, int offset)
    {
        if (!double.IsFinite(value) || value < 0 || value > 14_400)
            throw new FactsPdfException("FPDF1302", "Resolved box length exceeds supported bounds.", offset);
        return value;
    }
}
