namespace FactsPDF;

/// <summary>
/// Chrome paints boxes, images, list markers and overflow clips from whole CSS pixels (Blink's ToPixelSnappedRect):
/// each edge rounds on its own, so boxes that touch in layout still touch on paper. Layout keeps the fractions;
/// only what is painted moves.
/// </summary>
internal static class BoxSnapping
{
    private const double PixelsPerPoint = 4d / 3;
    // Layout sums points, so a whole or half pixel can come out a hair below itself.
    private const double Tolerance = 1e-4;
    // Four layout units (1/64 pixel): anything longer paints at least one pixel.
    private const double Vanishing = 4d / 64;

    /// <summary>Moves what a finished page paints to where Chrome paints it, on whole pixels counted from the origin.</summary>
    internal static void Snap(LayoutPage page, double pageHeight, (double X, double Top) origin = default)
    {
        var boxes = page.PaintBoxes;
        for (var i = 0; i < boxes.Count; i++) boxes[i] = Snap(boxes[i], origin);
        var images = page.Images;
        for (var i = 0; i < images.Count; i++) images[i] = Snap(images[i], origin);
        var discs = page.Discs;
        for (var i = 0; i < discs.Count; i++) discs[i] = Snap(discs[i], pageHeight, origin);
        var clips = page.Clips;
        for (var i = 0; i < clips.Count; i++) clips[i] = Snap(clips[i], origin);
    }

    private static PaintedBox Snap(PaintedBox box, (double X, double Top) origin)
    {
        var (x, width) = Edges(box.X, box.Width, origin.X);
        var (top, height) = Edges(box.Top, box.Height, origin.Top);
        return Same(x, box.X) && Same(top, box.Top) && Same(width, box.Width) && Same(height, box.Height) ? box
            : box with { X = x, Top = top, Width = width, Height = height };
    }

    private static PlacedImage Snap(PlacedImage image, (double X, double Top) origin)
    {
        var (x, width) = Edges(image.X, image.Width, origin.X);
        var (top, height) = Edges(image.Top, image.Height, origin.Top);
        // An inline svg keeps its size and only its origin is whole, and so does an image that object-fit or
        // object-position places inside its box.
        if (image.Vector is { IsImage: false } || image.Placement is not null) (width, height) = (image.Width, image.Height);
        var decoration = image.Decoration;
        if (decoration is not null)
        {
            // The box around the image is relative to it, and snaps on its own.
            var (left, boxWidth) = Edges(image.X + decoration.X, decoration.Width, origin.X);
            var (upper, boxHeight) = Edges(image.Top + decoration.Top, decoration.Height, origin.Top);
            decoration = decoration with { X = left - x, Top = upper - top, Width = boxWidth, Height = boxHeight };
        }
        return image with { X = x, Top = top, Width = width, Height = height, Decoration = decoration };
    }

    // A marker's size is whole pixels already.
    private static PlacedDisc Snap(PlacedDisc disc, double pageHeight, (double X, double Top) origin)
    {
        var left = Round((disc.X - disc.Radius - origin.X) * PixelsPerPoint) / PixelsPerPoint + origin.X;
        var top = Round((pageHeight - disc.Y - disc.Radius - origin.Top) * PixelsPerPoint) / PixelsPerPoint + origin.Top;
        return disc with { X = left + disc.Radius, Y = pageHeight - top - disc.Radius };
    }

    private static ClipRegion Snap(ClipRegion clip, (double X, double Top) origin)
    {
        // A clip-path outline is geometry, not a box.
        if (clip.Outline is not null) return clip;
        var (x, width) = clip.ClipX ? Edges(clip.X, clip.Width, origin.X) : (clip.X, clip.Width);
        var (top, height) = clip.ClipY ? Edges(clip.Top, clip.Height, origin.Top) : (clip.Top, clip.Height);
        return clip with { X = x, Top = top, Width = width, Height = height };
    }

    // The painted start and length of a span whose edges round to whole pixels.
    private static (double Start, double Length) Edges(double start, double length, double origin)
    {
        var first = Round((start - origin) * PixelsPerPoint);
        var last = Round((start + length - origin) * PixelsPerPoint);
        if (last == first && length * PixelsPerPoint > Vanishing) last = first + 1;
        return (first / PixelsPerPoint + origin, (last - first) / PixelsPerPoint);
    }

    private static double Round(double pixels) => Math.Floor(pixels + 0.5 + Tolerance);

    private static bool Same(double a, double b) => Math.Abs(a - b) < 1e-9;
}
