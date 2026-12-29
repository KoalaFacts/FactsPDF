using System.Text;

namespace FactsPDF;

/// <summary>
/// Writes an inline svg or an SVG image into the page content stream as PDF vector operators: a clip to the
/// content box (an outer svg clips its overflow), the viewBox map, then each shape as path
/// construction operators painted with f/f* (fill), S (stroke) or B/B* (fill then stroke, SVG's
/// default paint order) inside its own q/Q with its clip paths and transform.
/// </summary>
internal static class SvgPainter
{
    private const string Matrix = "0.######";
    private const string Coordinate = "0.####";

    internal static void Append(StringBuilder content, SvgGraphic graphic, PlacedImage placed, PdfOptions options,
        ref PdfAlphaStates alpha, PdfImageWriter images)
    {
        var offset = graphic.Shapes.Length > 0 ? graphic.Shapes[0].SourceOffset : -1;
        // object-fit scales and moves the drawing inside the content box, which clips it.
        var (x, top, drawnWidth, drawnHeight) = Drawn(placed);
        content.Append("q ").AppendInvariant(placed.X, Matrix).Append(' ')
            .AppendInvariant(options.PageHeight - placed.Top - placed.Height, Matrix).Append(' ')
            .AppendInvariant(placed.Width, Matrix).Append(' ').AppendInvariant(placed.Height, Matrix).Append(" re W n ");
        AppendMatrix(content, graphic.Placement(x, top, drawnWidth, drawnHeight, options.PageHeight));
        content.Append(" cm\n");
        // The svg's used size in user units (CSS px), which a percentage without a viewBox refers to.
        var (width, height) = (drawnWidth / 0.75, drawnHeight / 0.75);
        foreach (var shape in graphic.Shapes)
        {
            if (!shape.Visible) continue;
            if (shape.Shadow is { } shadow) AppendShadow(content, shape, shadow, Scale(graphic, placed), ref alpha, images);
            if (shape.SplitPaint)
            {
                AppendShape(content, shape, shape.Fill, null, ref alpha, width, height);
                AppendShape(content, shape, null, shape.Stroke, ref alpha, width, height);
            }
            else AppendShape(content, shape, shape.Fill, shape.Stroke, ref alpha, width, height);
            if (content.Length > options.MaxOutputBytes)
                throw new FactsPdfException("FPDF1401", "PDF svg content exceeds MaxOutputBytes.", shape.SourceOffset);
        }
        content.Append("Q\n");
        if (content.Length > options.MaxOutputBytes)
            throw new FactsPdfException("FPDF1401", "PDF svg content exceeds MaxOutputBytes.", offset);
    }

    private static (double X, double Top, double Width, double Height) Drawn(PlacedImage placed) =>
        placed.Placement is { } fit ? PdfImageWriter.Fit(placed, fit) : (placed.X, placed.Top, placed.Width, placed.Height);

    // Points per user unit along a row of the placed drawing.
    private static double Scale(SvgGraphic graphic, PlacedImage placed)
    {
        var (x, top, width, height) = Drawn(placed);
        return graphic.Placement(x, top, width, height, 0).A;
    }

    /// <summary>The blurred shadows a placed drawing paints.</summary>
    internal static IEnumerable<ShadowBlurKey> ShadowKeys(SvgGraphic graphic, PlacedImage placed)
    {
        foreach (var shape in graphic.Shapes)
            if (shape is { Visible: true, Shadow: { } shadow }) yield return shadow.Key(Scale(graphic, placed));
    }

    // The blurred image under the shape, cut by the filter region and the clips around the filtered element.
    private static void AppendShadow(StringBuilder content, SvgShape shape, SvgShapeShadow shadow, double scale,
        ref PdfAlphaStates alpha, PdfImageWriter images)
    {
        var (name, blur) = images.Shadow(shadow.Key(scale));
        alpha.BeginPaint(content, shadow.Color);
        foreach (var (clip, toRoot) in shape.ResolvedClips)
        {
            AppendPath(content, clip.Path, toRoot);
            content.Append(clip.Rule == SvgFillRule.EvenOdd ? " W* n " : " W n ");
        }
        var (x, y, width, height) = shadow.Region;
        content.AppendInvariant(x, Coordinate).Append(' ').AppendInvariant(y, Coordinate).Append(' ')
            .AppendInvariant(width, Coordinate).Append(' ').AppendInvariant(height, Coordinate).Append(" re W n ");
        // User space has y down, so the unit square of the image is turned over.
        var (imageWidth, imageHeight) = (blur.ImageWidth / scale, blur.ImageHeight / scale);
        AppendMatrix(content, new(imageWidth, 0, 0, -imageHeight, shadow.Outline.X + shadow.Dx - blur.ShapeX / scale,
            shadow.Outline.Y + shadow.Dy - blur.ShapeY / scale + imageHeight));
        content.Append(" cm /").Append(name).Append(" Do Q\n");
    }

