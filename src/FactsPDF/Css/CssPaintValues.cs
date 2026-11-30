namespace FactsPDF;

/// <summary>Strict CSS paint semantics; neither parser nor layout loads external resources.</summary>
internal static class CssPaintValues
{
    internal static Rgb? Background(string value, int offset, Rgb? currentColor = null)
        => value switch
        {
            "transparent" => null,
            // Validation runs without a computed style; the winning box
            // declaration supplies the element's final text colour later.
            "currentcolor" => currentColor,
            _ => InlineCss.Color(value, offset)
        };

    // Each corner radius is zero or a visible 0.25–72pt length: a physical length, or font-relative
    // units once the computed fonts are known (syntax validation passes neither font size and checks
    // syntax/sign/percent only, deferring the physical 0.25–72pt range check until resolution).
    internal static double BorderRadius(string value, int offset, double? rootFontSize = null, double? elementFontSize = null)
    {
        var length = CssBoxValues.Length(value, offset, rootFontSize, allowRem: true, elementFontSize, allowEm: true);
        var unresolved = rootFontSize is null && (value.EndsWith("rem", StringComparison.Ordinal) || value.EndsWith("rlh", StringComparison.Ordinal))
            || elementFontSize is null && !value.EndsWith("rem", StringComparison.Ordinal)
                && (value.EndsWith("em", StringComparison.Ordinal)
                    || value.EndsWith("ex", StringComparison.Ordinal)
                    || value.EndsWith("ch", StringComparison.Ordinal)
                    || value.EndsWith("lh", StringComparison.Ordinal));
        if (length.IsPercent || !unresolved && (length.Value > 72 || length.Value is > 0 and < 0.25))
            throw new FactsPdfException("FPDF1202",
                "border-radius requires zero or a 0.25pt–72pt length (physical units, em or rem); percentages and elliptical radii are unsupported.", offset);
        return length.Value;
    }

