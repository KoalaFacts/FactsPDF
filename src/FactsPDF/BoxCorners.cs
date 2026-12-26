namespace FactsPDF;

/// <summary>The elliptical corner radii of a rounded rectangle (horizontal X, vertical Y), in points.</summary>
internal readonly record struct CornerRadii(double TopLeftX, double TopLeftY, double TopRightX, double TopRightY,
    double BottomRightX, double BottomRightY, double BottomLeftX, double BottomLeftY)
{
    internal bool Any => TopLeftX > 0 && TopLeftY > 0 || TopRightX > 0 && TopRightY > 0
        || BottomRightX > 0 && BottomRightY > 0 || BottomLeftX > 0 && BottomLeftY > 0;

    /// <summary>
    /// The radii scaled down together until adjacent ones fit on every side of a rectangle
    /// (CSS Backgrounds 3, section 4.5).
    /// </summary>
    internal CornerRadii Fit(double width, double height)
    {
        var scale = 1d;
        void Side(double sum, double side) { if (sum > side && sum > 0) scale = Math.Min(scale, Math.Max(0, side) / sum); }
        Side(TopLeftX + TopRightX, width);
        Side(BottomLeftX + BottomRightX, width);
        Side(TopLeftY + BottomLeftY, height);
        Side(TopRightY + BottomRightY, height);
        return scale >= 1 ? this : new(TopLeftX * scale, TopLeftY * scale, TopRightX * scale, TopRightY * scale,
            BottomRightX * scale, BottomRightY * scale, BottomLeftX * scale, BottomLeftY * scale);
    }

    /// <summary>
    /// The radii of the edge that lies the given distances inside this one, never below zero. One can be longer
    /// than the inner rectangle's side, whose shape is then the part of the ellipse inside it
    /// (<see cref="CornerArc"/>): Chrome does not scale inner radii.
    /// </summary>
    internal CornerRadii Inset(double left, double top, double right, double bottom)
    {
        // A corner whose radius is zero on one axis is square, so it has none on the other axis either.
        static (double X, double Y) Corner(double x, double y) => x > 0 && y > 0 ? (x, y) : default;
        var (tlx, tly) = Corner(TopLeftX - left, TopLeftY - top);
        var (trx, tr) = Corner(TopRightX - right, TopRightY - top);
        var (brx, bry) = Corner(BottomRightX - right, BottomRightY - bottom);
        var (blx, bly) = Corner(BottomLeftX - left, BottomLeftY - bottom);
        return new(tlx, tly, trx, tr, brx, bry, blx, bly);
    }

    /// <summary>The radii of the edge that lies the given distance outside a rectangle's edge with these, or inside it when negative.</summary>
    internal CornerRadii Grow(double by, double width, double height)
    {
        if (by <= 0) return Inset(-by, -by, -by, -by);
        // A square corner stays square, and a radius smaller than the distance grows by less, so there is no
        // jump between the two; the more of the sides the corner covers, the closer it gets to the whole
        // distance, so a small circle stays one (CSS Backgrounds 3, section 7.1.1).
        (double X, double Y) Corner(double x, double y)
        {
            var coverage = width > 0 && height > 0 ? Math.Min(1, 2 * Math.Min(x / width, y / height)) : 0;
            var uncovered = 1 - coverage * coverage * coverage;
            double Radius(double radius)
            {
                var missing = 1 - Math.Min(1, radius / by);
                return radius + by * (1 - missing * missing * missing * uncovered);
            }
            return (Radius(x), Radius(y));
        }
        var (tlx, tly) = Corner(TopLeftX, TopLeftY);
        var (trx, tr) = Corner(TopRightX, TopRightY);
        var (brx, bry) = Corner(BottomRightX, BottomRightY);
        var (blx, bly) = Corner(BottomLeftX, BottomLeftY);
        return new(tlx, tly, trx, tr, brx, bry, blx, bly);
    }

    /// <summary>Whether a radius is longer than its side, so the corner's curve ends on the opposite side.</summary>
    internal bool Exceed(double width, double height) =>
        Math.Max(Math.Max(TopLeftX, TopRightX), Math.Max(BottomRightX, BottomLeftX)) > width + CornerArc.Tolerance
        || Math.Max(Math.Max(TopLeftY, TopRightY), Math.Max(BottomRightY, BottomLeftY)) > height + CornerArc.Tolerance;

    /// <summary>Whether a corner's curve leaves nothing of the rectangle.</summary>
    internal bool Consume(double width, double height) => Exceed(width, height)
        && (new CornerArc(TopLeftX, TopLeftY, width, height).IsEmpty || new CornerArc(TopRightX, TopRightY, width, height).IsEmpty
            || new CornerArc(BottomRightX, BottomRightY, width, height).IsEmpty || new CornerArc(BottomLeftX, BottomLeftY, width, height).IsEmpty);

    internal static CornerRadii Uniform(double radius) => new(radius, radius, radius, radius, radius, radius, radius, radius);

    /// <summary>The radii of a page or line fragment, which has only the corners between two edges it kept.</summary>
    internal CornerRadii Keep(bool left, bool top, bool right, bool bottom) => new(
        left && top ? TopLeftX : 0, left && top ? TopLeftY : 0, right && top ? TopRightX : 0, right && top ? TopRightY : 0,
        right && bottom ? BottomRightX : 0, right && bottom ? BottomRightY : 0, left && bottom ? BottomLeftX : 0, left && bottom ? BottomLeftY : 0);
}

