using System.Text;

namespace FactsPDF;

/// <summary>
/// The background and border of a box with border-radius, as Chrome prints them: the background fills the
/// rounded clip edge, and the border lies between the rounded border edge and the rounded padding edge.
/// </summary>
/// <remarks>
/// <para>
/// The radii are fitted to the border box, and every inner edge has the radii of the border edge less its
/// distance from it on each axis, so unequal border widths give elliptical inner corners; a radius longer
/// than the inner side is not scaled, and its curve ends on the opposite side. Sides of one
/// style and colour paint as whole rings (<see cref="BorderBands.OneRing"/>). Otherwise each side paints
/// the part of the ring inside its own polygon: from the outer corner through the inner corner to the
/// chord of the inner corner's curve (Blink's <c>ClipBorderSidePolygon</c>), which is a square end where
/// the adjacent side has no width.
/// </para>
/// <para>
/// Dashed and dotted sides stroke the closed path midway through the border, clockwise from the end of the
/// top-left corner, with a gap fitted to the whole path. A dotted side wider than 3px has round dots one
/// width apart; a narrower one has square dots. Chrome shortens the period of round dots by 0.01px.
/// </para>
/// </remarks>
internal static class PdfRoundedBox
{
    private const string Number = "0.###";
    // A dash repeats hundreds of times around a box, so its rounding error adds up.
    private const string DashNumber = "0.#####";
    private const double PointsPerPixel = 0.75;
    private const double Tolerance = 1e-9;

    // Chrome strokes a dashed path 1.1 times as wide on each side of the path as its widest side, and clips it.
    private const double StrokeOversize = 2.2;

    private readonly record struct Insets(double Top, double Right, double Bottom, double Left);
    private readonly record struct Point(double X, double Y);
    // A rounded rectangle in PDF coordinates: Lower is its bottom edge.
    private readonly record struct Shape(double Left, double Lower, double Width, double Height, CornerRadii Radii)
    {
        internal bool IsEmpty => Width <= 0 || Height <= 0 || Radii.Consume(Width, Height);
        internal double Right => Left + Width;
        internal double Upper => Lower + Height;

        internal Shape Inside(Insets by)
        {
            var width = Width - by.Left - by.Right;
            var height = Height - by.Top - by.Bottom;
            return new(Left + by.Left, Lower + by.Bottom, width, height,
                Radii.Inset(by.Left, by.Top, by.Right, by.Bottom));
        }
    }

    internal static FactsPdfException PercentAcrossPages(int offset) => new("FPDF1302",
        "A percentage border-radius on a box that spans pages is not supported; use a length, or keep the box on one page (break-inside:avoid).", offset);

    /// <summary>The used radii of a box's border edge; a continued fragment is square at the edges it does not own.</summary>
    internal static CornerRadii Radii(PaintedBox box)
    {
        if (box.Style.Corners is not { } corners) return default;
        if (corners.HasPercent && !(box.IsFirstFragment && box.IsLastFragment)) throw PercentAcrossPages(box.SourceOffset);
        return corners.Resolve(box.Width, box.Height)
            .Keep(!box.OmitLeftEdge, box.IsFirstFragment, !box.OmitRightEdge, box.IsLastFragment).Fit(box.Width, box.Height);
    }

    private static Shape Outer(PaintedBox box, double pageHeight) =>
        new(box.X, pageHeight - box.Top - box.Height, box.Width, box.Height, Radii(box));

    // clip: the distances from the border edge to the edge the background is clipped to.
    internal static void Background(StringBuilder output, PaintedBox box, (double Left, double Top, double Right, double Bottom) clip,
        double pageHeight, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        if (box.Width <= 0 || box.Height <= 0 || box.Style.BackgroundColor is not Rgb { IsInvisible: false } background) return;
        var edge = Outer(box, pageHeight).Inside(new(clip.Top, clip.Right, clip.Bottom, clip.Left));
        if (edge.IsEmpty) return;
        Ink(alpha.BeginPaint(output, background), background, "rg");
        Path(output, edge);
        output.Append("f Q\n");
        Check(output, maxOutputBytes, "PDF rounded background exceeds MaxOutputBytes.", box);
    }