    // One-to-four rectangular radii: TL, TR, BR, BL, in the legacy
    // shorthand-compatible order. No elliptical radius syntax.
    internal static (double TopLeft, double TopRight, double BottomRight, double BottomLeft)
        BorderRadii(string value, int offset, double? rootFontSize = null, double? elementFontSize = null)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 4)
            throw new FactsPdfException("FPDF1202",
                "border-radius takes one to four corner lengths.", offset);
        var a = BorderRadius(parts[0], offset, rootFontSize, elementFontSize);
        var b = parts.Length >= 2 ? BorderRadius(parts[1], offset, rootFontSize, elementFontSize) : a;
        var c = parts.Length >= 3 ? BorderRadius(parts[2], offset, rootFontSize, elementFontSize) : a;
        var d = parts.Length == 4 ? BorderRadius(parts[3], offset, rootFontSize, elementFontSize) : b;
        return (a, b, c, d);
    }

    internal static Rgb? BorderColor(string value, int offset)
        => value == "currentcolor" ? null : InlineCss.Color(value, offset);

    // A border edge (not an outline) also accepts transparent: the edge keeps
    // its width in layout and paints nothing (BorderEdge.Transparent).
    internal static Rgb? EdgeColor(string value, int offset)
        => value == "transparent" ? null : BorderColor(value, offset);

    // A border edge takes every CSS line style. Without collapsing table borders, hidden is exactly
    // none: the edge has no width or paint. double, groove, ridge, inset and outset are painted as
    // mitred bands (BorderBands); where they cannot be, the computed box fails (CssStylesheets).
    internal static BorderPattern EdgeStyle(string value, int offset) => value switch
    {
        "solid" or "none" or "hidden" => BorderPattern.Solid,
        "dashed" => BorderPattern.Dashed,
        "dotted" => BorderPattern.Dotted,
        "double" => BorderPattern.Double,
        "groove" => BorderPattern.Groove,
        "ridge" => BorderPattern.Ridge,
        "inset" => BorderPattern.Inset,
        "outset" => BorderPattern.Outset,
        _ => throw new FactsPdfException("FPDF1202",
            "border-style takes none, hidden, solid, dashed, dotted, double, groove, ridge, inset or outset.", offset)
    };

    // Whether a keyword is a border line style (the border shorthands tell it from a width or colour).
    internal static bool IsEdgeStyle(string value) => value is "none" or "hidden" or "solid" or "dashed" or "dotted"
        or "double" or "groove" or "ridge" or "inset" or "outset";

    // An outline paints every border line style but hidden (not an outline value in CSS): Chrome paints
    // the outline as a border of the outline box, so the banded styles use the border bands. auto is
    // Chrome's focus ring, which is not reproduced.
    internal static BorderPattern OutlineStyle(string value, int offset) => value switch
    {
        "solid" or "none" => BorderPattern.Solid,
        "dashed" => BorderPattern.Dashed,
        "dotted" => BorderPattern.Dotted,
        "double" => BorderPattern.Double,
        "groove" => BorderPattern.Groove,
        "ridge" => BorderPattern.Ridge,
        "inset" => BorderPattern.Inset,
        "outset" => BorderPattern.Outset,
        "auto" => throw new FactsPdfException("FPDF1202",
            "outline-style:auto (Chrome's focus ring) is not supported; use solid, dashed, dotted, double, groove, ridge, inset or outset.", offset),
        _ => throw new FactsPdfException("FPDF1202",
            "outline-style takes none, solid, dashed, dotted, double, groove, ridge, inset or outset.", offset)
    };

    // Whether a keyword is an outline line style the outline shorthand takes.
    internal static bool IsOutlineStyle(string value) => value is "none" or "solid" or "dashed" or "dotted"
        or "double" or "groove" or "ridge" or "inset" or "outset";

    private const double PointsPerPixel = 0.75;

    /// <summary>
    /// A border or outline width as Chrome computes it (measured in Chrome's print output): a width
    /// between 0 and 1 CSS pixel becomes 1px, any other is floored to whole CSS pixels.
    /// </summary>
    internal static double SnapBorderWidth(double points)
    {
        if (!(points > 0)) return 0;
        var pixels = points / PointsPerPixel;
        return pixels < 1 ? PointsPerPixel : Math.Floor(pixels + 1e-6) * PointsPerPixel;
    }

    internal static bool TryBorderWidth(string value, out double width, bool allowRelative = false,
        double? rootFontSize = null, double? elementFontSize = null)
    {
        width = 0;
        if (value is "thin" or "medium" or "thick")
        { width = value == "thin" ? 0.75 : value == "medium" ? 2.25 : 3.75; return true; }
        // The computed width is snapped to whole CSS pixels (SnapBorderWidth); thin, medium and thick
        // are 1px, 3px and 5px already.
        // Syntax validation may accept a bounded relative length without a
        // computed font. Only the winning border declaration gets the final
        // root/element font scale; outlines deliberately remain physical.
        if (value.EndsWith('%') || !CssBoxValues.TryLength(value, out var x, out _,
            rootFontSize, allowRem: allowRelative, elementFontSize: elementFontSize,
            allowEm: allowRelative) || x.IsPercent) return false;
        width = SnapBorderWidth(x.Value);
        return true;
    }

    // Outlines take any border width (snapped like one) and do not alter the box model.
    internal static double OutlineWidth(string value, int offset) => BorderWidth(value, offset);

    // outline-offset is a length, snapped like a width to whole CSS pixels: Chrome floors a positive
    // offset (1.5px paints as 1px). A negative offset moves the outline inside the border box; one
    // that is not a whole number of pixels fails, as Chrome's rounding of it is not measured.
    internal static double OutlineOffset(string value, int offset)
    {
        var negative = value.StartsWith('-');
        var length = CssBoxValues.Length(negative ? value[1..] : value, offset);
        if (length.IsPercent)
            throw new FactsPdfException("FPDF1202", "outline-offset takes a length, not a percentage.", offset);
        var pixels = length.Value / PointsPerPixel;
        if (!negative) return Math.Floor(pixels + 1e-6) * PointsPerPixel;
        if (Math.Abs(pixels - Math.Round(pixels)) > 1e-6)
            throw new FactsPdfException("FPDF1202",
                "A negative outline-offset must be a whole number of CSS pixels (-3px is -2.25pt).", offset);
        return -Math.Round(pixels) * PointsPerPixel;
    }

    internal static double BorderWidth(string value, int offset, bool allowRelative = false,
        double? rootFontSize = null, double? elementFontSize = null)
    {
        if (!TryBorderWidth(value, out var result, allowRelative, rootFontSize, elementFontSize))
            throw new FactsPdfException("FPDF1202",
                "Border width must be a bounded nonnegative print length, scoped em/rem, or thin/medium/thick.", offset);
        return result;
    }
}
