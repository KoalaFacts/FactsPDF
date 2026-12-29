namespace FactsPDF;

/// <summary>
/// The drop shadow an SVG filter describes. Two filters are read: a lone feDropShadow, and the chain that drawing
/// programs export for one shadow (the source's alpha, moved, blurred, given one colour and blended under the
/// source). Any other filter fails FPDF1103 when an element uses it.
/// </summary>
internal sealed class SvgDropShadow
{
    private static readonly string[] RegionSides = ["x", "y", "width", "height"];

    private FactsPdfException? error;
    private double dx, dy, deviation;
    private Rgb color;
    private double[] region = [-0.1, -0.1, 1.2, 1.2];
    private bool userSpace;

    /// <summary>Reads the filter element at <paramref name="t"/>, leaving it on the end tag.</summary>
    internal static SvgDropShadow Read(List<HtmlToken> tokens, ref int t, SvgDocument document, CssStylesheets sheets)
    {
        var start = tokens[t];
        var primitives = new List<HtmlToken>();
        var depth = start.SelfClosing ? 0 : 1;
        var nested = false;
        while (depth > 0)
        {
            document.Limits.Cancellation.ThrowIfCancellationRequested();
            if (++t >= tokens.Count) throw new FactsPdfException("FPDF1101", "Unclosed element 'filter'.", start.Offset);
            var token = tokens[t];
            if (token.Kind == HtmlTokenKind.End) depth--;
            else if (token.Kind == HtmlTokenKind.Start)
            {
                if (depth == 1) primitives.Add(token); else nested = true;
                if (!token.SelfClosing) depth++;
            }
        }
        var shadow = new SvgDropShadow();
        // A filter nothing refers to draws nothing, so its error waits for a reference.
        try
        {
            if (nested) throw Unsupported(start.Offset);
            shadow.Read(start, primitives, document, sheets);
        }
        catch (FactsPdfException error) when (error.Code == "FPDF1103") { shadow.error = error; }
        return shadow;
    }

    private void Read(HtmlToken filter, List<HtmlToken> primitives, SvgDocument document, CssStylesheets sheets)
    {
        var offset = filter.Offset;
        var srgb = false;
        foreach (var (name, value) in filter.Attributes!)
        {
            switch (name)
            {
                case "id" or "xmlns": break;
                case "filterunits":
                    userSpace = value.Trim() switch { "userSpaceOnUse" => true, "objectBoundingBox" => false, _ => throw Unsupported(offset) };
                    break;
                case "primitiveunits" when value.Trim() == "userSpaceOnUse": break;
                case "color-interpolation-filters": srgb = Srgb(value); break;
                case "x" or "y" or "width" or "height": break;
                default: throw Unsupported(offset);
            }
        }
        for (var i = 0; i < 4; i++)
        {
            if (!filter.Attributes!.TryGetValue(RegionSides[i], out var side))
            {
                if (userSpace) throw Unsupported(offset);
                continue;
            }
            var percent = side.Trim().EndsWith('%');
            if (percent && userSpace) throw Unsupported(offset);
            region[i] = percent ? SvgReader.Number(side.Trim()[..^1], offset, RegionSides[i]) / 100 : SvgReader.Number(side, offset, RegionSides[i]);
        }
        if (primitives.Count == 1) Single(primitives[0], srgb, document, sheets);
        else Chain(primitives, srgb, offset);
        if (deviation <= 0) throw Unsupported(offset);
    }

    private void Single(HtmlToken drop, bool srgb, SvgDocument document, CssStylesheets sheets)
    {
        var step = new Step(drop, "fedropshadow", srgb, "in", "result", "dx", "dy", "stddeviation", "flood-color", "flood-opacity");
        if (step["in"] is not (null or "SourceGraphic")) throw Unsupported(drop.Offset);
        (dx, dy) = (step.Number("dx", 2), step.Number("dy", 2));
        deviation = step.Deviation(2);
        var flood = step["flood-color"] is { } value ? document.Color(value, drop.Offset, sheets) : new Rgb(0, 0, 0);
        SetColor(flood.R, flood.G, flood.B, flood.A * step.Number("flood-opacity", 1), step.Srgb, drop.Offset);
    }

