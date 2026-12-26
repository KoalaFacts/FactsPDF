using System.Text;

namespace FactsPDF;

/// <summary>A colour stop: its position is a length, a percentage of the gradient line, or null (spaced evenly).</summary>
internal readonly record struct GradientStop(Rgb Color, CssLength? Position);

/// <summary>
/// A computed linear-gradient(): towards an angle in degrees (0 is up, 90 is right), or towards the side or
/// corner given by SideX (-1 left, 1 right) and SideY (-1 top, 1 bottom). Repeat says whether the image
/// repeats into the border area outside its padding box.
/// </summary>
internal sealed record LinearGradient(double Angle, int SideX, int SideY, GradientStop[] Stops, bool Repeat = true)
{
    /// <summary>Whether every horizontal line of the box looks the same, whatever the box's height.</summary>
    internal bool IsHorizontal => SideY == 0 && (SideX != 0 || Math.Abs(Math.Abs(Math.IEEERemainder(Angle, 360)) - 90) < 1e-9);

    /// <summary>
    /// The gradient line in a box with its origin at the lower left (CSS Images 3, section 3.1): it runs
    /// through the centre, and its ends are where a perpendicular line meets the corners.
    /// </summary>
    internal (double X0, double Y0, double X1, double Y1) Line(double width, double height)
    {
        double x, y;
        if (SideX != 0 && SideY != 0)
        {
            // Towards a corner, the line of the middle colour goes through the two neighbouring corners.
            var length = Math.Sqrt(width * width + height * height);
            (x, y) = (SideX * height / length, -SideY * width / length);
        }
        else if (SideX != 0 || SideY != 0) (x, y) = (SideX, -SideY);
        else
        {
            var turn = Math.IEEERemainder(Angle, 360);
            (x, y) = turn == 0 ? (0, 1) : Math.Abs(turn) == 180 ? (0, -1) : Math.Abs(turn) == 90 ? (Math.Sign(turn), 0)
                : (Math.Sin(turn * Math.PI / 180), Math.Cos(turn * Math.PI / 180));
        }
        var half = (Math.Abs(width * x) + Math.Abs(height * y)) / 2;
        return (width / 2 - x * half, height / 2 - y * half, width / 2 + x * half, height / 2 + y * half);
    }
}

/// <summary>
/// The PDF paint of a linear gradient in one box: an axial shading of its colours and, where its opacity varies,
/// a second shading of the opacity as grey levels, which a soft mask applies.
/// </summary>
/// <remarks>
/// CSS interpolates premultiplied colours, as Chrome prints them. The opacity is linear between two stops, but the
/// colour is not where both opacities differ and neither is zero; such a part is divided into
/// <see cref="MixedParts"/> linear ones. A fade from or to a fully transparent stop keeps the other stop's colour.
/// </remarks>
internal sealed class LinearGradientPaint
{
    private const string Number = "0.######";
    private const int MixedParts = 16;
    private const double Tolerance = 1e-9;
    private readonly record struct Point(double At, Rgb Color);
    private readonly record struct Part(double From, double To, (double R, double G, double B) First, (double R, double G, double B) Last);

    /// <summary>The colour shading dictionary, in the coordinates of <see cref="LinearGradient.Line"/>.</summary>
    internal string Colors { get; }
    /// <summary>The shading dictionary of the opacity, or null when it is the same everywhere.</summary>
    internal string? Opacity { get; }
    /// <summary>A colour with the opacity of the whole gradient when <see cref="Opacity"/> is null.</summary>
    internal Rgb Uniform { get; }
    internal bool IsInvisible { get; }

