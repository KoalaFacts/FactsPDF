namespace FactsPDF;

/// <summary>
/// The geometry and colours of the border styles Chrome paints side by side (Blink's box border
/// painter): a box with a double, groove, ridge, inset or outset side, a dashed side, or solid sides of
/// different colours paints every side clipped to its mitred polygon between the outer and the inner
/// border edge (the polygons meet along the diagonals from the outer to the inner corners).
/// <see cref="PdfPaintSerializer"/> emits the polygons; an outline of such a style is painted as these
/// sides of the outline box.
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
/// The shades, measured in Chrome's print output for 26 colours: a colour no further from black than
/// <c>#202020</c> (squared RGB distance) is first lightened with Blink's <c>Color::Light()</c>, and its
/// dark shade is that colour; any other colour's dark shade is <c>Color::Dark()</c>. The lit shade is
/// <c>Color::Light()</c> of the (lightened) colour when it is further from white than <c>#ececec</c>, else
/// the colour itself. A two-tone side whose colour is currentcolor uses <c>#eeeeee</c> (WebKit's legacy
/// rule, measured: an inset border with no colour prints <c>#9a9a9a</c>/<c>#eeeeee</c> whatever the text
/// colour).
/// </para>
/// <para>
/// A dashed side is dashes along its whole outer length, clipped to its mitred polygon: each dash is
/// three widths long with a gap of two widths below 3px, two widths with a gap of one width from 3px,
/// and the gap is stretched or shrunk (Blink's <c>SelectBestDashGap</c>) so the side starts and ends
/// with a dash; a side shorter than two dashes and a gap is solid.
/// </para>
/// <para>
/// A dotted side runs and is clipped the same way. Wider than 3px it is round dots one width apart, the gap
/// fitted like a dash's; up to 3px it is square dots two widths apart, not fitted, with a dot at each end
/// (<see cref="SquareDots"/>).
/// </para>
/// </remarks>
internal static class BorderBands
{
    private const double PointsPerPixel = 0.75;
    private const double Tolerance = 1e-9;
    private static readonly Rgb CurrentColorTwoTone = new(238 / 255d, 238 / 255d, 238 / 255d);

    /// <summary>
    /// Whether the box paints its sides as mitred polygons: a painted double, groove, ridge, inset or outset
    /// side, a painted dashed or dotted side, or painted sides of different colours.
    /// </summary>
    internal static bool Applies(BoxStyle style) =>
        HasBandedSide(style) || HasPainted(style, BorderPattern.Dotted) || HasPainted(style, BorderPattern.Dashed) || MixedInks(style);

    /// <summary>Whether the box has a painted double, groove, ridge, inset or outset side.</summary>
    internal static bool HasBandedSide(BoxStyle style) =>
        IsBanded(style.BorderTop) || IsBanded(style.BorderRight) || IsBanded(style.BorderBottom) || IsBanded(style.BorderLeft);

    private static bool IsBanded(BorderEdge edge) => edge.EffectiveWidth > 0 && edge.Banded;

    private static bool HasPainted(BoxStyle style, BorderPattern pattern) =>
        IsPainted(style.BorderTop, pattern) || IsPainted(style.BorderRight, pattern)
        || IsPainted(style.BorderBottom, pattern) || IsPainted(style.BorderLeft, pattern);

    private static bool IsPainted(BorderEdge edge, BorderPattern pattern) => edge.EffectiveWidth > 0 && edge.Pattern == pattern;

    // Sides with a width whose colours differ (transparent counts as its own colour). currentcolor and an
    // explicit colour count as different even when they agree; their mitred polygons print the same.
    private static bool MixedInks(BoxStyle style)
    {
        BorderEdge? first = null;
        foreach (var edge in (ReadOnlySpan<BorderEdge>)[style.BorderTop, style.BorderRight, style.BorderBottom, style.BorderLeft])
        {
            if (edge.EffectiveWidth <= 0) continue;
            if (first is not { } seen) { first = edge; continue; }
            if (edge.Transparent != seen.Transparent || !edge.Transparent && edge.Color != seen.Color) return true;
        }
        return false;
    }

    /// <summary>
    /// The colour a side paints in before shading: its own colour, or for currentcolor the text colour
    /// (<c>#eeeeee</c> for a groove, ridge, inset or outset side, as Chrome prints it).
    /// </summary>
    internal static Rgb BaseInk(BorderEdge edge, Rgb textColor) =>
        edge.Color ?? (edge.Pattern is BorderPattern.Groove or BorderPattern.Ridge or BorderPattern.Inset or BorderPattern.Outset
            ? CurrentColorTwoTone : textColor);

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

