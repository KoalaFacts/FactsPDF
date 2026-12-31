namespace FactsPDF;

// Floats. The reader gathers a run of floated sibling boxes into one anonymous row (FloatRole.Row)
// that nothing flows beside: what follows the run clears it, or the box that holds it contains it.
// The row is as tall as its floats, so only the floats' own placement is left to do here.
internal static partial class FlexLayout
{
    // Chrome lays out in 1/64 px units and rounds a width down to one, so twelve columns of
    // 8.33333333% (or six of 16.66666667%) fit their row; in exact arithmetic they can overshoot it.
    private const double FloatSlack = 0.75 / 64;

    private readonly record struct PlacedFloat(double Left, double Right, double Top, double Bottom, bool AtRight);

    // CSS 2 section 9.5.1: each float goes as high as the earlier floats allow and then as far to
    // its side as it can; one that does not fit beside the floats at its height moves down to where
    // it does. Only the top edge is tested, as in Chrome.
    private static List<MeasuredFlex> MeasureFloats(LayoutFlexLine line, List<Item> items, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved,
        LayoutBudget budget, CancellationToken cancellation)
    {
        var width = line.ContentWidth;
        var usableHeight = options.ContentHeight;
        var placed = new List<PlacedFloat>(items.Count);
        var units = new List<MeasuredFlex>();
        // A band is a set of floats that overlap vertically; the next band starts below all of them.
        // A band whose floats share one top is a row a page break may split, like a flex line.
        var band = new List<Item>();
        double bandTop = 0, bandBottom = 0;
        var level = true;
        void CloseBand()
        {
            if (band.Count == 0) return;
            var height = bandBottom - bandTop;
            foreach (var item in band) item.LineTop -= bandTop;
            if (level) units.Add(SplittableFloats(Assemble(band, height, options, budget, cancellation), band, line.X, width, options, resolved, budget, cancellation));
            else
            {
                if (height > usableHeight + Epsilon)
                    throw new FactsPdfException("FPDF1302",
                        "Floats that wrap beside a taller float are taller together than the usable page height.", band[0].SourceOffset);
                units.Add(Assemble(band, height, options, budget, cancellation, keepWhole: false));
            }
            band = [];
            level = true;
        }
        var floor = 0d; // a float is never above the top of an earlier one
        foreach (var item in items)
        {
            cancellation.ThrowIfCancellationRequested();
            SizeFloat(item, width, options, resolved, cancellation);
            var outer = item.Outer;
            var atRight = item.Box.Float == BoxFloat.Right;
            var y = floor;
            double x;
            while (true)
            {
                double leftEdge = 0, rightEdge = width, next = double.PositiveInfinity;
                foreach (var other in placed)
                {
                    if (other.Bottom <= y + Epsilon) continue;
                    if (other.AtRight) rightEdge = Math.Min(rightEdge, other.Left);
                    else leftEdge = Math.Max(leftEdge, other.Right);
                    next = Math.Min(next, other.Bottom);
                }
                if (outer <= rightEdge - leftEdge + FloatSlack || double.IsPositiveInfinity(next))
                {
                    x = atRight ? rightEdge - outer : leftEdge;
                    break;
                }
                y = next;
            }
            if (band.Count > 0 && y >= bandBottom - Epsilon && y > bandTop + Epsilon) CloseBand();
            if (band.Count == 0) bandTop = bandBottom = y;
            else if (y > bandTop + Epsilon) level = false;
            item.X = line.X + x;
            item.LineTop = y;
            item.CrossOffset = 0;
            item.Align = FlexAlign.FlexStart;
            item.LayoutWidth = item.Target;
            LayoutItem(item, options, resolved, usableHeight, stretchedHeight: null, cancellation);
            var bottom = y + Math.Max(0, item.OuterHeight);
            placed.Add(new(x, x + outer, y, bottom, atRight));
            band.Add(item);
            bandBottom = Math.Max(bandBottom, bottom);
            floor = y;
        }
        CloseBand();
        return units;
    }

    // The used content-box width of a float: its width, else shrink-to-fit (CSS 2 section 10.3.5),
    // within min-width and max-width. Its auto margins are zero, and the flex properties do not apply.
    private static void SizeFloat(Item item, double width, PdfOptions options,
        Dictionary<(FontRole Role, int Scalar), (PdfFont? Font, double Width)> resolved, CancellationToken cancellation)
    {
        var box = item.Box;
        var offset = item.SourceOffset;
        item.ContainerWidth = width;
        item.AutoLeft = item.AutoRight = false;
        if (item.Child is not BlockNode node)
            throw new FactsPdfException("FPDF1201", "float is supported on block boxes only.", offset);
        item.Edges = Checked(box.PaddingLeft.Resolve(width), offset) + Checked(box.PaddingRight.Resolve(width), offset)
            + box.BorderLeft.EffectiveWidth + box.BorderRight.EffectiveWidth;
        var sizing = box.BorderBoxSizing ? item.Edges : 0;
        double ContentOf(CssLength length) => Math.Max(0, Checked(length.Resolve(width), offset) - sizing);
        double target;
        if (box.Width is { } specified) target = ContentOf(specified);
        else if (BlockLayout.RatioWidth(box, item.Edges) is { } fromHeight) target = fromHeight;
        else
        {
            var (minContent, maxContent) = ContentSizes(node, options, resolved, cancellation);
            var available = width - item.Edges - item.MarginLeft - item.MarginRight;
            target = Math.Min(Math.Max(minContent, available), maxContent);
        }
        if (box.MaxWidth is { } max) target = Math.Min(target, ContentOf(max));
        if (box.MinWidth is { } min) target = Math.Max(target, ContentOf(min));
        item.Target = target;
        item.MainExtra = item.Edges + item.MarginLeft + item.MarginRight;
    }
}
