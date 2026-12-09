using System.Globalization;
using System.Text;

namespace FactsPDF;

/// <summary>
/// HTML dimension attributes as presentational hints. Leading ASCII white space is followed by
/// digits and an optional fraction. Chromium recognizes a directly following percent sign or
/// legacy relative marker, and ignores other suffixes. A value that does not start with a digit
/// is ignored as a whole.
/// </summary>
internal static class HtmlPresentationalHints
{
    /// <summary>Whether the element maps a width attribute to CSS width.</summary>
    internal static bool Width(string element) => element is "img" or "video" or "iframe" or "table" or "td" or "th" or "col" or "colgroup";

    /// <summary>Whether the element maps a height attribute to CSS height. Table, row and cell heights have
    /// no CSS equivalent here (height applies to panels and images), so their attribute stays unsupported.</summary>
    internal static bool Height(string element) => element is "img" or "video" or "iframe";

    /// <summary>The CSS length or percentage the attribute value stands for (such as 100px or 50%), or
    /// null when HTML ignores the value.</summary>
    internal static string? Dimension(string value, bool absoluteOnly = false)
    {
        var i = 0;
        while (i < value.Length && HtmlTokens.Space(value[i])) i++;
        var start = i;
        while (i < value.Length && char.IsAsciiDigit(value[i])) i++;
        if (i == start) return null;
        var end = i;
        if (i < value.Length && value[i] == '.'
            && (absoluteOnly || (i + 1 < value.Length && char.IsAsciiDigit(value[i + 1]))))
        {
            i++;
            while (i < value.Length && char.IsAsciiDigit(value[i])) i++;
            end = i;
        }
        if (absoluteOnly)
        {
            if (i < value.Length && value[i] is '%' or '*') return null;
            if (!double.TryParse(value.AsSpan(start, end - start), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var pixels))
                return null;
            // Chromium tolerates near-integer rounding error before converting spacing to a signed short.
            // An out-of-range value computes to zero.
            pixels += 0.01;
            var wholePixels = pixels > TableSpacing.MaxPixels ? 0 : (int)pixels;
            return wholePixels.ToString(CultureInfo.InvariantCulture) + "px";
        }
        var number = new StringBuilder(value, start, end - start, end - start);
        return number.Append(i < value.Length && value[i] == '%' ? "%" : "px").ToString();
    }

    /// <summary>The hint declaration for one attribute, or null when its value is ignored.</summary>
    internal static CssDeclaration? Declaration(CssProperty property, string attribute, string value, int offset)
        => Dimension(value) is { } css ? CssDeclaration.Create(property, attribute, css, false, 0, offset) : null;

    internal static CssDeclaration? CellSpacing(string value, int offset)
        => Dimension(value, absoluteOnly: true) is { } css
            ? CssDeclaration.Create(CssProperty.BorderSpacing, "cellspacing", css, false, 0, offset)
            : null;
}