    /// <summary>
    /// Whether the sides of a rounded box paint as whole rings instead of one mitred side at a time: every
    /// side with a width has one style and colour, and all sides one width unless the style is solid.
    /// </summary>
    internal static bool OneRing(BoxStyle style, (double Top, double Right, double Bottom, double Left) thickness)
    {
        BorderEdge? first = null;
        var width = 0d;
        foreach (var (edge, own) in (ReadOnlySpan<(BorderEdge, double)>)[(style.BorderTop, thickness.Top), (style.BorderRight, thickness.Right),
            (style.BorderBottom, thickness.Bottom), (style.BorderLeft, thickness.Left)])
        {
            if (own <= 0) continue;
            if (edge.Transparent || edge.Pattern is BorderPattern.Groove or BorderPattern.Ridge or BorderPattern.Inset or BorderPattern.Outset)
                return false;
            if (first is not { } seen) { first = edge; width = own; continue; }
            if (edge.Pattern != seen.Pattern || edge.Color != seen.Color
                || edge.Pattern != BorderPattern.Solid && Math.Abs(own - width) > Tolerance) return false;
        }
        return first is not null;
    }

    /// <summary>The paint operations <see cref="PdfRoundedBox"/> emits for the border of a rounded box.</summary>
    internal static int CountRoundedCommands(double width, double height, BoxStyle style,
        bool isFirstFragment, bool isLastFragment, bool omitLeftEdge, bool omitRightEdge)
    {
        var thickness = Thicknesses(width, height, style, isFirstFragment, isLastFragment, omitLeftEdge, omitRightEdge);
        var (top, right, bottom, left) = thickness;
        if (OneRing(style, thickness))
            return top > 0 ? Count(style.BorderTop, top) : right > 0 ? Count(style.BorderRight, right)
                : bottom > 0 ? Count(style.BorderBottom, bottom) : Count(style.BorderLeft, left);
        return Count(style.BorderTop, top) + Count(style.BorderRight, right)
            + Count(style.BorderBottom, bottom) + Count(style.BorderLeft, left);
    }

    private static int Count(BorderEdge edge, double thickness)
    {
        if (thickness <= 0 || edge.Transparent) return 0;
        if (edge.Pattern is BorderPattern.Dashed or BorderPattern.Dotted) return 1;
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
        // Squared distances in 8-bit channels, as Blink compares colours: #202020 from black and
        // #ececec from white.
        const double darkLimit = 3 * 32 * 32;
        const double lightLimit = 3 * 19 * 19;
        Rgb dark;
        if (DistanceSquared(color, 0) <= darkLimit) { color = Light(color); dark = color; }
        else dark = Dark(color);
        var lit = DistanceSquared(color, 255) > lightLimit ? Light(color) : color;
        return (lit, dark);
    }

    private static double DistanceSquared(Rgb color, double channel)
    {
        static double Byte(double value) => Math.Round(value * 255);
        double r = Byte(color.R) - channel, g = Byte(color.G) - channel, b = Byte(color.B) - channel;
        return r * r + g * g + b * b;
    }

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

    /// <summary>
    /// Blink's <c>Color::Light()</c>: every channel scaled by min(1, v + 0.33) / v for v the largest
    /// channel, truncated to 8 bits; black becomes <c>#545454</c>.
    /// </summary>
    internal static Rgb Light(Rgb color)
    {
        var v = Math.Max(color.R, Math.Max(color.G, color.B));
        if (v <= 0) return new Rgb(84 / 255d, 84 / 255d, 84 / 255d, color.A);
        var multiplier = Math.Min(1, v + 0.33) / v;
        return new Rgb(Math.Min(1, Scale(color.R, multiplier)), Math.Min(1, Scale(color.G, multiplier)),
            Math.Min(1, Scale(color.B, multiplier)), color.A);
    }

    private static double Scale(double channel, double multiplier) => Math.Floor(channel * multiplier * 255.99998) / 255;

    /// <summary>
    /// The dashes of a dashed side <paramref name="width"/> thick along an outer length of
    /// <paramref name="length"/> (see the remarks): the dash length, the fitted gap and the number of
    /// dashes, which is 0 when the side is too short and paints solid.
    /// </summary>
    internal static (double Dash, double Gap, int Count) Dashes(double width, double length)
    {
        var wide = width / PointsPerPixel >= 3 - Tolerance;
        var (dash, gap) = (width * (wide ? 2 : 3), width * (wide ? 1 : 2));
        // Too short for two dashes and their gap but longer than the dashes alone: all three shrink together.
        if (length > 2 * dash + Tolerance && length < 2 * dash + gap - Tolerance)
        {
            var scale = length / (2 * dash + gap);
            return (dash * scale, gap * scale, 2);
        }
        return Fit(width, dash, gap, length);
    }

    /// <summary>Whether a dotted side <paramref name="width"/> thick has round dots; a narrower one has square dots.</summary>
    internal static bool RoundDots(double width) => width / PointsPerPixel > 3 + Tolerance;

    /// <summary>
    /// The distance between the centres of a side's round dots and the distance from the first to the last. The
    /// step is a hundredth of a pixel short, as Blink's is. A side under two dots long has one dot, a side of
    /// exactly two has no gap and prints as one rounded line, which is a step of 0, and up to three it has two.
    /// </summary>
    internal static (double Step, double Span) RoundDotSteps(double width, double length)
    {
        if (length < 2 * width - Tolerance) return (0, 0);
        var (dot, gap, count) = Fit(width, width, width, length);
        var span = length - width;
        if (count == 0) return (span > width + Tolerance ? span - 0.01 * PointsPerPixel : 0, span);
        return (dot + gap - 0.01 * PointsPerPixel, span);
    }

