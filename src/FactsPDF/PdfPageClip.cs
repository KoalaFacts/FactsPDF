using System.Text;

namespace FactsPDF;

/// <summary>
/// Cuts boxes and images at the page area: Chrome prints none of the page's content in the margins, such as the
/// shadow, outline or negative margin of a box at the edge. The clip is written only around content that spills.
/// The page's own backdrops (canvas, page background and page outline) are not cut. Text is not cut either:
/// words outside the area stay readable, where Chrome loses them.
/// </summary>
internal readonly struct PdfPageClip
{
    private const string Number = "0.######";
    private const double Tolerance = 0.001;
    // The blur of a shadow fades out within three standard deviations, each half the blur radius.
    private const double BlurReach = 1.5;
    private const int LastBackdropOrder = int.MinValue + 1;

    private readonly double left, top, right, bottom, pageHeight;
    // Where paint starts to need the clip: never at an edge of the area that the paper itself cuts.
    private readonly double lastX, lastY;

    private PdfPageClip(PdfOptions options)
    {
        left = options.MarginLeft + (options.RightToLeft ? options.AreaRounding.Width : 0);
        top = options.MarginTop;
        right = options.MarginLeft + options.ContentWidth - (options.RightToLeft ? 0 : options.AreaRounding.Width);
        bottom = top + options.ContentHeight - options.AreaRounding.Height;
        pageHeight = options.PageHeight;
        lastX = right > options.PageWidth - Tolerance ? double.PositiveInfinity : right + Tolerance;
        lastY = bottom > pageHeight - Tolerance ? double.PositiveInfinity : bottom + Tolerance;
    }

    /// <summary>The clip the boxes need, or null when they all paint inside the area.</summary>
    internal static PdfPageClip? For(IReadOnlyList<PaintedBox> boxes, PdfOptions options)
    {
        var clip = new PdfPageClip(options);
        foreach (var box in boxes)
            if (!IsBackdrop(box) && clip.IsSpilledBy(box, 0, 0)) return clip;
        return null;
    }

    /// <summary>The clip the images and inline boxes need, or null when they all paint inside the area.</summary>
    internal static PdfPageClip? For(IReadOnlyList<PlacedImage> images, PdfOptions options)
    {
        var clip = new PdfPageClip(options);
        foreach (var image in images)
            if (clip.IsSpilledBy(image.X, image.Top, image.Width, image.Height)
                || image.Decoration is { } decoration && clip.IsSpilledBy(decoration, image.X, image.Top)) return clip;
        return null;
    }

    internal static bool IsBackdrop(PaintedBox box) => box.Order <= LastBackdropOrder;

    internal void Open(StringBuilder output) => output.Append("q ")
        .AppendInvariant(left, Number).Append(' ').AppendInvariant(pageHeight - bottom, Number).Append(' ')
        .AppendInvariant(right - left, Number).Append(' ').AppendInvariant(bottom - top, Number).Append(" re W n\n");

    internal static void Close(StringBuilder output) => output.Append("Q\n");

    private bool IsSpilledBy(PaintedBox box, double originX, double originTop)
    {
        var x = originX + box.X;
        var y = originTop + box.Top;
        if (IsSpilledBy(x, y, box.Width, box.Height)) return true;
        if (box.Width <= 0 || box.Height <= 0) return false;
        if (box.Style.Outline.EffectiveWidth is > 0 and var thickness)
        {
            var (growX, growY) = BorderBands.OutlineOffsets(box.Style, box.Width, box.Height);
            growX += thickness;
            growY += thickness;
            if (IsSpilledBy(x - growX, y - growY, box.Width + 2 * growX, box.Height + 2 * growY)) return true;
        }
        foreach (var shadow in box.Style.Effects.Shadows ?? [])
        {
            if (shadow.Inset) continue;
            var grow = shadow.Spread + BlurReach * shadow.Blur;
            if (IsSpilledBy(x + shadow.X - grow, y + shadow.Y - grow, box.Width + 2 * grow, box.Height + 2 * grow)) return true;
        }
        return false;
    }

    private bool IsSpilledBy(double x, double y, double width, double height) => width >= 0 && height >= 0
        && (x < left - Tolerance || y < top - Tolerance || x + width > lastX || y + height > lastY);
}