    // feFlood (clear), feColorMatrix (the source's alpha, hardened), feOffset, feGaussianBlur, perhaps feComposite
    // (cuts the shadow out under the source, which an opaque source hides), feColorMatrix (one colour), feBlend over
    // the clear flood and feBlend of the source over that.
    private void Chain(List<HtmlToken> primitives, bool srgb, int offset)
    {
        var at = 0;
        Step Next(string name, params string[] attributes) =>
            at < primitives.Count ? new(primitives[at++], name, srgb, attributes) : throw Unsupported(offset);
        void Require(bool condition) { if (!condition) throw Unsupported(offset); }

        var flood = Next("feflood", "flood-opacity", "result");
        Require(flood.Number("flood-opacity", 1) == 0 && flood["result"] is not null);
        var alpha = Next("fecolormatrix", "in", "type", "values", "result");
        var matrix = alpha.Matrix();
        Require(alpha["in"] == "SourceAlpha" && matrix[18] >= 1 && !matrix.Where((value, i) => i != 18 && value != 0).Any());
        var move = Next("feoffset", "dx", "dy");
        (dx, dy) = (move.Number("dx", 0), move.Number("dy", 0));
        deviation = Next("fegaussianblur", "stddeviation").Deviation(0);
        if (at < primitives.Count && primitives[at].Value == "fecomposite")
        {
            var cut = Next("fecomposite", "in2", "operator");
            Require(cut["operator"] == "out" && cut["in2"] is { } hard && hard == alpha["result"]);
        }
        var paint = Next("fecolormatrix", "type", "values");
        matrix = paint.Matrix();
        for (var i = 0; i < 20; i++) Require(i is 4 or 9 or 14 or 18 || matrix[i] == 0);
        SetColor(matrix[4], matrix[9], matrix[14], matrix[18], paint.Srgb, offset);
        var under = Next("feblend", "mode", "in2", "result");
        Require(under["mode"] is null or "normal" && under["in2"] == flood["result"] && under["result"] is not null);
        var over = Next("feblend", "mode", "in", "in2", "result");
        Require(over["mode"] is null or "normal" && over["in"] == "SourceGraphic" && over["in2"] == under["result"]);
        Require(at == primitives.Count);
    }

    private void SetColor(double r, double g, double b, double a, bool srgb, int offset)
    {
        (r, g, b, a) = (Math.Clamp(r, 0, 1), Math.Clamp(g, 0, 1), Math.Clamp(b, 0, 1), Math.Clamp(a, 0, 1));
        // The default colour space of a filter is linearRGB, which changes every channel but 0 and 1.
        if (!srgb && (r is > 0 and < 1 || g is > 0 and < 1 || b is > 0 and < 1))
            throw new FactsPdfException("FPDF1103", "An SVG shadow in this colour needs color-interpolation-filters=\"sRGB\".", offset);
        color = new(r, g, b, a);
    }

    /// <summary>The shadow under the shapes of an element with this filter, in the outer svg's user space.</summary>
    internal SvgShapeShadow? Under(SvgFilterUse use, SvgLimits limits)
    {
        if (error is not null) throw new FactsPdfException(error.Code, error.Message[(error.Code.Length + 2)..], use.Offset);
        if (use.Shapes.Count == 0) return null;
        if (use.Space is not { B: 0, C: 0, A: > 0 } || Math.Abs(use.Space.A - use.Space.D) > 1e-9 * use.Space.A
            || use.Shapes.Exists(shape => shape is not { Fill.A: >= 1, Stroke: null, SizedPath: null } || !ReferenceEquals(shape.Clips, use.Clips)))
            throw new FactsPdfException("FPDF1103", "An SVG shadow filter is supported on opaque fills without a stroke, clip or opacity, on an element that is not rotated, skewed or stretched.", use.Offset);
        var outline = new ShadowOutline(use.Shapes, limits, use.Offset);
        var (x, y, width, height) = (outline.X, outline.Y, outline.Width, outline.Height);
        var scale = use.Space.A;
        double[] area = userSpace
            ? [use.Space.E + region[0] * scale, use.Space.F + region[1] * scale, region[2] * scale, region[3] * scale]
            : [x + region[0] * width, y + region[1] * height, region[2] * width, region[3] * height];
        const double tolerance = 0.001;
        if (area[0] > x + tolerance || area[1] > y + tolerance || area[0] + area[2] < x + width - tolerance || area[1] + area[3] < y + height - tolerance)
            throw new FactsPdfException("FPDF1103", "An SVG filter region that cuts its shape is not supported.", use.Offset);
        if (PdfAlphaStates.AlphaByte(color) == 0 || width <= 0 || height <= 0) return null;
        return new(outline, dx * scale, dy * scale, 2 * deviation * scale, color, (area[0], area[1], area[2], area[3]));
    }

    private static bool Srgb(string value) => value.Trim().Equals("sRGB", StringComparison.OrdinalIgnoreCase);

    private static FactsPdfException Unsupported(int offset) =>
        new("FPDF1103", "SVG filters are supported only for one drop shadow: feDropShadow alone, or the chain drawing programs export for it.", offset);

