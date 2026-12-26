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

    /// <summary>The radii of the edge that lies the given distances inside this one, never below zero.</summary>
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

    /// <summary>The radii of the edge that lies the given distance outside this one, or inside it when negative.</summary>
    internal CornerRadii Grow(double by)
    {
        if (by <= 0) return Inset(-by, -by, -by, -by);
        // A square corner stays square, and a radius smaller than the distance grows by less, so there is no
        // jump between the two (CSS Backgrounds 3, section 7.1.1).
        double Radius(double radius)
        {
            var missing = 1 - Math.Min(1, radius / by);
            return radius + by * (1 - missing * missing * missing);
        }
        return new(Radius(TopLeftX), Radius(TopLeftY), Radius(TopRightX), Radius(TopRightY),
            Radius(BottomRightX), Radius(BottomRightY), Radius(BottomLeftX), Radius(BottomLeftY));
    }

    internal static CornerRadii Uniform(double radius) => new(radius, radius, radius, radius, radius, radius, radius, radius);

    /// <summary>The radii of a page or line fragment, which has only the corners between two edges it kept.</summary>
    internal CornerRadii Keep(bool left, bool top, bool right, bool bottom) => new(
        left && top ? TopLeftX : 0, left && top ? TopLeftY : 0, right && top ? TopRightX : 0, right && top ? TopRightY : 0,
        right && bottom ? BottomRightX : 0, right && bottom ? BottomRightY : 0, left && bottom ? BottomLeftX : 0, left && bottom ? BottomLeftY : 0);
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