    /// <summary>Appends the path <see cref="Background"/> fills.</summary>
    internal static void BackgroundPath(StringBuilder output, PaintedBox box, (double Left, double Top, double Right, double Bottom) clip, double pageHeight) =>
        Path(output, Outer(box, pageHeight).Inside(new(clip.Top, clip.Right, clip.Bottom, clip.Left)));

    internal static void Border(StringBuilder output, PaintedBox box, double pageHeight, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        if (box.Width <= 0 || box.Height <= 0) return;
        var style = box.Style;
        var outer = Outer(box, pageHeight);
        var thickness = BorderBands.Thicknesses(box.Width, box.Height, style, box.IsFirstFragment, box.IsLastFragment,
            box.OmitLeftEdge, box.OmitRightEdge);
        var widths = new Insets(thickness.Top, thickness.Right, thickness.Bottom, thickness.Left);
        if (BorderBands.OneRing(style, thickness))
        {
            var (edge, width) = widths.Top > 0 ? (style.BorderTop, widths.Top) : widths.Right > 0 ? (style.BorderRight, widths.Right)
                : widths.Bottom > 0 ? (style.BorderBottom, widths.Bottom) : (style.BorderLeft, widths.Left);
            Paint(output, box, outer, widths, edge, width, topOrLeft: true, polygon: null, maxOutputBytes, ref alpha);
            return;
        }
        var inner = outer.Inside(widths);
        Side(output, box, outer, inner, widths, style.BorderTop, widths.Top, PhysicalSide.Top, maxOutputBytes, ref alpha);
        Side(output, box, outer, inner, widths, style.BorderBottom, widths.Bottom, PhysicalSide.Bottom, maxOutputBytes, ref alpha);
        Side(output, box, outer, inner, widths, style.BorderLeft, widths.Left, PhysicalSide.Left, maxOutputBytes, ref alpha);
        Side(output, box, outer, inner, widths, style.BorderRight, widths.Right, PhysicalSide.Right, maxOutputBytes, ref alpha);
    }

    private enum PhysicalSide { Top, Right, Bottom, Left }

    private static void Side(StringBuilder output, PaintedBox box, Shape outer, Shape inner, Insets widths,
        BorderEdge edge, double width, PhysicalSide side, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        if (width <= 0 || edge.Transparent) return;
        Paint(output, box, outer, widths, edge, width, side is PhysicalSide.Top or PhysicalSide.Left,
            SidePolygon(outer, inner, side), maxOutputBytes, ref alpha);
    }

    // Paints the border in one edge's style: all of it, or the part inside a side's polygon.
    private static void Paint(StringBuilder output, PaintedBox box, Shape outer, Insets widths, BorderEdge edge, double width,
        bool topOrLeft, Point[]? polygon, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        var color = BorderBands.BaseInk(edge, box.TextColor);
        if (color.IsInvisible) return;
        if (edge.Pattern is BorderPattern.Dashed or BorderPattern.Dotted)
        {
            Ink(alpha.BeginPaint(output, color), color, "RG");
            Ring(output, outer, default, widths);
            output.Append("W* n ");
            if (polygon is not null) Clip(output, polygon);
            Dashes(output, outer, widths, edge.Pattern, width, box.SourceOffset);
            output.Append("S Q\n");
            Check(output, maxOutputBytes, "PDF rounded border exceeds MaxOutputBytes.", box);
            return;
        }
        var (outerEnd, innerStart) = BorderBands.Split(edge.Pattern, width, own: true);
        var (outerInk, innerInk) = BorderBands.Inks(edge.Pattern, topOrLeft, color);
        var oneBand = outerEnd >= width && innerStart >= width;
        // Every side splits at the same fraction of its width as the painted one, so the bands join up.
        (double, double) Bands(double other) => oneBand ? (other, other) : BorderBands.Split(edge.Pattern, other, own: false);
        var (topEnd, topStart) = Bands(widths.Top);
        var (rightEnd, rightStart) = Bands(widths.Right);
        var (bottomEnd, bottomStart) = Bands(widths.Bottom);
        var (leftEnd, leftStart) = Bands(widths.Left);
        if (outerEnd > 0)
            Band(output, box, outer, default, new(topEnd, rightEnd, bottomEnd, leftEnd), outerInk, polygon, maxOutputBytes, ref alpha);
        if (width - innerStart > 0)
            Band(output, box, outer, new(topStart, rightStart, bottomStart, leftStart), widths, innerInk, polygon, maxOutputBytes, ref alpha);
    }

