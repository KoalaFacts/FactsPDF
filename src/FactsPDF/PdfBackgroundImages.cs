using System.Text;

namespace FactsPDF;

/// <summary>How a background image repeats along one axis (background-repeat).</summary>
internal enum BackgroundTiling { Repeat, None, Space, Round }

/// <summary>How a background image takes its size: from background-size lengths, or fitted to the box.</summary>
internal enum BackgroundFit { Lengths, Contain, Cover }

/// <summary>
/// The computed background-image of a url(): the raster image and its background-size (a null length is auto),
/// background-position and background-repeat.
/// </summary>
internal sealed record BackgroundImage(PdfImage Image, BackgroundFit Fit, CssLength? Width, CssLength? Height,
    ObjectAxis X, ObjectAxis Y, BackgroundTiling TilingX, BackgroundTiling TilingY)
{
    internal const double PointsPerPixel = 0.75;

    /// <summary>
    /// The size of one tile for a positioning area (CSS Backgrounds 3, sections 3.8 and 3.9): round makes a whole
    /// number of tiles fit, and an auto size on the other axis follows it to keep the image's shape.
    /// </summary>
    internal (double Width, double Height) TileSize(double areaWidth, double areaHeight)
    {
        var naturalWidth = Image.Width * PointsPerPixel;
        var naturalHeight = Image.Height * PointsPerPixel;
        double width, height;
        if (Fit == BackgroundFit.Lengths)
        {
            double? w = Width?.Resolve(areaWidth), h = Height?.Resolve(areaHeight);
            width = w ?? (h is { } ownHeight ? ownHeight * naturalWidth / naturalHeight : naturalWidth);
            height = h ?? (w is { } ownWidth ? ownWidth * naturalHeight / naturalWidth : naturalHeight);
        }
        else
        {
            var (across, down) = (areaWidth / naturalWidth, areaHeight / naturalHeight);
            var scale = Fit == BackgroundFit.Contain ? Math.Min(across, down) : Math.Max(across, down);
            (width, height) = (naturalWidth * scale, naturalHeight * scale);
        }
        if (!(width > 0 && height > 0)) return (0, 0);
        var lengths = Fit == BackgroundFit.Lengths;
        var (roundX, roundY) = (TilingX == BackgroundTiling.Round, TilingY == BackgroundTiling.Round);
        if (roundX)
        {
            var rounded = Whole(areaWidth, width);
            if (!roundY && lengths && Height is null) height *= rounded / width;
            width = rounded;
        }
        if (roundY)
        {
            var rounded = Whole(areaHeight, height);
            if (!roundX && lengths && Width is null) width *= rounded / height;
            height = rounded;
        }
        return (Floor64(width), Floor64(height));
    }

    private static double Whole(double area, double tile) => area / Math.Max(1, Math.Floor(area / tile + 0.5));

    // Chrome holds the size in 1/64 pixel.
    private static double Floor64(double points) => Math.Floor(points / PointsPerPixel * 64 + 1e-6) / 64 * PointsPerPixel;
}

/// <summary>Paints the url() background image of a box over its background colour and under its border.</summary>
internal static class PdfBackgroundImages
{
    private const string Number = "0.######";
    private const int MaxTiles = 10_000;

    // The tiles along one axis: the first one's start, the distance between two, the length of one and how many.
    private readonly record struct Axis(double Start, double Step, double Length, long Count);

