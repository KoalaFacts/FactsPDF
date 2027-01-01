namespace FactsPDF;

/// <summary>
/// A position:absolute or position:fixed box, taken out of the tree while it is read. It is laid out once its
/// containing block is placed (<see cref="FlexLayout.MeasureAbsolute"/>) and painted above the in-flow content.
/// </summary>
/// <param name="child">The box, with position:absolute still in its style.</param>
/// <param name="between">The blocks it stands in inside its containing block, outermost first: with no left and no
/// right its left edge is where the innermost one's content starts. Null when that place is not known.</param>
/// <param name="fixedToPage">position:fixed: placed on every page.</param>
/// <param name="autoTop">margin-top:auto, which layout otherwise reads as zero.</param>
/// <param name="autoBottom">margin-bottom:auto.</param>
/// <param name="stack">The stacking contexts around the box and then its own.</param>
/// <param name="ancestors">The source offsets of the elements around it.</param>
/// <param name="sourceOffset">Where its start tag stands.</param>
internal sealed class AbsoluteBox(BlockChild child, BoxStyle[]? between, bool fixedToPage, bool autoTop, bool autoBottom,
    StackPlace stack, int[] ancestors, int sourceOffset)
{
    internal readonly BlockChild Child = child;
    internal readonly BoxStyle[]? Between = between;
    internal readonly bool Fixed = fixedToPage;
    internal readonly bool AutoTop = autoTop, AutoBottom = autoBottom;
    internal readonly int SourceOffset = sourceOffset;
    internal readonly StackPlace Stack = stack;

    /// <summary>With no top and no bottom, where the flow would put its top margin edge, from the top of its containing
    /// block's padding box. Null when that place is not known.</summary>
    internal double? StaticTop { get; init; }

    /// <summary>Whether a box inside this one has a z-index that this one, without a z-index, does not contain.</summary>
    internal bool HoldsLevels { get; set; }

    /// <summary>The last place in Chrome's paint order of the elements painted in layers of their own inside this box,
    /// which are painted with it here.</summary>
    internal StackPlace? LastLayer { get; set; }

    internal bool IsInside(int elementOffset) => Array.IndexOf(ancestors, elementOffset) >= 0;
    /// <summary>Whether an element painted with a box around this one belongs above this one.</summary>
    internal bool LiesBelow(Dictionary<int, StackPlace> lastLayers)
    {
        foreach (var around in ancestors)
            if (lastLayers.TryGetValue(around, out var last) && last.CompareTo(Stack) > 0) return true;
        return false;
    }
    /// <summary>Its place among all such boxes of the document in Chrome's paint order.</summary>
    internal int Rank { get; set; }
}

/// <summary>
/// Where Chrome paints a positioned box (CSS 2 appendix E): the z-index and source offset of each stacking context
/// around it, outermost first, and then its own.
/// </summary>
internal readonly record struct StackPlace((int Z, int Offset)[] Contexts) : IComparable<StackPlace>
{
    public int CompareTo(StackPlace other)
    {
        var (mine, theirs) = (Contexts, other.Contexts);
        for (var i = 0; i < mine.Length && i < theirs.Length; i++)
            if (mine[i].CompareTo(theirs[i]) is not 0 and var order) return order;
        return mine.Length.CompareTo(theirs.Length);
    }
}

/// <summary>
/// A laid-out absolutely positioned box: its content, x from the left edge of its containing block's padding box and y
/// from Top, which is from that box's top edge as the border box (Left, BorderTop, Width, Height) is.
/// </summary>
internal readonly record struct PlacedAbsolute(MeasuredFlex Unit, double Top, PaintEffects Effects, double Left, double BorderTop, double Width, double Height);