    private static void Band(StringBuilder output, PaintedBox box, Shape outer, Insets from, Insets to, Rgb ink, Point[]? polygon,
        int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        if (ink.IsInvisible) return;
        Ink(alpha.BeginPaint(output, ink), ink, "rg");
        if (polygon is not null) Clip(output, polygon);
        output.Append(Ring(output, outer, from, to) ? "f* Q\n" : "f Q\n");
        Check(output, maxOutputBytes, "PDF rounded border exceeds MaxOutputBytes.", box);
    }

    // The even-odd path between two edges of the border; false when nothing is left inside the inner one.
    private static bool Ring(StringBuilder output, Shape outer, Insets from, Insets to)
    {
        Path(output, from == default ? outer : outer.Inside(from));
        var inner = outer.Inside(to);
        if (inner.IsEmpty) return false;
        Path(output, inner);
        return true;
    }

    // The region a side paints in: between its mitre lines, which run from the outer corners through the
    // inner ones, down to the chords of the inner corner curves (or to where the two lines meet).
    private static Point[] SidePolygon(Shape outer, Shape inner, PhysicalSide side)
    {
        var radii = inner.Radii;
        Point topLeft = Mitre(new(outer.Left, outer.Upper), new(inner.Left, inner.Upper), radii.TopLeftX, -radii.TopLeftY),
            topRight = Mitre(new(outer.Right, outer.Upper), new(inner.Right, inner.Upper), -radii.TopRightX, -radii.TopRightY),
            bottomRight = Mitre(new(outer.Right, outer.Lower), new(inner.Right, inner.Lower), -radii.BottomRightX, radii.BottomRightY),
            bottomLeft = Mitre(new(outer.Left, outer.Lower), new(inner.Left, inner.Lower), radii.BottomLeftX, radii.BottomLeftY);
        var (start, first, second, end, crossed) = side switch
        {
            PhysicalSide.Top => (new Point(outer.Left, outer.Upper), topLeft, topRight, new Point(outer.Right, outer.Upper), topLeft.X > topRight.X),
            PhysicalSide.Bottom => (new Point(outer.Left, outer.Lower), bottomLeft, bottomRight, new Point(outer.Right, outer.Lower), bottomLeft.X > bottomRight.X),
            PhysicalSide.Left => (new Point(outer.Left, outer.Upper), topLeft, bottomLeft, new Point(outer.Left, outer.Lower), topLeft.Y < bottomLeft.Y),
            _ => (new Point(outer.Right, outer.Upper), topRight, bottomRight, new Point(outer.Right, outer.Lower), topRight.Y < bottomRight.Y)
        };
        return crossed && Intersection(start, first, end, second) is { } apex ? [start, apex, end] : [start, first, second, end];
    }

    private static Point Mitre(Point outer, Point inner, double radiusX, double radiusY) =>
        radiusX == 0 || radiusY == 0 || outer == inner ? inner
            : Intersection(outer, inner, new(inner.X + radiusX, inner.Y), new(inner.X, inner.Y + radiusY)) ?? inner;

    // Where the line through a and b meets the line through c and d; null when they are parallel.
    private static Point? Intersection(Point a, Point b, Point c, Point d)
    {
        double abX = b.X - a.X, abY = b.Y - a.Y, cdX = d.X - c.X, cdY = d.Y - c.Y;
        var cross = abX * cdY - abY * cdX;
        if (Math.Abs(cross) < Tolerance) return null;
        var along = ((c.X - a.X) * cdY - (c.Y - a.Y) * cdX) / cross;
        return new(a.X + along * abX, a.Y + along * abY);
    }