    // One paint of a shape inside its own q/Q: clips, transform, the constant-alpha state of a
    // translucent paint (fill and stroke share one alpha byte here), colours and the path.
    private static void AppendShape(StringBuilder content, SvgShape shape, Rgb? fill, Rgb? stroke, ref PdfAlphaStates alpha,
        double viewportWidth, double viewportHeight)
    {
        content.Append('q');
        foreach (var (clip, toRoot) in shape.ResolvedClips)
        {
            AppendPath(content, clip.Path, toRoot);
            content.Append(clip.Rule == SvgFillRule.EvenOdd ? " W* n" : " W n");
        }
        if (!shape.Transform.IsIdentity)
        {
            content.Append(' ');
            AppendMatrix(content, shape.Transform);
            content.Append(" cm");
        }
        if ((fill ?? stroke) is { A: < 1 } translucent)
        {
            alpha.Select(content.Append(' '), translucent);
            content.Length--; // Select ends with a space; the next operator writes its own.
        }
        if (fill is { } fillColor) AppendColor(content, fillColor).Append(" rg");
        if (stroke is { } strokeColor)
        {
            AppendColor(content, strokeColor).Append(" RG ").AppendInvariant(shape.StrokeWidth, Coordinate).Append(" w");
            if (shape.LineCap != 0) content.Append(' ').Append(shape.LineCap).Append(" J");
            if (shape.LineJoin != 0) content.Append(' ').Append(shape.LineJoin).Append(" j");
            content.Append(' ').AppendInvariant(shape.MiterLimit, Coordinate).Append(" M");
        }
        AppendPath(content, shape.SizedPath?.Invoke(viewportWidth, viewportHeight) ?? shape.Path, SvgMatrix.Identity);
        var evenOdd = shape.FillRule == SvgFillRule.EvenOdd;
        content.Append(fill is null ? " S" : stroke is null ? evenOdd ? " f*" : " f" : evenOdd ? " B*" : " B");
        content.Append(" Q\n");
    }

    private static void AppendMatrix(StringBuilder content, SvgMatrix m) =>
        content.AppendInvariant(m.A, Matrix).Append(' ').AppendInvariant(m.B, Matrix).Append(' ')
            .AppendInvariant(m.C, Matrix).Append(' ').AppendInvariant(m.D, Matrix).Append(' ')
            .AppendInvariant(m.E, Matrix).Append(' ').AppendInvariant(m.F, Matrix);

    private static StringBuilder AppendColor(StringBuilder content, Rgb color) =>
        content.Append(' ').AppendInvariant(color.R, Coordinate).Append(' ').AppendInvariant(color.G, Coordinate)
            .Append(' ').AppendInvariant(color.B, Coordinate);

    // Path construction operators; the map places clip geometry in the outer svg's user space.
    private static void AppendPath(StringBuilder content, SvgSegment[] path, SvgMatrix map)
    {
        foreach (var segment in path)
        {
            switch (segment.Kind)
            {
                case SvgSegmentKind.Move:
                    Point(content, map, segment.X, segment.Y).Append(" m");
                    break;
                case SvgSegmentKind.Line:
                    Point(content, map, segment.X, segment.Y).Append(" l");
                    break;
                case SvgSegmentKind.Cubic:
                    Point(content, map, segment.X1, segment.Y1);
                    Point(content, map, segment.X2, segment.Y2);
                    Point(content, map, segment.X, segment.Y).Append(" c");
                    break;
                default:
                    content.Append(" h");
                    break;
            }
        }
    }

    private static StringBuilder Point(StringBuilder content, SvgMatrix map, double x, double y)
    {
        var (px, py) = map.Apply(x, y);
        return content.Append(' ').AppendInvariant(px, Coordinate).Append(' ').AppendInvariant(py, Coordinate);
    }
}