    // clip appends the path of the edge the background is clipped to, whose bounding box is given.
    internal static void Append(StringBuilder output, PaintedBox box, (double X, double Top, double Width, double Height) painted,
        Action<StringBuilder> clip, double pageHeight, int maxOutputBytes, PdfImageWriter? images)
    {
        if (box.Style.BackgroundImage is not { } background || painted.Width <= 0 || painted.Height <= 0) return;
        // A sliced box shows one part of an image placed in all of its fragments together.
        if (box.OmitLeftEdge || box.OmitRightEdge || !(box.IsFirstFragment && box.IsLastFragment))
            throw new FactsPdfException("FPDF1302",
                "A background image on a box that spans pages or lines is not supported; keep the box in one piece (break-inside:avoid).", box.SourceOffset);
        // The image is sized and placed by the padding box.
        var left = box.X + box.LeftBorderWidth;
        var top = box.Top + box.TopBorderHeight;
        var width = box.Width - box.LeftBorderWidth - box.RightBorderWidth;
        var height = box.Height - box.TopBorderHeight - box.BottomBorderHeight;
        if (width <= 0 || height <= 0) return;
        var (tileWidth, tileHeight) = background.TileSize(width, height);
        if (tileWidth <= 0 || tileHeight <= 0) return;
        var x = Tiles(left, width, tileWidth, background.X, background.TilingX, painted.X, painted.X + painted.Width);
        var y = Tiles(top, height, tileHeight, background.Y, background.TilingY, painted.Top, painted.Top + painted.Height);
        if (x.Count == 0 || y.Count == 0) return;
        if (x.Count > MaxTiles || y.Count > MaxTiles || x.Count * y.Count > MaxTiles)
            throw new FactsPdfException("FPDF1401", "A background image repeats more than 10,000 times in one box.", box.SourceOffset);
        if (images is null) throw new InvalidOperationException("A background image needs the image writer.");
        var name = images.Name(background.Image);
        output.Append("q ");
        clip(output);
        output.Append("W n\n");
        for (var row = 0; row < y.Count; row++)
        {
            for (var column = 0; column < x.Count; column++)
                output.Append("q ").AppendInvariant(x.Length, Number).Append(" 0 0 ").AppendInvariant(y.Length, Number).Append(' ')
                    .AppendInvariant(x.Start + column * x.Step, Number).Append(' ')
                    .AppendInvariant(pageHeight - y.Start - row * y.Step - y.Length, Number).Append(" cm /").Append(name).Append(" Do Q\n");
            if (output.Length > maxOutputBytes)
                throw new FactsPdfException("FPDF1401", "PDF background image content exceeds MaxOutputBytes.", box.SourceOffset);
        }
        output.Append("Q\n");
    }

    private static Axis Tiles(double area, double length, double tile, ObjectAxis position, BackgroundTiling tiling,
        double paintStart, double paintEnd)
    {
        var start = area + position.Resolve(length - tile);
        var step = tile;
        if (tiling == BackgroundTiling.Space)
        {
            // Room for one tile or none: it is placed like an image that does not repeat.
            var whole = Math.Floor(length / tile + 1e-6);
            if (whole < 2) tiling = BackgroundTiling.None;
            else (start, step) = (area, (length - tile) / (whole - 1));
        }
        if (tiling == BackgroundTiling.None) return Single(start, tile, paintStart, paintEnd);
        const double tolerance = 1e-6;
        var first = start - Math.Ceiling((start - paintStart) / step - tolerance) * step;
        return new(first, step, tile, (long)Math.Max(0, Math.Min(MaxTiles + 1d, Math.Ceiling((paintEnd - first) / step - tolerance))));
    }

    // Chrome paints the visible part of a single image between whole pixels, stretched to fit them.
    private static Axis Single(double start, double tile, double paintStart, double paintEnd)
    {
        var (from, to) = (Math.Max(start, paintStart), Math.Min(start + tile, paintEnd));
        if (to <= from) return default;
        var snappedFrom = from > start ? from : Pixel(from);
        var snappedTo = to < start + tile ? to : Math.Max(Pixel(to), snappedFrom + BackgroundImage.PointsPerPixel);
        var scale = (snappedTo - snappedFrom) / (to - from);
        return new(snappedFrom - (from - start) * scale, 0, tile * scale, 1);
    }

    private static double Pixel(double points) =>
        Math.Floor(points / BackgroundImage.PointsPerPixel + 0.5 + 1e-6) * BackgroundImage.PointsPerPixel;
}