    internal LinearGradientPaint(LinearGradient gradient, double width, double height)
    {
        var (x0, y0, x1, y1) = gradient.Line(width, height);
        var points = Points(gradient.Stops, Math.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0)));
        // The shading runs from the first stop to the last, which may lie outside the gradient line.
        double from = points[0].At, span = points[^1].At - from;
        var axis = (X0: x0 + (x1 - x0) * from, Y0: y0 + (y1 - y0) * from,
            X1: x0 + (x1 - x0) * (from + span), Y1: y0 + (y1 - y0) * (from + span));
        Uniform = points[0].Color;
        IsInvisible = points.TrueForAll(p => p.Color.IsInvisible);
        var varies = points.Exists(p => p.Color.A != Uniform.A);
        var colors = new List<Part>();
        var opacity = new List<Part>();
        for (var i = 1; i < points.Count; i++)
        {
            Point a = points[i - 1], b = points[i];
            // Two stops at one position are a hard edge between the parts beside them.
            if (b.At - a.At < Tolerance) continue;
            double start = (a.At - from) / span, end = (b.At - from) / span;
            Mix(colors, start, end, a.Color, b.Color);
            if (varies) opacity.Add(new(start, end, (a.Color.A, 0, 0), (b.Color.A, 0, 0)));
        }
        Colors = Shading(axis, "DeviceRGB", colors);
        if (varies) Opacity = Shading(axis, "DeviceGray", opacity);
    }

    // The used positions (CSS Images 3, section 3.4.3) as fractions of the gradient line, never decreasing, with
    // the first and last colours continued to the ends of the line.
    private static List<Point> Points(GradientStop[] stops, double length)
    {
        var at = new double[stops.Length];
        var furthest = double.NegativeInfinity;
        for (var i = 0; i < stops.Length; i++)
        {
            at[i] = stops[i].Position is { } position ? length > 0 ? position.Resolve(length) / length : 0
                : i == 0 ? 0 : i == stops.Length - 1 ? 1 : double.NaN;
            if (double.IsNaN(at[i])) continue;
            at[i] = furthest = Math.Max(furthest, at[i]);
        }
        for (var i = 1; i < stops.Length; i++)
        {
            if (!double.IsNaN(at[i])) continue;
            var next = i;
            while (double.IsNaN(at[next])) next++;
            var step = (at[next] - at[i - 1]) / (next - i + 1);
            for (; i < next; i++) at[i] = at[i - 1] + step;
        }
        var points = new List<Point>(stops.Length + 2);
        if (at[0] > 0) points.Add(new(0, stops[0].Color));
        for (var i = 0; i < stops.Length; i++) points.Add(new(at[i], stops[i].Color));
        if (at[^1] < 1) points.Add(new(1, stops[^1].Color));
        return points;
    }

    private static void Mix(List<Part> parts, double start, double end, Rgb a, Rgb b)
    {
        if (a.IsInvisible || b.IsInvisible)
        {
            var seen = a.IsInvisible ? b : a;
            parts.Add(new(start, end, (seen.R, seen.G, seen.B), (seen.R, seen.G, seen.B)));
            return;
        }
        (double, double, double) At(double t)
        {
            var alpha = a.A + (b.A - a.A) * t;
            double Channel(double first, double last) => (first * a.A + (last * b.A - first * a.A) * t) / alpha;
            return (Channel(a.R, b.R), Channel(a.G, b.G), Channel(a.B, b.B));
        }
        var count = a.A == b.A ? 1 : MixedParts;
        for (var i = 0; i < count; i++)
            parts.Add(new(start + (end - start) * i / count, start + (end - start) * (i + 1) / count,
                At((double)i / count), At((double)(i + 1) / count)));
    }

    private static string Shading((double X0, double Y0, double X1, double Y1) axis, string space, List<Part> parts)
    {
        var output = new StringBuilder("<< /ShadingType 2 /ColorSpace /").Append(space).Append(" /Coords [")
            .AppendInvariant(axis.X0, Number).Append(' ').AppendInvariant(axis.Y0, Number).Append(' ')
            .AppendInvariant(axis.X1, Number).Append(' ').AppendInvariant(axis.Y1, Number)
            .Append("] /Extend [true true] /Function ");
        var rgb = space == "DeviceRGB";
        if (parts.Count == 1) return Function(output, parts[0], rgb).Append(" >>").ToString();
        output.Append("<< /FunctionType 3 /Domain [0 1] /Functions [");
        for (var i = 0; i < parts.Count; i++) Function(i > 0 ? output.Append(' ') : output, parts[i], rgb);
        output.Append("] /Bounds [");
        for (var i = 1; i < parts.Count; i++) (i > 1 ? output.Append(' ') : output).AppendInvariant(parts[i].From, Number);
        output.Append("] /Encode [");
        for (var i = 0; i < parts.Count; i++) output.Append(i > 0 ? " 0 1" : "0 1");
        return output.Append("] >> >>").ToString();
    }

    private static StringBuilder Function(StringBuilder output, Part part, bool rgb)
    {
        void Color((double R, double G, double B) c)
        {
            output.AppendInvariant(c.R, Number);
            if (rgb) output.Append(' ').AppendInvariant(c.G, Number).Append(' ').AppendInvariant(c.B, Number);
        }
        output.Append("<< /FunctionType 2 /Domain [0 1] /N 1 /C0 [");
        Color(part.First);
        output.Append("] /C1 [");
        Color(part.Last);
        return output.Append("] >>");
    }
}