    private static void Clip(StringBuilder output, Point[] polygon)
    {
        for (var i = 0; i < polygon.Length; i++)
            output.AppendInvariant(polygon[i].X, Number).Append(' ').AppendInvariant(polygon[i].Y, Number).Append(i == 0 ? " m " : " l ");
        output.Append("h W n ");
    }

    // The path midway through the border and its dash pattern. Chrome insets the path by half of each
    // side's width in whole pixels.
    private static void Dashes(StringBuilder output, Shape outer, Insets widths, BorderPattern pattern, double width, int offset)
    {
        static double Middle(double side) => Math.Floor(side / PointsPerPixel / 2 + Tolerance) * PointsPerPixel;
        var middle = outer.Inside(new(Middle(widths.Top), Middle(widths.Right), Middle(widths.Bottom), Middle(widths.Left)));
        if (middle.IsEmpty) middle = outer;
        if (middle.Radii.Exceed(middle.Width, middle.Height))
            throw new FactsPdfException("FPDF1302",
                "A dashed or dotted border whose corner radius is longer than the inside of the box is not supported.", offset);
        var pixels = width / PointsPerPixel;
        var round = pattern == BorderPattern.Dotted && pixels > 3 + Tolerance;
        var (dash, gap) = pattern == BorderPattern.Dotted ? (width, width) : pixels >= 3 - Tolerance ? (2 * width, width) : (3 * width, 2 * width);
        var measured = Length(middle, PointsPerPixel / 2);
        var length = Math.Floor(measured / PointsPerPixel) * PointsPerPixel;
        // The number of dashes around the closed path whose gap is closest to the nominal one; Chrome does not
        // fit the square dots of a narrow dotted side.
        var fewer = Math.Floor(length / (dash + gap));
        if (fewer >= 1 && (pattern == BorderPattern.Dashed || round))
        {
            var fewerGap = (length - fewer * dash) / fewer;
            var moreGap = (length - (fewer + 1) * dash) / (fewer + 1);
            gap = moreGap > 0 && Math.Abs(moreGap - gap) < Math.Abs(fewerGap - gap) ? moreGap : fewerGap;
        }
        var stroke = round ? width : StrokeOversize * Math.Max(Math.Max(widths.Top, widths.Bottom), Math.Max(widths.Left, widths.Right));
        // A PDF viewer dashes along the curves themselves, which are longer than Skia's chords.
        var stretch = measured > 0 ? Length(middle, PointsPerPixel / 1000) / measured : 1;
        output.AppendInvariant(stroke, Number).Append(round ? " w 1 J [0.001 " : " w [");
        if (!round) output.AppendInvariant(dash * stretch, DashNumber).Append(' ');
        output.AppendInvariant(round ? (dash + gap - 0.01 * PointsPerPixel) * stretch - 0.001 : gap * stretch, DashNumber).Append("] 0 d ");
        ClockwisePath(output, middle);
    }

    // The length of a rounded rectangle as Skia measures it (half a pixel of tolerance): each corner as
    // chords whose midpoints stay within the tolerance of the curve.
    private static double Length(Shape shape, double tolerance)
    {
        var r = shape.Radii;
        double Quarter(double radiusX, double radiusY) => Arc(radiusX, radiusY, 0, 1, tolerance);
        return Math.Max(0, shape.Width - r.TopLeftX - r.TopRightX) + Math.Max(0, shape.Width - r.BottomLeftX - r.BottomRightX)
            + Math.Max(0, shape.Height - r.TopLeftY - r.BottomLeftY) + Math.Max(0, shape.Height - r.TopRightY - r.BottomRightY)
            + Quarter(r.TopLeftX, r.TopLeftY) + Quarter(r.TopRightX, r.TopRightY)
            + Quarter(r.BottomRightX, r.BottomRightY) + Quarter(r.BottomLeftX, r.BottomLeftY);
    }