    private static (double Dash, double Gap, int Count) Fit(double width, double dash, double gap, double length)
    {
        if (!(width > 0) || length < 2 * dash + gap - Tolerance) return (dash, gap, 0);
        var fewer = Math.Floor((length + gap) / (dash + gap) + Tolerance);
        var more = fewer + 1;
        var fewerGap = (length - fewer * dash) / (fewer - 1);
        var moreGap = (length - more * dash) / (more - 1);
        return moreGap <= 0 || Math.Abs(fewerGap - gap) < Math.Abs(moreGap - gap)
            ? (dash, fewerGap, (int)fewer) : (dash, moreGap, (int)more);
    }

    /// <summary>
    /// The square dots of a dotted side up to 3px <paramref name="width"/> along an outer
    /// length of <paramref name="length"/>. Chrome fills a dot at each end and dashes the line between them with a
    /// phase that depends on the length in whole pixels. Measured for every length from 1px to 49px and 300px to
    /// 313px, across and down, at 1px, 2px and 3px; a 3px side 7px long is the one difference, a pixel.
    /// Returns the length of the first and of the last dot (0 when there is only one), and where the evenly spaced
    /// dots between them start and how many they are.
    /// </summary>
    internal static (double First, double Last, double Start, int Count) SquareDots(double width, double length)
    {
        var thick = Math.Max(1, (int)Math.Round(width / PointsPerPixel));
        var pixels = (int)Math.Round(length / PointsPerPixel);
        var phase = pixels % (2 * thick);
        // Where the first dot after the end one starts. An even number of 1px dots and gaps, or of 3px ones,
        // widens an end dot by a pixel.
        var (first, last, next) = thick switch
        {
            1 => phase == 0 ? (2, 1, 3) : (1, 1, 2),
            2 => (2, 2, phase switch { 2 => 4, 3 => 5, _ => 3 }),
            _ => phase switch { 0 => (4, 4, 7), 1 or 2 => (3, 3, 5), 3 => (3, 3, 6), _ => (3, 3, 7) }
        };
        var firstLength = Math.Min(length, first * PointsPerPixel);
        if (pixels <= thick + 1) return (firstLength, 0, 0, 0);
        var count = Math.Max(0, (pixels - last - next + thick) / (2 * thick));
        return (firstLength, last * PointsPerPixel, next * PointsPerPixel, count);
    }

    /// <summary>
    /// The horizontal and vertical outline offsets of a box <paramref name="width"/> by
    /// <paramref name="height"/>: outline-offset, except that a negative offset stops at the box's centre
    /// on each axis (measured: -15px on a 150x20px box insets the outline 15px and 10px).
    /// </summary>
    internal static (double X, double Y) OutlineOffsets(BoxStyle style, double width, double height)
    {
        var offset = style.OutlineOffset;
        return (Math.Max(offset, -width / 2), Math.Max(offset, -height / 2));
    }

    /// <summary>The four sides of an outline box: every side is the outline, in its colour.</summary>
    internal static BoxStyle OutlineRing(BorderEdge outline, Rgb textColor)
    {
        var side = outline with { Color = outline.Color ?? textColor };
        return BoxStyle.Initial with { BorderTop = side, BorderRight = side, BorderBottom = side, BorderLeft = side };
    }

    /// <summary>
    /// The paint commands of a box's outline: one stroke for a solid outline, the sides'
    /// polygons for the other styles (<see cref="OutlineCommands"/>).
    /// </summary>
    internal static int OutlineCommandCount(BoxStyle style, double width, double height, bool isFirstFragment, bool isLastFragment)
    {
        var outline = style.Outline;
        if (outline.EffectiveWidth <= 0 || width <= 0 || height <= 0) return 0;
        if (outline.Pattern == BorderPattern.Solid) return 1;
        if (outline.Pattern == BorderPattern.Auto) return 2;
        var (x, y) = OutlineOffsets(style, width, height);
        return OutlineCommands(outline, width + 2 * (x + outline.EffectiveWidth), height + 2 * (y + outline.EffectiveWidth),
            isFirstFragment, isLastFragment);
    }

    /// <summary>
    /// The filled polygons of an outline of a banded, dashed or dotted style: the sides of the outline box
    /// (<paramref name="width"/> by <paramref name="height"/>, the border box grown by the offset and
    /// the outline width), each as thick as the outline; a continued page fragment has no top or bottom side.
    /// </summary>
    internal static int OutlineCommands(BorderEdge outline, double width, double height, bool isFirstFragment, bool isLastFragment)
    {
        if (width <= 0 || height <= 0) return 0;
        var thickness = outline.EffectiveWidth;
        var sides = 2 + (isFirstFragment ? 1 : 0) + (isLastFragment ? 1 : 0);
        return sides * Count(outline, Math.Min(thickness, Math.Min(width, height)));
    }
}