    // One filter primitive with the only attributes it may have.
    private sealed class Step
    {
        private readonly HtmlToken token;

        internal Step(HtmlToken token, string name, bool srgb, params string[] attributes)
        {
            this.token = token;
            Srgb = srgb;
            if (token.Value != name) throw Unsupported(token.Offset);
            foreach (var (attribute, value) in token.Attributes!)
            {
                if (attribute == "color-interpolation-filters") Srgb = SvgDropShadow.Srgb(value);
                else if (!attributes.Contains(attribute)) throw Unsupported(token.Offset);
            }
        }

        internal bool Srgb { get; }

        internal string? this[string attribute] => token.Attributes!.TryGetValue(attribute, out var value) ? value.Trim() : null;

        internal double Number(string attribute, double initial) =>
            this[attribute] is { } value ? SvgReader.Number(value, token.Offset, attribute) : initial;

        internal double Deviation(double initial)
        {
            if (this["stddeviation"] is not { } value) return initial;
            var numbers = SvgReader.Numbers(value, token.Offset, "stdDeviation");
            return numbers.Count is 1 or 2 && numbers[0] == numbers[^1] ? numbers[0] : throw Unsupported(token.Offset);
        }

        internal List<double> Matrix()
        {
            if (this["type"] is not (null or "matrix") || this["values"] is not { } values) throw Unsupported(token.Offset);
            var numbers = SvgReader.Numbers(values, token.Offset, "values");
            return numbers.Count == 20 ? numbers : throw Unsupported(token.Offset);
        }
    }
}

/// <summary>An element's reference to a filter, with its user space, the clips around it and what it paints.</summary>
internal sealed record SvgFilterUse(string Id, SvgMatrix Space, SvgClipReference? Clips, int Offset)
{
    internal List<SvgShape> Shapes { get; } = [];
}

/// <summary>A blurred shadow painted before the shapes that cast it: their outline, the shadow's offset from it and
/// blur radius (twice the standard deviation) in the outer svg's user space, and the filter region that cuts it.</summary>
internal sealed record SvgShapeShadow(ShadowOutline Outline, double Dx, double Dy, double Blur, Rgb Color,
    (double X, double Y, double Width, double Height) Region)
{
    /// <summary>The blurred image that draws the shadow at a scale in points per user unit.</summary>
    internal ShadowBlurKey Key(double scale) => new(Outline.Width * scale, Outline.Height * scale, Blur * scale,
        new(Color.R, Color.G, Color.B), Outline: Outline);
}

/// <summary>What the filled shapes of one element cover together, as polygons in the outer svg's user space.</summary>
internal sealed class ShadowOutline
{
    private const int CurveSteps = 24;
    // Rows are measured this many times across their height; along a row the coverage is exact.
    private const int RowSlices = 4;
    private const int MaxCrossings = 2_000_000;
    // How often the fills of one shadow may go over its whole mask; four slices take four passes.
    private const int MaxPasses = 64;

    private readonly record struct Edge(double X1, double Y1, double X2, double Y2);
    private readonly List<(List<Edge> Edges, bool EvenOdd)> shapes = [];
    private readonly int offset;

    internal ShadowOutline(List<SvgShape> source, SvgLimits limits, int offset)
    {
        this.offset = offset;
        double left = double.PositiveInfinity, top = left, right = double.NegativeInfinity, bottom = right;
        foreach (var shape in source)
        {
            limits.Cancellation.ThrowIfCancellationRequested();
            var edges = new List<Edge>();
            (double X, double Y) start = default, at = default;
            var open = false;
            void To(double x, double y)
            {
                (left, top) = (Math.Min(left, Math.Min(at.X, x)), Math.Min(top, Math.Min(at.Y, y)));
                (right, bottom) = (Math.Max(right, Math.Max(at.X, x)), Math.Max(bottom, Math.Max(at.Y, y)));
                if (y != at.Y) edges.Add(new(at.X, at.Y, x, y));
                at = (x, y);
            }
            foreach (var segment in shape.Path)
            {
                var (x, y) = shape.Transform.Apply(segment.X, segment.Y);
                switch (segment.Kind)
                {
                    case SvgSegmentKind.Move:
                        // A fill closes the part before, and a move alone covers nothing.
                        if (open) To(start.X, start.Y);
                        break;
                    case SvgSegmentKind.Line:
                        To(x, y);
                        break;
                    case SvgSegmentKind.Cubic:
                        var from = at;
                        var (x1, y1) = shape.Transform.Apply(segment.X1, segment.Y1);
                        var (x2, y2) = shape.Transform.Apply(segment.X2, segment.Y2);
                        for (var i = 1; i < CurveSteps; i++)
                        {
                            var t = i / (double)CurveSteps;
                            var u = 1 - t;
                            To(u * u * u * from.X + 3 * u * u * t * x1 + 3 * u * t * t * x2 + t * t * t * x,
                                u * u * u * from.Y + 3 * u * u * t * y1 + 3 * u * t * t * y2 + t * t * t * y);
                        }
                        To(x, y);
                        break;
                    default:
                        To(start.X, start.Y);
                        break;
                }
                if (segment.Kind == SvgSegmentKind.Move) start = at = (x, y);
                open = segment.Kind != SvgSegmentKind.Move;
            }
            if (open) To(start.X, start.Y);
            shapes.Add((edges, shape.FillRule == SvgFillRule.EvenOdd));
        }
        (X, Y, Width, Height) = (left, top, right - left, bottom - top);
    }

