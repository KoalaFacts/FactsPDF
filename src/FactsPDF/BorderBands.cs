namespace FactsPDF;

/// <summary>
/// The geometry and colours of the double, groove, ridge, inset and outset border styles as Chrome
/// prints them (Blink's box border painter). A box with such a side paints every side as a filled
/// polygon between the outer and the inner border edge, mitred along the diagonals from the outer to
/// the inner corners, in one band or two. <see cref="PdfPaintSerializer"/> emits the polygons.
/// </summary>
/// <remarks>
/// <para>
/// <c>double</c> is two stripes of the border colour, each round(width / 3) whole CSS pixels, at the
/// outer and at the inner edge; narrower than 3px it is solid (Blink's <c>BorderEdge</c>).
/// <c>groove</c> and <c>ridge</c> are two halves, the outer one (width + 1) / 2 whole pixels: a groove
/// paints its outer half as <c>inset</c> and its inner half as <c>outset</c>, a ridge the reverse.
/// <c>inset</c> paints the top and left sides in the dark shade and the bottom and right sides in the
/// lit shade; <c>outset</c> the reverse.
/// </para>
/// <para>
/// The two shades are the lit colour and its Blink <c>Color::Dark()</c>. The lit colour is the border
/// colour itself for a light colour (the fieldset's <c>#f0f0f0</c> groove, measured against Chrome:
/// <c>#f0f0f0</c> and <c>#9c9c9c</c>); black and gray print as <c>#eeeeee</c> and <c>#9a9a9a</c> (the
/// iframe's and the hr's inset borders, measured). Where between the two Chrome switches, and what it
/// does for chromatic colours, is not measured yet, so an author two-tone border accepts only those
/// colours (<see cref="HasVerifiedShades"/>) and fails <c>FPDF1202</c> on any other.
/// </para>
/// </remarks>
internal static class BorderBands
{
    private const double PointsPerPixel = 0.75;
    private const double Tolerance = 1e-9;
    private static readonly Rgb Black = new(0, 0, 0);
    private static readonly Rgb Gray = new(128 / 255d, 128 / 255d, 128 / 255d);
    private static readonly Rgb LightGray = new(238 / 255d, 238 / 255d, 238 / 255d);

    /// <summary>Whether the box has a painted double, groove, ridge, inset or outset side.</summary>
    internal static bool Applies(BoxStyle style) =>
        IsBanded(style.BorderTop) || IsBanded(style.BorderRight) || IsBanded(style.BorderBottom) || IsBanded(style.BorderLeft);

    private static bool IsBanded(BorderEdge edge) => edge.EffectiveWidth > 0 && edge.Banded;

    /// <summary>
    /// The painted thickness of each side of a box (or page or line fragment): a continued fragment has
    /// no top or bottom (and an inline fragment no left or right) side, and opposite sides never overlap.
    /// </summary>
    internal static (double Top, double Right, double Bottom, double Left) Thicknesses(double width, double height,
        BoxStyle style, bool isFirstFragment, bool isLastFragment, bool omitLeftEdge, bool omitRightEdge)
    {
        var top = isFirstFragment ? Math.Min(height, style.BorderTop.EffectiveWidth) : 0;
        var bottom = isLastFragment ? Math.Min(height - top, style.BorderBottom.EffectiveWidth) : 0;
        var left = omitLeftEdge ? 0 : Math.Min(width, style.BorderLeft.EffectiveWidth);
        var right = omitRightEdge ? 0 : Math.Min(width - left, style.BorderRight.EffectiveWidth);
        return (Math.Max(0, top), Math.Max(0, right), Math.Max(0, bottom), Math.Max(0, left));
    }

    /// <summary>The filled polygons <see cref="PdfPaintSerializer"/> emits for the sides of a banded box.</summary>
    internal static int CountCommands(double width, double height, BoxStyle style,
        bool isFirstFragment, bool isLastFragment, bool omitLeftEdge, bool omitRightEdge)
    {
        if (width <= 0 || height <= 0) return 0;
        var (top, right, bottom, left) = Thicknesses(width, height, style, isFirstFragment, isLastFragment, omitLeftEdge, omitRightEdge);
        return Count(style.BorderTop, top) + Count(style.BorderRight, right)
            + Count(style.BorderBottom, bottom) + Count(style.BorderLeft, left);
    }