/// <summary>
/// An absolutely positioned box whose containing block lies in a part of the page that is laid out on its own (a flex or
/// grid item, a float, another such box). It waits for that part to land on the page, where it is painted above the
/// in-flow content. X, Top, Width and Height are the containing block's padding box, ContentLeft (from its left edge)
/// and ContentWidth its content box, Clips the overflow clips around the box inside the part, innermost first.
/// </summary>
internal sealed record AbsoluteHold(AbsoluteBox Box, double X, double Top, double Width, double Height,
    double ContentLeft, double ContentWidth, ClipRegion[]? Clips = null);

/// <summary>The rectangle that elements Chrome paints in layers of their own cover (see AbsoluteBoxes.Layers).</summary>
internal readonly record struct LayerHold(List<(StackPlace Stack, int Offset)> Layers, double Left, double Top, double Right, double Bottom);

/// <summary>What a separately laid out part leaves to the page it lands on, in the part's coordinates.</summary>
internal sealed class Holds
{
    internal readonly List<AbsoluteHold> Boxes = [];
    internal readonly List<LayerHold> Layers = [];

    internal Holds Copy()
    {
        var copy = new Holds();
        copy.Add(this, 0, 0);
        return copy;
    }

    internal void Add(Holds part, double dx, double dy)
    {
        foreach (var hold in part.Boxes)
            Boxes.Add(hold with { X = hold.X + dx, Top = hold.Top + dy, Clips = Moved(hold.Clips, dx, dy) });
        foreach (var layer in part.Layers)
            Layers.Add(layer with { Left = layer.Left + dx, Right = layer.Right + dx, Top = layer.Top + dy, Bottom = layer.Bottom + dy });
    }

    /// <summary>Puts a clip around the boxes placed so far inside the element at the given offset.</summary>
    internal void Clip(ClipRegion clip, int sourceOffset)
    {
        for (var i = 0; i < Boxes.Count; i++)
            if (Boxes[i].Box.IsInside(sourceOffset)) Boxes[i] = Boxes[i] with { Clips = [.. Boxes[i].Clips ?? [], clip] };
    }

    private static ClipRegion[]? Moved(ClipRegion[]? clips, double dx, double dy) =>
        clips is null || dx == 0 && dy == 0 ? clips : Array.ConvertAll(clips, clip => clip with { X = clip.X + dx, Top = clip.Top + dy });
}

/// <summary>The absolutely positioned boxes of a document.</summary>
internal sealed class AbsoluteBoxes
{
    /// <summary>Every one of them, in document order.</summary>
    internal readonly List<AbsoluteBox> All = [];

    /// <summary>Those placed in the page area: of the first page, or of every page for a fixed box.</summary>
    internal readonly List<AbsoluteBox> OnPage = [];

    internal void Rank()
    {
        var sorted = new List<AbsoluteBox>(All);
        sorted.Sort(static (a, b) => a.Stack.CompareTo(b.Stack));
        for (var i = 0; i < sorted.Count; i++) sorted[i].Rank = i;
    }

    /// <summary>
    /// The other elements Chrome paints in layers of their own (relatively positioned, translucent or transformed
    /// ones, and flex or grid items with a z-index) that have no block of their own to record them
    /// (<see cref="ContainingBlock.Layers"/>), by the source offset of the block of the page's flow that holds them.
    /// An absolutely positioned box painted below one of them must not overlap it.
    /// </summary>
    internal Dictionary<int, List<(StackPlace Stack, int Offset)>>? Layers { get; set; }
}