    internal double X { get; }
    internal double Y { get; }
    internal double Width { get; }
    internal double Height { get; }

    /// <summary>The share of every sample the shapes cover, at a number of samples per user unit, with the outline's
    /// corner the given number of samples into the grid.</summary>
    internal float[] Coverage(int columns, int rows, double scale, double inset, CancellationToken cancellation)
    {
        var covered = new float[checked(columns * rows)];
        var crossings = new List<(int Slice, double X, int Direction)>();
        var row = new float[columns];
        // Bounds the work by the size of the mask, which is limited for the whole document.
        var budget = MaxPasses * (long)covered.Length;
        void Charge(long work)
        {
            if ((budget -= work) < 0) throw TooComplex();
        }
        foreach (var (edges, evenOdd) in shapes)
        {
            crossings.Clear();
            foreach (var edge in edges)
            {
                cancellation.ThrowIfCancellationRequested();
                double Slice(double y) => ((y - Y) * scale + inset) * RowSlices - 0.5;
                var (y1, y2) = (Slice(edge.Y1), Slice(edge.Y2));
                var first = Math.Max(0, (int)Math.Ceiling(Math.Min(y1, y2)));
                var last = Math.Min(rows * RowSlices - 1, (int)Math.Ceiling(Math.Max(y1, y2)) - 1);
                if (last < first) continue;
                Charge(last - first + 1);
                if (crossings.Count + last - first + 1 > MaxCrossings) throw TooComplex();
                for (var slice = first; slice <= last; slice++)
                    crossings.Add((slice, (edge.X1 + (edge.X2 - edge.X1) * (slice - y1) / (y2 - y1) - X) * scale + inset, y2 > y1 ? 1 : -1));
            }
            crossings.Sort(static (a, b) => a.Slice != b.Slice ? a.Slice.CompareTo(b.Slice) : a.X.CompareTo(b.X));
            for (var i = 0; i < crossings.Count;)
            {
                cancellation.ThrowIfCancellationRequested();
                var y = crossings[i].Slice / RowSlices;
                var (from, to) = (columns, 0);
                while (i < crossings.Count && crossings[i].Slice / RowSlices == y)
                {
                    var slice = crossings[i].Slice;
                    var winding = 0;
                    for (; i < crossings.Count && crossings[i].Slice == slice; i++)
                    {
                        winding += crossings[i].Direction;
                        if (evenOdd ? (winding & 1) == 0 : winding == 0) continue;
                        // An outline is closed, so a covered stretch always ends at a crossing of its own slice.
                        if (i + 1 == crossings.Count || crossings[i + 1].Slice != slice) continue;
                        var (start, end) = (Math.Clamp(crossings[i].X, 0, columns), Math.Clamp(crossings[i + 1].X, 0, columns));
                        if (end <= start) continue;
                        var (left, right) = ((int)start, (int)Math.Ceiling(end));
                        Charge(right - left);
                        for (var x = left; x < right; x++) row[x] += (float)(Math.Min(end, x + 1) - Math.Max(start, x));
                        (from, to) = (Math.Min(from, left), Math.Max(to, right));
                    }
                }
                if (to <= from) continue;
                Charge(to - from);
                // Shapes that overlap cover a sample as paints over each other do.
                for (var x = from; x < to; x++)
                {
                    ref var sample = ref covered[y * columns + x];
                    sample += (1 - sample) * Math.Min(1, row[x] / RowSlices);
                }
                Array.Clear(row, from, to - from);
            }
        }
        return covered;
    }

    private FactsPdfException TooComplex() => new("FPDF1401", "The outline of an SVG shadow is too complex.", offset);
}
