namespace FactsPDF;

/// <summary>
/// border-spacing, caption-side and empty-cells: the inherited table properties, packed into
/// <see cref="TextStyle.TableBits"/> so a style allocated per element grows by one word only.
/// </summary>
/// <remarks>
/// Chrome stores border-spacing as whole CSS pixels: a computed length is truncated to an integer
/// pixel count (2.5px gives 2px, 0.7pt gives 0, 0.5em at 10pt gives 6px; chrome-ref c12
/// spacing-fraction and spacing-units), so the horizontal and vertical spacing are kept as pixel
/// counts of up to <see cref="MaxPixels"/> (15 bits each). Bit 15 is caption-side:bottom and bit 31
/// empty-cells:hide.
/// </remarks>
internal static class TableSpacing
{
    internal const int MaxPixels = 0x7FFF;
    private const uint HorizontalMask = 0x7FFF;
    private const uint VerticalMask = 0x7FFF_0000;
    internal const uint SpacingMask = HorizontalMask | VerticalMask;
    internal const uint CaptionBottomBit = 0x8000;
    internal const uint HideEmptyCellsBit = 0x8000_0000;

    /// <summary>The bits of the user-agent <c>table{border-spacing:2px}</c>.</summary>
    internal static uint Pack(int horizontalPixels, int verticalPixels)
        => (uint)horizontalPixels | (uint)verticalPixels << 16;

    internal static double Horizontal(TextStyle style) => (style.TableBits & HorizontalMask) * 0.75;
    internal static double Vertical(TextStyle style) => ((style.TableBits & VerticalMask) >> 16) * 0.75;

    /// <summary>The horizontal spacing a table's columns are separated by, in points; 0 in the collapsing border model.</summary>
    internal static double Horizontal(TableNode table) => table.Style.CollapseBorders ? 0 : Horizontal(table.Style);

    /// <summary>The vertical spacing between a table's rows, in points; 0 in the collapsing border model.</summary>
    internal static double Vertical(TableNode table) => table.Style.CollapseBorders ? 0 : Vertical(table.Style);

    internal static bool CaptionBottom(TextStyle style) => (style.TableBits & CaptionBottomBit) != 0;
    internal static bool HideEmptyCells(TextStyle style) => (style.TableBits & HideEmptyCellsBit) != 0;

    /// <summary>The spacing bits of a border-spacing value: one or two non-negative lengths (horizontal, then vertical).</summary>
    internal static uint Parse(string value, int offset, double rootFontSize, double fontSize)
    {
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length is < 1 or > 2)
            throw new FactsPdfException("FPDF1202", "border-spacing takes one or two non-negative lengths.", offset);
        var horizontal = Pixels(parts[0], offset, rootFontSize, fontSize);
        var vertical = parts.Length == 2 ? Pixels(parts[1], offset, rootFontSize, fontSize) : horizontal;
        return Pack(horizontal, vertical);
    }

    private static int Pixels(string term, int offset, double rootFontSize, double fontSize)
    {
        var length = CssBoxValues.Length(term, offset, rootFontSize, allowRem: true, elementFontSize: fontSize, allowEm: true);
        if (length.IsPercent || !double.IsFinite(length.Value) || length.Value < 0)
            throw new FactsPdfException("FPDF1202", "border-spacing takes one or two non-negative lengths (no percentages).", offset);
        // Whole CSS pixels, truncated as Chrome does; the small tolerance keeps 1.5pt (2px) exact.
        var pixels = Math.Floor(length.Value / 0.75 + 1e-9);
        if (pixels > MaxPixels)
            throw new FactsPdfException("FPDF1202", $"border-spacing above {MaxPixels}px is not supported.", offset);
        return (int)pixels;
    }

    /// <summary>Validates one border-spacing term while parsing a stylesheet (em and rem are resolved per element).</summary>
    internal static void ValidateTerm(string term, int offset)
    {
        var length = CssBoxValues.Length(term, offset, allowRem: true, allowEm: true);
        if (length.IsPercent || length.Value < 0)
            throw new FactsPdfException("FPDF1202", "border-spacing takes one or two non-negative lengths (no percentages).", offset);
    }
}