    // A quarter ellipse is a conic of weight sqrt(1/2), halved by its parameter rather than by angle.
    private static double Arc(double radiusX, double radiusY, double from, double to, double tolerance)
    {
        Point At(double t)
        {
            double start = (1 - t) * (1 - t), control = Math.Sqrt(2) * t * (1 - t), end = t * t;
            return new(radiusX * (start + control) / (start + control + end), radiusY * (control + end) / (start + control + end));
        }
        Point first = At(from), last = At(to), middle = At((from + to) / 2);
        var off = Math.Max(Math.Abs(middle.X - (first.X + last.X) / 2), Math.Abs(middle.Y - (first.Y + last.Y) / 2));
        // The parameter bounds the recursion for a radius of thousands of points.
        return off <= tolerance || to - from < 0.001
            ? Math.Sqrt((last.X - first.X) * (last.X - first.X) + (last.Y - first.Y) * (last.Y - first.Y))
            : Arc(radiusX, radiusY, from, (from + to) / 2, tolerance) + Arc(radiusX, radiusY, (from + to) / 2, to, tolerance);
    }

    // A shape with a radius longer than its side, clockwise from the end of its top-left corner. A curve that
    // ends on the opposite side goes past the adjacent corner, which is square and left out.
    private static void CutPath(StringBuilder output, Shape shape)
    {
        var r = shape.Radii;
        CornerArc Arc(double radiusX, double radiusY) => new(radiusX, radiusY, shape.Width, shape.Height);
        // Each corner clockwise from the top left, with the directions of its sides into the shape.
        (CornerArc Arc, Point Corner, int X, int Y)[] corners =
        [
            (Arc(r.TopLeftX, r.TopLeftY), new(shape.Left, shape.Upper), 1, -1),
            (Arc(r.TopRightX, r.TopRightY), new(shape.Right, shape.Upper), -1, -1),
            (Arc(r.BottomRightX, r.BottomRightY), new(shape.Right, shape.Lower), -1, 1),
            (Arc(r.BottomLeftX, r.BottomLeftY), new(shape.Left, shape.Lower), 1, 1),
        ];
        var started = false;
        void Append(double x, double y) => output.AppendInvariant(x, Number).Append(' ').AppendInvariant(y, Number).Append(' ');
        void Line(double x, double y) { Append(x, y); output.Append(started ? "l " : "m "); started = true; }
        for (var i = 1; i <= 4; i++)
        {
            var (arc, corner, x, y) = corners[i % 4];
            // The top-left and bottom-right curves run from their vertical side to their horizontal one.
            var forward = i % 2 == 0;
            if (arc.IsSquare)
            {
                CornerArc before = corners[i - 1].Arc, after = corners[(i + 1) % 4].Arc;
                if (forward ? before.CutsStart || after.CutsEnd : before.CutsEnd || after.CutsStart) continue;
                Line(corner.X, corner.Y);
                continue;
            }
            var (first, second) = arc.Controls();
            var (start, end) = (arc.At(arc.Start), arc.At(arc.End));
            if (!forward) (start, first, second, end) = (end, second, first, start);
            Line(corner.X + x * start.X, corner.Y + y * start.Y);
            Append(corner.X + x * first.X, corner.Y + y * first.Y);
            Append(corner.X + x * second.X, corner.Y + y * second.Y);
            Append(corner.X + x * end.X, corner.Y + y * end.Y);
            output.Append("c ");
        }
        output.Append("h ");
    }

    private static void Path(StringBuilder output, Shape shape) =>
        Path(output, shape.Left, shape.Lower, shape.Width, shape.Height, shape.Radii);

    // The control point distance of a cubic Bezier quarter ellipse.
    private const double Kappa = 0.5522847498307936;