    private static int Count(BorderEdge edge, double thickness)
    {
        if (thickness <= 0 || edge.Transparent) return 0;
        var (outerEnd, innerStart) = Split(edge.Pattern, thickness, own: true);
        return (outerEnd > 0 ? 1 : 0) + (thickness - innerStart > 0 ? 1 : 0);
    }

    /// <summary>
    /// Where the outer band ends and the inner band starts, measured from the outer edge, on a side of
    /// <paramref name="width"/> painted in <paramref name="pattern"/>. A one-band style ends at the inner
    /// edge. <paramref name="own"/> is false for an adjacent side, whose bands only place the mitre of
    /// the painted side's bands (Blink mitres a band against the same fraction of every adjacent width,
    /// whatever that side's own style, so a narrow adjacent double still splits in thirds).
    /// </summary>
    internal static (double OuterEnd, double InnerStart) Split(BorderPattern pattern, double width, bool own)
    {
        if (width <= 0) return (0, 0);
        var pixels = width / PointsPerPixel;
        switch (pattern)
        {
            case BorderPattern.Double when !own || pixels >= 3 - Tolerance:
                var third = Math.Min(width, Math.Round(pixels / 3, MidpointRounding.AwayFromZero) * PointsPerPixel);
                return (third, width - third);
            case BorderPattern.Groove or BorderPattern.Ridge:
                var half = Math.Min(width, Math.Ceiling(pixels / 2 - Tolerance) * PointsPerPixel);
                return (half, half);
            default:
                return (width, width);
        }
    }

    /// <summary>
    /// The colours of the outer and inner band of a side: the border colour for solid and double, the
    /// lit or dark shade for the two-tone styles.
    /// </summary>
    internal static (Rgb Outer, Rgb Inner) Inks(BorderPattern pattern, bool topOrLeft, Rgb color)
    {
        if (pattern is not (BorderPattern.Groove or BorderPattern.Ridge or BorderPattern.Inset or BorderPattern.Outset))
            return (color, color);
        var (lit, dark) = Shades(color);
        // An inset side is dark on the top and left, an outset side on the bottom and right.
        var insetInk = topOrLeft ? dark : lit;
        var outsetInk = topOrLeft ? lit : dark;
        return pattern switch
        {
            BorderPattern.Inset => (insetInk, insetInk),
            BorderPattern.Outset => (outsetInk, outsetInk),
            BorderPattern.Groove => (insetInk, outsetInk),
            _ => (outsetInk, insetInk)
        };
    }

    /// <summary>The lit and the dark shade of a two-tone border colour (see the remarks).</summary>
    internal static (Rgb Lit, Rgb Dark) Shades(Rgb color)
    {
        var lit = color == Black || color == Gray ? LightGray : color;
        return (lit, Dark(lit));
    }

    /// <summary>
    /// Whether Chrome's two shades of the colour are measured: black, gray (<c>#808080</c>) and opaque
    /// colours whose every channel is at least <c>#ee</c>.
    /// </summary>
    internal static bool HasVerifiedShades(Rgb color) =>
        color == Black || color == Gray || color.A >= 1 && Math.Min(color.R, Math.Min(color.G, color.B)) >= 238 / 255d;

    /// <summary>
    /// Blink's <c>Color::Dark()</c>: every channel scaled by (v - 0.33) / v for v the largest channel,
    /// truncated to 8 bits.
    /// </summary>
    internal static Rgb Dark(Rgb color)
    {
        var v = Math.Max(color.R, Math.Max(color.G, color.B));
        if (v <= 0) return color;
        var multiplier = Math.Max(0, (v - 0.33) / v);
        return new Rgb(Scale(color.R, multiplier), Scale(color.G, multiplier), Scale(color.B, multiplier), color.A);
    }

    private static double Scale(double channel, double multiplier) => Math.Floor(channel * multiplier * 255.99998) / 255;

    /// <summary>Whether a border width is a whole number of CSS pixels (3px is 2.25pt).</summary>
    internal static bool IsWholePixels(double width)
    {
        var pixels = width / PointsPerPixel;
        return Math.Abs(pixels - Math.Round(pixels)) < 1e-6;
    }
}