internal static partial class FlexLayout
{
    /// <summary>
    /// Lays out an absolutely positioned box in a containing block of the given padding box size (CSS 2.1 sections
    /// 10.3.7 and 10.6.4, left to right). contentLeft and contentWidth are the containing block's content box.
    /// </summary>
    internal static PlacedAbsolute MeasureAbsolute(AbsoluteBox absolute, double width, double height,
        double contentLeft, double contentWidth, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, LayoutBudget budget, CancellationToken cancellation)
    {
        var offset = absolute.SourceOffset;
        var source = absolute.Child is TableNode node ? node.BoxStyle : ((BlockNode)absolute.Child).BoxStyle;
        double? Inset(CssLength? inset, double basis)
        {
            if (inset is not { } length) return null;
            var value = length.Resolve(basis);
            return double.IsFinite(value) && Math.Abs(value) <= 14_400 ? value
                : throw new FactsPdfException("FPDF1302", "Resolved box offset exceeds supported bounds.", offset);
        }
        double Signed(CssLength margin) => margin.Resolve(width) is var value && double.IsFinite(value) && Math.Abs(value) <= 14_400 ? value
            : throw new FactsPdfException("FPDF1302", "Resolved margin exceeds supported bounds.", offset);
        CssLength? Height(CssLength? value) => value is { IsPercent: true } percent ? new CssLength(Math.Max(0, percent.Resolve(height))) : value;
        double? left = Inset(source.InsetLeft, width), right = Inset(source.InsetRight, width),
            top = Inset(source.InsetTop, height), bottom = Inset(source.InsetBottom, height);
        if (top is null && bottom is null)
            top = (left is null && right is null ? absolute.StaticTop : null) ?? throw new FactsPdfException("FPDF1202",
                "An absolutely positioned box without top or bottom stays where the flow would put it, which is supported only for the first box in its containing block when left and right are not set either; set top or bottom.", offset);

        // Percentages refer to the padding box of the containing block, vertical margins and padding to its width.
        var style = source with
        {
            Offsets = source.Offsets with { Absolute = false, Fixed = false, Top = null, Right = null, Bottom = null, Left = null, ZIndex = null },
            Float = BoxFloat.None,
            // Its own opacity and transform belong to the region it is painted in.
            Effects = source.Effects.CreatesStackingContext
                ? source.Effects with { Opacity = 1, Transform = null, Translate = null, Rotate = null, Scale = null } : source.Effects,
            MarginTop = new CssLength(source.MarginTop.Resolve(width)), MarginBottom = new CssLength(source.MarginBottom.Resolve(width)),
            Height = Height(source.Height), MinHeight = Height(source.MinHeight), MaxHeight = Height(source.MaxHeight),
        };
        BlockChild child = absolute.Child is TableNode table ? table with { BoxStyle = style with { MarginLeft = default, MarginRight = default, MarginLeftAuto = false, MarginRightAuto = false } } : (BlockNode)absolute.Child with { BoxStyle = style };
        if (style.SizeKeywords.Any)
            throw new FactsPdfException("FPDF1201", "An absolutely positioned box sized by min-content, max-content, fit-content or stretch is not supported.", offset);
        if (style.MarginLeft.Resolve(width) < 0 && child is BlockNode || style.MarginRight.Resolve(width) < 0 && child is BlockNode
            || style.MarginTop.Value < 0 || style.MarginBottom.Value < 0)
            throw new FactsPdfException("FPDF1201", "A negative margin on an absolutely positioned box is not supported; use its offsets.", offset);
        var item = CreateItem(child, width, cancellation);
        item.ContainerWidth = width;
        item.AutoLeft = item.AutoRight = false;
        if (child is TableNode)
        {
            item.MarginLeft = style.MarginLeftAuto ? 0 : Signed(style.MarginLeft);
            item.MarginRight = style.MarginRightAuto ? 0 : Signed(style.MarginRight);
        }
        item.Edges = Checked(style.PaddingLeft.Resolve(width), offset) + Checked(style.PaddingRight.Resolve(width), offset)
            + style.BorderLeft.EffectiveWidth + style.BorderRight.EffectiveWidth;

        double start = 0;
        if (double.IsNaN(contentLeft) && left is null && right is null)
            throw new FactsPdfException("FPDF1202",
                "An absolutely positioned box without left or right in a box with percentage padding is not supported; set left or right.", offset);
        if (left is null && right is null)
        {
            if (absolute.Between is null)
                throw new FactsPdfException("FPDF1202",
                    "An absolutely positioned box without left or right stays where the flow would put it, which is supported only for a block box in block flow; set left or right.", offset);
            (start, var inner) = (contentLeft, contentWidth);
            foreach (var block in absolute.Between)
            {
                var (marginLeft, _, used) = BlockLayout.ResolveMargins(block, inner, offset, null);
                var box = BlockLayout.ResolveBox(block, used, offset, inner);
                start += marginLeft + block.BorderLeft.EffectiveWidth + box.PaddingLeft;
                inner = box.Inner;
            }
        }

        // The width: its own, what left and right leave, or shrink-to-fit.
        var sizing = style.BorderBoxSizing || child is TableNode { Collapsed: not null } ? item.Edges : 0;
        double ContentOf(CssLength length) => Math.Max(0, Checked(length.Resolve(width), offset) - sizing);
        var available = width - (left ?? start) - (right ?? 0) - item.MarginLeft - item.MarginRight - item.Edges;
        if (style.Width is { } specified) item.Target = ContentOf(specified);
        else if (child is BlockNode && BlockLayout.RatioWidth(style, item.Edges) is { } fromHeight) item.Target = fromHeight;
        else if (left is not null && right is not null && child is BlockNode) item.Target = Math.Max(0, available);
        else
        {
            var (min, max) = child is TableNode sized ? Intrinsic.TableContent(sized, options, resolved, cancellation)
                : ContentSizes((BlockNode)child, options, resolved, cancellation);
            item.Target = Math.Min(Math.Max(min, available), max);
        }
        if (style.MaxWidth is { } most) item.Target = Math.Min(item.Target, ContentOf(most));
        if (style.MinWidth is { } least) item.Target = Math.Max(item.Target, ContentOf(least));
        item.LayoutWidth = item.Target;
        var free = width - (left ?? 0) - (right ?? 0) - item.Outer;
        if (left is not null && right is not null)
        {
            // Auto margins share what is left; a box that is too wide keeps its left edge.
            if (style.MarginLeftAuto) item.MarginLeft = style.MarginRightAuto ? Math.Max(0, free / 2) : free;
        }
        else if (left is null && right is not null) start = free;
        var x = left ?? start;

        // The height: its own, what top and bottom leave, or that of the content.
        double? stretched = null;
        if (style.Height is null && top is not null && bottom is not null && child is BlockNode && style.AspectRatioWidth <= 0)
        {
            var edges = BorderAndPaddingHeight(style, width);
            double OuterOf(CssLength length) => length.Value + (style.BorderBoxSizing ? 0 : edges);
            var room = height - top.Value - bottom.Value - item.MarginTop - item.MarginBottom;
            if (style.MaxHeight is { } tallest) room = Math.Min(room, OuterOf(tallest));
            if (style.MinHeight is { } shortest) room = Math.Max(room, OuterOf(shortest));
            stretched = Math.Max(edges, room);
        }
        // A table is laid out without its horizontal margins, which can be negative and only move it.
        if (child is TableNode)
        {
            x += item.MarginLeft;
            item.MarginLeft = item.MarginRight = 0;
        }
        LayoutItem(item, options, resolved, options.ContentHeight, stretched, cancellation, definiteHeight: stretched is not null);
        var spare = height - (top ?? 0) - (bottom ?? 0) - item.OuterHeight;
        var y = top ?? spare;
        if (top is not null && bottom is not null && absolute.AutoTop && stretched is null)
            y += absolute.AutoBottom ? Math.Max(0, spare / 2) : spare;
        if (!double.IsFinite(x) || !double.IsFinite(y) || Math.Abs(x) > 14_400 || Math.Abs(y) > 14_400)
            throw new FactsPdfException("FPDF1302", "Resolved box offset exceeds supported bounds.", offset);
        item.X = x;
        return new(Assemble([item], item.OuterHeight, options, budget, cancellation), y, source.Effects, x + item.MarginLeft, y + item.MarginTop,
            item.Target + item.Edges, item.OuterHeight - item.MarginTop - item.MarginBottom);
    }
}