/// <summary>
/// The part of a corner's quarter ellipse inside a rectangle: from the vertical side (angle 0) to the horizontal
/// side (a right angle), or from and to the opposite sides where a radius is longer than its side.
/// </summary>
internal readonly record struct CornerArc
{
    internal const double Tolerance = 1e-6;

    internal CornerArc(double radiusX, double radiusY, double width, double height)
    {
        (RadiusX, RadiusY) = radiusX > 0 && radiusY > 0 ? (radiusX, radiusY) : default;
        Start = RadiusY > height + Tolerance ? Math.Asin(1 - height / RadiusY) : 0;
        End = RadiusX > width + Tolerance ? Math.Acos(1 - width / RadiusX) : Math.PI / 2;
    }

    internal double RadiusX { get; }
    internal double RadiusY { get; }
    internal double Start { get; }
    internal double End { get; }
    internal bool IsSquare => RadiusX <= 0;
    internal bool IsEmpty => !IsSquare && Start >= End;
    /// <summary>The curve starts on the opposite horizontal side, past the adjacent corner.</summary>
    internal bool CutsStart => Start > 0;
    /// <summary>The curve ends on the opposite vertical side, past the adjacent corner.</summary>
    internal bool CutsEnd => End < Math.PI / 2;

    /// <summary>A point of the curve, as distances from the rectangle's corner.</summary>
    internal (double X, double Y) At(double angle) => (RadiusX * (1 - Math.Cos(angle)), RadiusY * (1 - Math.Sin(angle)));

    /// <summary>The control points of the cubic Bezier curve along the arc.</summary>
    internal ((double X, double Y) First, (double X, double Y) Second) Controls()
    {
        var reach = 4d / 3 * Math.Tan((End - Start) / 4);
        var (startX, startY) = At(Start);
        var (endX, endY) = At(End);
        return ((startX + reach * RadiusX * Math.Sin(Start), startY - reach * RadiusY * Math.Cos(Start)),
            (endX - reach * RadiusX * Math.Sin(End), endY + reach * RadiusY * Math.Cos(End)));
    }
}

/// <summary>One computed corner radius: X is relative to the border box's width and Y to its height.</summary>
internal readonly record struct BoxCorner(CssLength X, CssLength Y)
{
    /// <summary>Whether the corner is square whatever the size of the box.</summary>
    internal bool IsSquare => Never(X) || Never(Y);

    internal bool HasPercent => X.IsPercent || Y.IsPercent;

    private static bool Never(CssLength length) => length.Value <= 0 && length.Fixed <= 0;
}

/// <summary>The computed border-radius of a box with at least one round corner.</summary>
internal sealed record BoxCorners(BoxCorner TopLeft, BoxCorner TopRight, BoxCorner BottomRight, BoxCorner BottomLeft)
{
    private static readonly BoxCorners Square = new(default, default, default, default);

    /// <summary>Whether a radius depends on the size of the box.</summary>
    internal bool HasPercent => TopLeft.HasPercent || TopRight.HasPercent || BottomRight.HasPercent || BottomLeft.HasPercent;

    /// <summary>The corner a border-*-radius longhand sets.</summary>
    internal static BoxCorner Get(BoxCorners? corners, CssProperty property)
    {
        corners ??= Square;
        return property switch
        {
            CssProperty.BorderTopLeftRadius => corners.TopLeft,
            CssProperty.BorderTopRightRadius => corners.TopRight,
            CssProperty.BorderBottomRightRadius => corners.BottomRight,
            _ => corners.BottomLeft
        };
    }

    /// <summary>The corners with one replaced; null when all four are square.</summary>
    internal static BoxCorners? With(BoxCorners? corners, CssProperty property, BoxCorner corner)
    {
        if (corner.IsSquare) corner = default;
        if (corners is null && corner == default) return null;
        corners ??= Square;
        corners = property switch
        {
            CssProperty.BorderTopLeftRadius => corners with { TopLeft = corner },
            CssProperty.BorderTopRightRadius => corners with { TopRight = corner },
            CssProperty.BorderBottomRightRadius => corners with { BottomRight = corner },
            _ => corners with { BottomLeft = corner }
        };
        return corners == Square ? null : corners;
    }

    /// <summary>The used radii on a border box of the given size, before they are fitted to it.</summary>
    internal CornerRadii Resolve(double width, double height)
    {
        double X(BoxCorner corner) => Math.Max(0, corner.X.Resolve(width));
        double Y(BoxCorner corner) => Math.Max(0, corner.Y.Resolve(height));
        return new(X(TopLeft), Y(TopLeft), X(TopRight), Y(TopRight), X(BottomRight), Y(BottomRight), X(BottomLeft), Y(BottomLeft));
    }
}