    /// <summary>
    /// Appends a closed rounded rectangle in PDF (bottom-origin) coordinates, anticlockwise from its bottom edge
    /// (clockwise when a radius is longer than its side), or a point when its corners leave nothing of it.
    /// </summary>
    internal static void Path(StringBuilder output, double x, double y, double width, double height, CornerRadii radii)
    {
        const double k = Kappa;
        if (radii.Exceed(width, height))
        {
            var cut = new Shape(x, y, width, height, radii);
            // A single point, so that a clip to it hides everything.
            if (cut.IsEmpty) output.Append("0 0 m h ");
            else CutPath(output, cut);
            return;
        }
        var (tlx, tly, trx, tr, brx, bry, blx, bly) = radii;
        var right = x + width;
        var upper = y + height;
        void Numbers(double a, double b) => output.AppendInvariant(a, Number).Append(' ').AppendInvariant(b, Number).Append(' ');
        Numbers(x + blx, y); output.Append("m ");
        Numbers(right - brx, y); output.Append("l ");
        if (brx > 0 && bry > 0)
        {
            Numbers(right - brx + k * brx, y); Numbers(right, y + bry - k * bry); Numbers(right, y + bry); output.Append("c ");
        }
        else { Numbers(right, y); output.Append("l "); }
        Numbers(right, upper - tr); output.Append("l ");
        if (trx > 0 && tr > 0)
        {
            Numbers(right, upper - tr + k * tr); Numbers(right - trx + k * trx, upper); Numbers(right - trx, upper); output.Append("c ");
        }
        else { Numbers(right, upper); output.Append("l "); }
        Numbers(x + tlx, upper); output.Append("l ");
        if (tlx > 0 && tly > 0)
        {
            Numbers(x + tlx - k * tlx, upper); Numbers(x, upper - tly + k * tly); Numbers(x, upper - tly); output.Append("c ");
        }
        else { Numbers(x, upper); output.Append("l "); }
        Numbers(x, y + bly); output.Append("l ");
        if (blx > 0 && bly > 0)
        {
            Numbers(x, y + bly - k * bly); Numbers(x + blx - k * blx, y); Numbers(x + blx, y); output.Append("c ");
        }
        else { Numbers(x, y); output.Append("l "); }
        output.Append("h ");
    }

    // The same rounded rectangle clockwise from the end of its top-left corner, where Chrome starts dashes.
    private static void ClockwisePath(StringBuilder output, Shape shape)
    {
        const double k = Kappa;
        var (tlx, tly, trx, tr, brx, bry, blx, bly) = shape.Radii;
        double left = shape.Left, right = shape.Right, lower = shape.Lower, upper = shape.Upper;
        void Numbers(double a, double b) => output.AppendInvariant(a, Number).Append(' ').AppendInvariant(b, Number).Append(' ');
        Numbers(left + tlx, upper); output.Append("m ");
        Numbers(right - trx, upper); output.Append("l ");
        if (trx > 0) { Numbers(right - trx + k * trx, upper); Numbers(right, upper - tr + k * tr); Numbers(right, upper - tr); output.Append("c "); }
        Numbers(right, lower + bry); output.Append("l ");
        if (brx > 0) { Numbers(right, lower + bry - k * bry); Numbers(right - brx + k * brx, lower); Numbers(right - brx, lower); output.Append("c "); }
        Numbers(left + blx, lower); output.Append("l ");
        if (blx > 0) { Numbers(left + blx - k * blx, lower); Numbers(left, lower + bly - k * bly); Numbers(left, lower + bly); output.Append("c "); }
        Numbers(left, upper - tly); output.Append("l ");
        if (tlx > 0) { Numbers(left, upper - tly + k * tly); Numbers(left + tlx - k * tlx, upper); Numbers(left + tlx, upper); output.Append("c "); }
        output.Append("h ");
    }

    private static void Ink(StringBuilder output, Rgb color, string op) =>
        output.AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ')
            .AppendInvariant(color.B, Number).Append(' ').Append(op).Append(' ');

    private static void Check(StringBuilder output, int maxOutputBytes, string message, PaintedBox box)
    {
        if (output.Length > maxOutputBytes) throw new FactsPdfException("FPDF1401", message, box.SourceOffset);
    }
}
