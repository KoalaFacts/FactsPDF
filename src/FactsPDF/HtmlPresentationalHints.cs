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
    internal static bool Width(string element) => element is "img" or "video" or "iframe" or "table" or "td" or "th" or "col" or "colgroup" or "hr";

    /// <summary>Whether the element maps a height attribute to CSS height: an embedded image or frame, and a
    /// table, row or cell, where it is a minimum height.</summary>
    internal static bool Height(string element) => element is "img" or "video" or "iframe" or "table" or "tr" or "td" or "th";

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

    /// <summary>The cellpadding attribute on table maps to padding on every td and th, below author CSS.</summary>
    internal static CssDeclaration[]? CellPadding(string value, int offset)
    {
        if (Dimension(value, absoluteOnly: true) is not { } padding) return null;
        return
        [
            CssDeclaration.Create(CssProperty.PaddingTop, "padding-top", padding, false, 0, offset),
            CssDeclaration.Create(CssProperty.PaddingRight, "padding-right", padding, false, 0, offset),
            CssDeclaration.Create(CssProperty.PaddingBottom, "padding-bottom", padding, false, 0, offset),
            CssDeclaration.Create(CssProperty.PaddingLeft, "padding-left", padding, false, 0, offset),
        ];
    }

    internal static CssDeclaration? CellSpacing(string value, int offset)
        => Dimension(value, absoluteOnly: true) is { } css
            ? CssDeclaration.Create(CssProperty.BorderSpacing, "cellspacing", css, false, 0, offset)
            : null;

    /// <summary>The CSS colour a legacy HTML colour attribute (bgcolor, text) stands for, or null when
    /// the value is not a named colour or #rgb/#rrggbb.</summary>
    internal static string? LegacyColor(string value)
    {
        var colour = value.Trim();
        if (colour.Length == 0) return null;
        if (colour[0] == '#')
        {
            if (colour.Length is not (4 or 7)) return null;
            foreach (var ch in colour.AsSpan(1))
                if (!char.IsAsciiHexDigit(ch)) return null;
            return colour.ToLowerInvariant();
        }
        if (CssNamedColors.Hex(colour.ToLowerInvariant()) is { } named) return named;
        // Chromium also accepts quirky non-hex legacy colour strings: up to three characters are
        // treated as one hex nibble per component, and four to six characters as pairs of nibbles
        // (an invalid nibble is zero). The generated text="compat" fixture relies on this (#c000a0).
        if (colour.Length <= 3)
        {
            var r = Nibble(colour[0]);
            var g = colour.Length > 1 ? Nibble(colour[1]) : 0;
            var b = colour.Length > 2 ? Nibble(colour[2]) : 0;
            return $"#{r:x2}{g:x2}{b:x2}";
        }
        if (colour.Length <= 6)
        {
            var r = (Nibble(colour[0]) << 4) | Nibble(colour[1]);
            var g = colour.Length > 3 ? (Nibble(colour[2]) << 4) | Nibble(colour[3]) : 0;
            var b = colour.Length > 5 ? (Nibble(colour[4]) << 4) | Nibble(colour[5]) : 0;
            return $"#{r:x2}{g:x2}{b:x2}";
        }
        return null;

        static int Nibble(char ch) => ch switch
        {
            >= '0' and <= '9' => ch - '0',
            >= 'a' and <= 'f' => ch - 'a' + 10,
            >= 'A' and <= 'F' => ch - 'A' + 10,
            _ => 0
        };
    }

    /// <summary>A presentational colour hint below every author declaration, or null when HTML ignores the value.</summary>
    internal static CssDeclaration? Colour(CssProperty property, string value, int offset)
        => LegacyColor(value) is { } css ? CssDeclaration.Create(property, property == CssProperty.Color ? "color" : "background-color", css, false, 0, offset) : null;

    /// <summary>The legacy align attribute maps to text-align on block text containers, rows and cells; other
    /// values and elements are ignored by HTML's presentational hint rules (or rejected by the reader). On all but
    /// headings the sides and center also place the blocks inside, as Chrome's -webkit- keywords do.</summary>
    internal static CssDeclaration? Align(string element, string value, int offset)
    {
        var keyword = value.ToLowerInvariant();
        if (keyword == "middle") keyword = "center";
        if (element[0] != 'h' && keyword is "left" or "right" or "center")
            return CssDeclaration.Create(CssProperty.TextAlign, "text-align", "-webkit-" + keyword, false, 0, offset);
        return keyword is "left" or "right" or "center" or "justify" or "start" or "end"
            ? CssDeclaration.Create(CssProperty.TextAlign, "text-align", keyword, false, 0, offset) : null;
    }

    /// <summary>The align attribute on img, as Chrome maps it: left and right float the image and align it to
    /// the top; the other values place it on its line. Null when the value changes nothing (bottom, which is
    /// the baseline, or a word Chrome does not know).</summary>
    internal static CssDeclaration[]? ImageAlign(string value, int offset)
    {
        static CssDeclaration Vertical(string keyword, int offset) => CssDeclaration.Create(CssProperty.VerticalAlign, "vertical-align", keyword, false, 0, offset);
        var keyword = value.ToLowerInvariant();
        return keyword switch
        {
            "left" or "right" => [CssDeclaration.Create(CssProperty.Float, "float", keyword, false, 0, offset), Vertical("top", offset)],
            "top" => [Vertical("top", offset)],
            "absmiddle" or "abscenter" => [Vertical("middle", offset)],
            "middle" or "center" => [Vertical("-webkit-baseline-middle", offset)],
            "absbottom" => [Vertical("bottom", offset)],
            "texttop" => [Vertical("text-top", offset)],
            _ => null,
        };
    }


    internal static CssDeclaration[] AlignMargins(string value, int offset)
    {
        bool left = value.Equals("left", StringComparison.OrdinalIgnoreCase), right = value.Equals("right", StringComparison.OrdinalIgnoreCase);
        return
        [
            CssDeclaration.Create(CssProperty.MarginLeft, "margin-left", left ? "0" : "auto", false, 0, offset),
            CssDeclaration.Create(CssProperty.MarginRight, "margin-right", right ? "0" : "auto", false, 0, offset)
        ];
    }

    /// <summary>The border attribute on img maps to solid N-pixel borders in the current text colour.
    /// Null when the value is ignored; a zero width still declares a solid zero border.</summary>
    internal static CssDeclaration[]? Border(string value, int offset)
    {
        if (Dimension(value, absoluteOnly: true) is not { } css) return null;
        var width = css.EndsWith("px", StringComparison.Ordinal) ? css : css + "px";
        return Borders(width, "solid", offset);
    }

    /// <summary>The border attribute on table, as Chrome reads it: the digits it starts with are the
    /// width in pixels, and a value without any (empty, a word, a negative number) is 1.</summary>
    internal static int TableBorder(string value)
    {
        var text = value.AsSpan().Trim();
        var digits = 0;
        while (digits < text.Length && digits < 9 && char.IsAsciiDigit(text[digits])) digits++;
        return digits == 0 ? 1 : int.Parse(text[..digits], System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Borders of one width and style in the current text colour on all four sides, below author CSS.</summary>
    internal static CssDeclaration[] Borders(string width, string style, int offset)
    {
        return
        [
            CssDeclaration.Create(CssProperty.BorderTopWidth, "border-top-width", width, false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderRightWidth, "border-right-width", width, false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderBottomWidth, "border-bottom-width", width, false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderLeftWidth, "border-left-width", width, false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderTopStyle, "border-top-style", style, false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderRightStyle, "border-right-style", style, false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderBottomStyle, "border-bottom-style", style, false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderLeftStyle, "border-left-style", style, false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderTopColor, "border-top-color", "currentcolor", false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderRightColor, "border-right-color", "currentcolor", false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderBottomColor, "border-bottom-color", "currentcolor", false, 0, offset),
            CssDeclaration.Create(CssProperty.BorderLeftColor, "border-left-color", "currentcolor", false, 0, offset),
        ];
    }

    /// <summary>
    /// The border colours of a table or cell as Chrome paints them. A cell of a table with a border
    /// attribute inherits its border colour (from its row, its row group or the table), and a colour left at
    /// currentcolor on a groove, ridge, inset or outset side is the text colour: the light grey Chrome
    /// shades such a side with on other boxes is not used on tables and cells.
    /// </summary>
    internal static BoxStyle TableBorderInk(BoxStyle box, Rgb textColor, BoxStyle[]? inherited)
    {
        BorderEdge Ink(BorderEdge edge, Func<BoxStyle, BorderEdge> side)
        {
            if (edge.Color is not null || edge.Transparent) return edge;
            if (inherited is not null)
                foreach (var source in inherited)
                    if (side(source).Color is { } colour) return edge with { Color = colour };
            return edge.Pattern is BorderPattern.Groove or BorderPattern.Ridge or BorderPattern.Inset or BorderPattern.Outset
                ? edge with { Color = textColor } : edge;
        }
        BorderEdge top = Ink(box.BorderTop, b => b.BorderTop), right = Ink(box.BorderRight, b => b.BorderRight),
            bottom = Ink(box.BorderBottom, b => b.BorderBottom), left = Ink(box.BorderLeft, b => b.BorderLeft);
        return top == box.BorderTop && right == box.BorderRight && bottom == box.BorderBottom && left == box.BorderLeft
            ? box : box with { BorderTop = top, BorderRight = right, BorderBottom = bottom, BorderLeft = left };
    }
}
