using System.Text;

namespace FactsPDF;

/// <summary>
/// Paints the linear-gradient background of a box over its background colour: the image fills the padding box and,
/// like any repeating background, continues into the border area as the neighbouring tiles.
/// </summary>
internal static class PdfGradients
{
    private const string Number = "0.######";

    /// <summary>The padding box, which positions and sizes the image: distances from the border box, and its size.</summary>
    private readonly record struct Tile(double Left, double Top, double Width, double Height, double Right, double Bottom);

    private static Tile? TileOf(PaintedBox box)
    {
        if (box.Style.Gradient is not { } gradient || box.Width <= 0 || box.Height <= 0) return null;
        // A sliced box shows one part of an image as large as all of its fragments together.
        if (box.OmitLeftEdge || box.OmitRightEdge || !(box.IsFirstFragment && box.IsLastFragment) && !gradient.IsHorizontal)
            throw new FactsPdfException("FPDF1302",
                "A linear-gradient background on a box that spans pages or lines is not supported; keep the box in one piece (break-inside:avoid).", box.SourceOffset);
        double left = box.LeftBorderWidth, right = box.RightBorderWidth, top = box.TopBorderHeight, bottom = box.BottomBorderHeight;
        double width = box.Width - left - right, height = box.Height - top - bottom;
        return width <= 0 || height <= 0 ? null : new(left, top, width, height, right, bottom);
    }

    /// <summary>The mask form a box's gradient needs, or null: its opacity shading and the size of its image.</summary>
    internal static GradientMask? MaskOf(PaintedBox box) =>
        TileOf(box) is { } tile && new LinearGradientPaint(box.Style.Gradient!, tile.Width, tile.Height).Opacity is { } opacity
            ? new(opacity, tile.Width, tile.Height) : null;

    /// <summary>The display commands of a box's gradient: its tiles, and its stops, which every box writes again.</summary>
    internal static int Count(BoxStyle style) => style.Gradient is { } gradient ? Tiles(style, gradient) + gradient.Stops.Length : 0;

    // One tile, or the nine around the border when something shows through it.
    private static int Tiles(BoxStyle style, LinearGradient gradient)
    {
        static bool Covers(BorderEdge edge) => edge.EffectiveWidth <= 0
            || edge is { Pattern: BorderPattern.Solid, Transparent: false } && edge.Color is null or { A: >= 1 };
        return !gradient.Repeat || style.BackgroundClip != BackgroundClip.BorderBox
            || Covers(style.BorderTop) && Covers(style.BorderRight) && Covers(style.BorderBottom) && Covers(style.BorderLeft) ? 1 : 9;
    }

    // clip appends the path of the edge the background is clipped to.
    internal static void Append(StringBuilder output, PaintedBox box, Action<StringBuilder> clip, double pageHeight,
        int maxOutputBytes, ref PdfAlphaStates alpha, PdfImageWriter? images)
    {
        if (TileOf(box) is not { } tile) return;
        var gradient = box.Style.Gradient!;
        var paint = new LinearGradientPaint(gradient, tile.Width, tile.Height);
        if (paint.IsInvisible) return;
        var around = Tiles(box.Style, gradient) > 1 ? 1 : 0;
        if (around > 0 && (Math.Max(tile.Left, tile.Right) > tile.Width || Math.Max(tile.Top, tile.Bottom) > tile.Height))
            throw new FactsPdfException("FPDF1302", "A linear-gradient under a border wider than the padding box is not supported.", box.SourceOffset);
        var shading = alpha.Shading(paint.Colors, maxOutputBytes);
        output.Append("q ");
        clip(output);
        output.Append("W n ");
        for (var row = -around; row <= around; row++)
            for (var column = -around; column <= around; column++)
            {
                if (row < 0 && tile.Top <= 0 || row > 0 && tile.Bottom <= 0 || column < 0 && tile.Left <= 0 || column > 0 && tile.Right <= 0) continue;
                output.Append("q 1 0 0 1 ").AppendInvariant(box.X + tile.Left + column * tile.Width, Number).Append(' ')
                    .AppendInvariant(pageHeight - box.Top - tile.Top - (row + 1) * tile.Height, Number).Append(" cm ");
                // Without repetition the border area shows no image; an opaque border needs no neighbouring tiles.
                if (around > 0 || !gradient.Repeat)
                    output.Append("0 0 ").AppendInvariant(tile.Width, Number).Append(' ').AppendInvariant(tile.Height, Number).Append(" re W n ");
                if (paint.Opacity is { } opacity)
                {
                    if (images is null) throw new InvalidOperationException("A translucent gradient needs the image writer.");
                    output.Append('/').Append(alpha.Mask(images.GradientMask(new(opacity, tile.Width, tile.Height)))).Append(" gs ");
                }
                else alpha.Select(output, paint.Uniform);
                output.Append('/').Append(shading).Append(" sh Q\n");
            }
        output.Append("Q\n");
        if (output.Length > maxOutputBytes)
            throw new FactsPdfException("FPDF1401", "PDF gradient content exceeds MaxOutputBytes.", box.SourceOffset);
    }
}

/// <summary>The opacity of a gradient as the grey levels of a transparency group, the size of the image and its neighbours.</summary>
internal sealed record GradientMask(string Shading, double Width, double Height)
{
    private const string Number = "0.######";

    internal string Form()
    {
        const string content = "/Sh1 sh";
        return new StringBuilder("<< /Type /XObject /Subtype /Form /BBox [").AppendInvariant(-Width, Number).Append(' ').AppendInvariant(-Height, Number)
            .Append(' ').AppendInvariant(2 * Width, Number).Append(' ').AppendInvariant(2 * Height, Number)
            .Append("] /Group << /S /Transparency /CS /DeviceGray >> /Resources << /Shading << /Sh1 ").Append(Shading)
            .Append(" >> >> /Length ").Append(content.Length).Append(" >>\nstream\n").Append(content).Append("\nendstream").ToString();
    }
}
