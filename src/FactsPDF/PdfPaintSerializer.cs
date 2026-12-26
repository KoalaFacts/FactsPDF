using System.Globalization;
using System.Text;

namespace FactsPDF;

/// <summary>
/// Shared ASCII/Unicode PDF painter. Legacy solid borders are filled
/// rectangles; bounded dashed/dotted borders are measured PDF strokes; a box with a double,
/// groove, ridge, inset or outset side paints every side as mitred filled bands (BorderBands).
/// All boxes are painted before text.
/// Coordinates are PDF points; layout's top-origin becomes PDF bottom-origin.
/// </summary>
internal static class PdfPaintSerializer
{
    private static readonly TextDecoration[] DecorationOrder =
        [TextDecoration.Underline, TextDecoration.LineThrough, TextDecoration.Overline, TextDecoration.GrammarError, TextDecoration.SpellingError];
    internal static void AppendDiscs(StringBuilder output, IReadOnlyList<PlacedDisc> discs,
        int maxOutputBytes, CancellationToken cancellation, ref PdfAlphaStates alpha, PdfClipping? clipping = null)
    {
        var discIndex = 0;
        foreach (var disc in discs)
        {
            clipping?.Enter(output, discIndex++);
            cancellation.ThrowIfCancellationRequested();
            AppendDisc(output, disc, maxOutputBytes, ref alpha);
        }
        clipping?.Finish(output);
    }

    /// <summary>Appends one list marker disc, circle or square (nothing for an invisible one).</summary>
    internal static void AppendDisc(StringBuilder output, PlacedDisc disc, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        {
            var x = disc.X; var y = disc.Y; var r = disc.Radius;
            if (!double.IsFinite(x + y + r) || r <= 0)
                throw new InvalidOperationException("Invalid list disc geometry.");
            // Every vector marker consumes exactly one retained paint command.
            // Keep the legacy disc byte path identical for unstyled reports.
            var color = disc.Color;
            if (color.IsInvisible) return;
            if (disc.Kind == ListMarkerKind.Square)
            {
                alpha.BeginPaint(output, color).AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ').AppendInvariant(color.B, Number).Append(" rg ").AppendInvariant(x - r, Number).Append(' ').AppendInvariant(y - r, Number).Append(' ').AppendInvariant(2 * r, Number).Append(' ').AppendInvariant(2 * r, Number).Append(" re f Q\n");
            }
            else
            {
                if (disc.Kind is not (ListMarkerKind.Disc or ListMarkerKind.Circle))
                    throw new InvalidOperationException("Invalid vector list marker kind.");
                // A stroked outline, not a white fill: the open centre leaves
                // existing painted backgrounds visible. As Blink draws it, the
                // 1px (0.75pt) stroke is centred on the symbol square's inscribed circle.
                var hollow = disc.Kind == ListMarkerKind.Circle;
                var radius = r;
                var k = radius * 0.5522847498307936;
                if (hollow)
                    alpha.BeginPaint(output, color).AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ').AppendInvariant(color.B, Number).Append(" RG 0.75 w ").AppendInvariant(x + radius, Number).Append(' ').AppendInvariant(y, Number).Append(" m ");
                else
                    alpha.BeginPaint(output, color).AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ').AppendInvariant(color.B, Number).Append(" rg ").AppendInvariant(x + r, Number).Append(' ').AppendInvariant(y, Number).Append(" m ");
                output.AppendInvariant(x + radius, Number).Append(' ').AppendInvariant(y + k, Number).Append(' ').AppendInvariant(x + k, Number).Append(' ').AppendInvariant(y + radius, Number).Append(' ').AppendInvariant(x, Number).Append(' ').AppendInvariant(y + radius, Number).Append(" c ");
                output.AppendInvariant(x - k, Number).Append(' ').AppendInvariant(y + radius, Number).Append(' ').AppendInvariant(x - radius, Number).Append(' ').AppendInvariant(y + k, Number).Append(' ').AppendInvariant(x - radius, Number).Append(' ').AppendInvariant(y, Number).Append(" c ");
                output.AppendInvariant(x - radius, Number).Append(' ').AppendInvariant(y - k, Number).Append(' ').AppendInvariant(x - k, Number).Append(' ').AppendInvariant(y - radius, Number).Append(' ').AppendInvariant(x, Number).Append(' ').AppendInvariant(y - radius, Number).Append(" c ");
                output.AppendInvariant(x + k, Number).Append(' ').AppendInvariant(y - radius, Number).Append(' ').AppendInvariant(x + radius, Number).Append(' ').AppendInvariant(y - k, Number).Append(' ').AppendInvariant(x + radius, Number).Append(' ').AppendInvariant(y, Number).Append(" c");
                output.Append(hollow ? " S Q\n" : " f Q\n");
            }
            if (output.Length > maxOutputBytes)
                throw new FactsPdfException("FPDF1401", "PDF content exceeds MaxOutputBytes.", disc.SourceOffset);
        }
    }

    /// <summary>How far a text background reaches above and (negative) below the baseline, in points.</summary>
    internal static (double Ascent, double Descent) TextBackgroundExtent(PlacedText run, ChromePlatform platform)
    {
        var size = run.Style.FontSize;
        if (run.Font is null) return (0.8 * size, -0.2 * size);
        var (ascent, descent, _) = run.Font.VerticalMetrics(platform, size / 0.75);
        return (ascent * 0.75, -descent * 0.75);
    }

    /// <summary>Whether <see cref="AppendTextDecoration"/> paints anything for the run.</summary>
    internal static bool HasTextDecoration(PlacedText run) => run.Style.Decoration != TextDecoration.None && run.Width > 0 &&
        !(run.Style.DecorationColor ?? run.Style.Color).IsInvisible;

    /// <summary>
    /// The centre above the baseline and the thickness, in points, of the decoration line Chrome prints for an
    /// embedded face. Measured from Chrome PDF output (8 to 40px, three faces, automatic and explicit thickness):
    /// lines are whole CSS pixels; the automatic thickness is a tenth of the font size, at least 1px; an underline
    /// starts half its thickness (at least 1px) below the baseline, a line-through is centred on a third of the
    /// rounded ascent, and an overline sits on top of the rounded ascent. The automatic thickness follows
    /// <paramref name="autoSize"/>, the font size of the element that declared the line.
    /// </summary>
    internal static (double Centre, double Thickness) ChromeDecoration(TextDecoration line, double size, double ascent, double? explicitThickness, double autoSize)
    {
        const double pixel = 0.75;
        const double tolerance = 1e-6;
        var pixels = size / pixel;
        var ascentPixels = Math.Round(ascent * pixels, MidpointRounding.AwayFromZero);
        var linePixels = explicitThickness is { } given ? Math.Max(1, Math.Round(given / pixel, MidpointRounding.AwayFromZero)) : Math.Max(1, autoSize / pixel / 10);
        var painted = explicitThickness / pixel ?? Math.Floor(linePixels + tolerance);
        var top = line switch
        {
            TextDecoration.Underline => -Math.Max(1, Math.Ceiling(linePixels / 2 - tolerance)),
            TextDecoration.LineThrough => Math.Ceiling(ascentPixels / 3 + linePixels / 2 - 0.5 - tolerance),
            TextDecoration.Overline => ascentPixels + Math.Floor(linePixels + tolerance),
            _ => throw new InvalidOperationException("Unsupported text decoration.")
        };
        return ((top - painted / 2) * pixel, painted * pixel);
    }

    // Decorations follow the already wrapped, font-resolved glyph advances.
    // One painted path per selected line is emitted for each measured run,
    // keeping Courier and embedded TrueType geometry consistent.
    internal static void AppendTextDecoration(StringBuilder output, PlacedText run, ChromePlatform platform,
        int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        if (!HasTextDecoration(run)) return;
        var size = run.Style.FontSize;
        var font = run.Font;
        foreach (var line in DecorationOrder)
        {
            if ((run.Style.Decoration & line) == TextDecoration.None) continue;
            if (line is TextDecoration.GrammarError or TextDecoration.SpellingError)
            {
                AppendErrorWave(output, run, line == TextDecoration.SpellingError, maxOutputBytes, ref alpha);
                continue;
            }
            var autoSize = run.Style.DecorationThickness is < 0 and var declared ? -declared : size;
            var explicitThickness = run.Style.DecorationThickness is < 0 ? null : run.Style.DecorationThickness;
            // Built-in PDF core fonts have no face metrics and keep calibrated fallbacks.
            var (centre, thickness) = font is null
                ? (line switch
                {
                    TextDecoration.Underline => -0.05 * size,
                    TextDecoration.LineThrough => 0.395 * size,
                    TextDecoration.Overline => 0.905 * size,
                    _ => throw new InvalidOperationException("Unsupported text decoration.")
                }, explicitThickness ?? Math.Max(0.3, autoSize * 0.06))
                : ChromeDecoration(line, size, font.VerticalMetrics(platform, size / 0.75).Ascent * 0.75 / size, explicitThickness, autoSize);
            if (line == TextDecoration.Underline && run.Style.UnderlineOffset is { } offset) centre = -offset;
            centre += run.Baseline;
            var y = centre - thickness / 2;
            if (!double.IsFinite(run.X + y + run.Width + thickness) || run.Width < 0)
                throw new InvalidOperationException("Invalid text decoration geometry.");
            var c = run.Style.DecorationColor ?? run.Style.Color;
            if (run.Style.DecorationPattern == TextDecorationPattern.Solid)
            {
                // Keep the legacy opaque rectangle path byte-for-byte identical
                // when neither new paint longhand is supplied.
                alpha.BeginPaint(output, c).AppendInvariant(c.R, Number).Append(' ').AppendInvariant(c.G, Number).Append(' ')
                    .AppendInvariant(c.B, Number).Append(" rg ").AppendInvariant(run.X, Number).Append(' ').AppendInvariant(y, Number)
                    .Append(' ').AppendInvariant(run.Width, Number).Append(' ').AppendInvariant(thickness, Number)
                    .Append(" re f Q\n");
            }
            else
            {
                // A single PDF stroked path is charged as one decoration command.
                // Clip the dash marks/round caps inside the measured glyph advance:
                // no extension into neighbouring cells or outside the PDF panel.
                if (run.Width < 0.001)
                    throw new FactsPdfException("FPDF1302", "Text decoration is too short to paint.", run.SourceOffset);
                alpha.BeginPaint(output, c).AppendInvariant(c.R, Number).Append(' ').AppendInvariant(c.G, Number).Append(' ')
                    .AppendInvariant(c.B, Number).Append(" RG ").AppendInvariant(thickness, Number).Append(" w ");
                if (run.Style.DecorationPattern == TextDecorationPattern.Dashed)
                    output.Append('[').AppendInvariant(3 * thickness, Number).Append(' ')
                        .AppendInvariant(3 * thickness, Number).Append("] 0 d ");
                else if (run.Style.DecorationPattern == TextDecorationPattern.Dotted)
                    output.Append("1 J [0.001 ").AppendInvariant(2 * thickness, Number).Append("] 0 d ");
                else
                    throw new InvalidOperationException("Unsupported text decoration stroke.");
                output.AppendInvariant(run.X, Number).Append(' ').AppendInvariant(y, Number).Append(' ')
                    .AppendInvariant(run.Width, Number).Append(' ').AppendInvariant(thickness, Number)
                    .Append(" re W n ").AppendInvariant(run.X, Number).Append(' ').AppendInvariant(centre, Number)
                    .Append(" m ").AppendInvariant(run.X + run.Width, Number).Append(' ').AppendInvariant(centre, Number)
                    .Append(" l S Q\n");
            }
            if (output.Length > maxOutputBytes)
                throw new FactsPdfException("FPDF1401", "PDF text decoration exceeds MaxOutputBytes.", run.SourceOffset);
        }

    }

    // Chrome prints spelling and grammar markers as a thin light-grey wavy stroke under each run,
    // independent of the author text colour. The wave has a 5pt period and a 1.25pt amplitude.
    private static void AppendErrorWave(StringBuilder output, PlacedText run, bool spelling, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        var size = run.Style.FontSize;
        var thickness = Math.Max(0.45, 0.045 * size);
        var centre = run.Baseline - 0.175 * size;
        var period = Math.Max(4.2, 0.42 * size);
        var amplitude = 0.105 * size;
        // Grammar markers are light grey; spelling markers are pure red in Chrome's print output.
        var color = spelling ? new Rgb(1, 0, 0) : new Rgb(0.7529411764705882, 0.7529411764705882, 0.7529411764705882);
        var right = run.X + run.Width;
        var x = run.X;
        alpha.BeginPaint(output, color).AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ')
            .AppendInvariant(color.B, Number).Append(" RG ").AppendInvariant(thickness, Number).Append(" w 1 J 1 j ")
            .AppendInvariant(run.X, Number).Append(' ').AppendInvariant(centre - amplitude - thickness, Number).Append(' ')
            .AppendInvariant(run.Width, Number).Append(' ').AppendInvariant(2 * amplitude + 2 * thickness, Number).Append(" re W n ")
            .AppendInvariant(x, Number).Append(' ').AppendInvariant(centre, Number).Append(" m ");
        var sign = 1;
        while (x < right + period)
        {
            var half = period / 2;
            output.AppendInvariant(x + half / 3, Number).Append(' ').AppendInvariant(centre + sign * amplitude * 4 / 3, Number).Append(' ')
                .AppendInvariant(x + 2 * half / 3, Number).Append(' ').AppendInvariant(centre + sign * amplitude * 4 / 3, Number).Append(' ')
                .AppendInvariant(x + half, Number).Append(' ').AppendInvariant(centre, Number).Append(" c ");
            x += half;
            sign = -sign;
        }
        output.Append("S Q\n");
        if (output.Length > maxOutputBytes)
            throw new FactsPdfException("FPDF1401", "PDF text decoration exceeds MaxOutputBytes.", run.SourceOffset);
    }

    internal static void Append(StringBuilder output, IReadOnlyList<PaintedBox> boxes,
        double pageHeight, int maxOutputBytes, CancellationToken cancellation, ref PdfAlphaStates alpha,
        IReadOnlyList<ClipRegion>? clips = null, PdfImageWriter? images = null, PdfOptions? pageArea = null)
    {
        var chain = clips is { Count: > 0 } ? new List<int>() : null;
        var hasOutlines = false;
        foreach (var box in boxes.OrderBy(x => x.Order))
        {
            if (chain is not null) PdfClipping.MoveBoxClip(output, clips!, chain, box.Clip, pageHeight);
            cancellation.ThrowIfCancellationRequested();
            var s = box.Style;
            var x = box.X;
            var y = box.Top;
            var width = box.Width;
            var height = box.Height;
            if (!double.IsFinite(x + y + width + height) || width < 0 || height < 0)
                throw new InvalidOperationException("Invalid paint rectangle.");
            var shadows = width > 0 && height > 0 ? s.Effects.Shadows : null;
            if (shadows is not null)
            {
                // A sliced box would need its shadow cut at each page edge like its background.
                if (!box.IsFirstFragment || !box.IsLastFragment)
                    throw new FactsPdfException("FPDF1302", "box-shadow on a box that spans pages is not supported.", box.SourceOffset);
                Shadows(output, box, shadows, inset: false, pageHeight, maxOutputBytes, ref alpha, images, pageArea);
            }
            if (s.HasRoundedCorners)
            {
                RoundedBox(output, box, pageHeight, maxOutputBytes, ref alpha);
                continue;
            }
            if (s.Outline.EffectiveWidth > 0 && width > 0 && height > 0) hasOutlines = true;
            if (s.BackgroundColor.HasValue)
            {
                var (fillLeft, fillTop, fillRight, fillBottom) = ClipInsets(box);
                var fillWidth = width - fillLeft - fillRight;
                var fillHeight = height - fillTop - fillBottom;
                if (fillWidth > 0 && fillHeight > 0)
                    Rect(output, s.BackgroundColor.Value, x + fillLeft, y + fillTop, fillWidth, fillHeight, pageHeight,
                        maxOutputBytes, box.SourceOffset, ref alpha);
            }
            if (shadows is not null) Shadows(output, box, shadows, inset: true, pageHeight, maxOutputBytes, ref alpha);

            if (BorderBands.Applies(s))
            {
                BandedBorders(output, box, pageHeight, maxOutputBytes, ref alpha);
                continue;
            }

            // Slice does not repeat horizontal borders on intermediate pages.
            // Short first/last fragments clip the border to their own bounds;
            // these exact heights are also used by PaintedBox.CommandCount.
            var top = box.TopBorderHeight;
            var right = box.RightBorderWidth;
            var bottom = box.BottomBorderHeight;
            var left = box.LeftBorderWidth;
            if (top > 0)
                Border(output, s.BorderTop, box.TextColor, x, y, width, top,
                    horizontal: true, pageHeight, maxOutputBytes, box.SourceOffset, ref alpha);
            if (bottom > 0)
                Border(output, s.BorderBottom, box.TextColor, x, y + height - bottom, width, bottom,
                    horizontal: true, pageHeight, maxOutputBytes, box.SourceOffset, ref alpha);
            var middleTop = y + top;
            var middleHeight = Math.Max(0, height - top - bottom);
            if (left > 0)
                Border(output, s.BorderLeft, box.TextColor, x, middleTop, left, middleHeight,
                    horizontal: false, pageHeight, maxOutputBytes, box.SourceOffset, ref alpha);
            if (right > 0)
                Border(output, s.BorderRight, box.TextColor, x + width - right, middleTop, right, middleHeight,
                    horizontal: false, pageHeight, maxOutputBytes, box.SourceOffset, ref alpha);
        }
        if (hasOutlines)
        {
            // Paint outlines after all box backgrounds and borders so an outline is not covered
            // by a later sibling box's opaque fill (CSS 2.1 Appendix E / Chrome paint order).
            foreach (var box in boxes.OrderBy(x => x.Order))
            {
                if (box.Style.Outline.EffectiveWidth <= 0 || box.Width <= 0 || box.Height <= 0 || box.Style.HasRoundedCorners) continue;
                if (chain is not null) PdfClipping.MoveBoxClip(output, clips!, chain, box.Clip, pageHeight);
                cancellation.ThrowIfCancellationRequested();
                AppendOutline(output, box, pageHeight, maxOutputBytes, ref alpha);
            }
        }
        if (chain is not null) PdfClipping.MoveBoxClip(output, clips!, chain, 0, pageHeight);
    }


    private const double Unbounded = 1_000_000;

    // box-shadow as Chrome paints it (CSS Backgrounds 3, section 7.1): an outer shadow is the border box
    // moved by the offsets and grown by the spread, painted only outside the border box, under the
    // background; an inset shadow fills the padding box outside the padding box moved by the offsets
    // and shrunk by the spread, over the background and under the border. The first layer is on top, so
    // the layers are painted last first. Each layer is one filled path inside q/Q; a blurred outer layer
    // is one image with a soft mask instead (PdfShadowBlur), under the same clip.
    private static void Shadows(StringBuilder output, PaintedBox box, BoxShadow[] shadows, bool inset,
        double pageHeight, int maxOutputBytes, ref PdfAlphaStates alpha, PdfImageWriter? images = null, PdfOptions? pageArea = null)
    {
        var s = box.Style;
        var left = box.X; var top = box.Top; var width = box.Width; var height = box.Height;
        if (inset)
        {
            left += s.BorderLeft.EffectiveWidth; top += s.BorderTop.EffectiveWidth;
            width -= s.BorderLeft.EffectiveWidth + s.BorderRight.EffectiveWidth;
            height -= s.BorderTop.EffectiveWidth + s.BorderBottom.EffectiveWidth;
            if (width <= 0 || height <= 0) return;
        }
        for (var i = shadows.Length - 1; i >= 0; i--)
        {
            var shadow = shadows[i];
            if (shadow.Inset != inset) continue;
            var c = shadow.Color;
            var grow = inset ? -shadow.Spread : shadow.Spread;
            var shapeLeft = left + shadow.X - grow; var shapeTop = top + shadow.Y - grow;
            var shapeWidth = width + 2 * grow; var shapeHeight = height + 2 * grow;
            if (!double.IsFinite(shapeLeft + shapeTop + shapeWidth + shapeHeight))
                throw new FactsPdfException("FPDF1302", "Invalid box-shadow geometry.", box.SourceOffset);
            alpha.BeginPaint(output, c);
            if (!inset)
            {
                if (shapeWidth <= 0 || shapeHeight <= 0) { output.Append("Q\n"); continue; }
                // Clip to the outside of the border box (even-odd), then fill the shadow rectangle.
                // Like Chrome, a blurred shadow is not cut out under an opaque background, which hides it:
                // the cut and the background are antialiased separately and would leave a light seam.
                var blurKey = PdfShadowBlur.KeyOf(shadow, width, height);
                if (blurKey is null || s.BackgroundColor is not { A: >= 1 } || s.BackgroundClip != BackgroundClip.BorderBox)
                {
                    AppendRect(output, -Unbounded, -Unbounded, 2 * Unbounded, 2 * Unbounded);
                    AppendRect(output, left, pageHeight - top - height, width, height);
                    output.Append("W* n ");
                }
                if (blurKey is { } key)
                {
                    if (images is null) throw new InvalidOperationException("A blurred box-shadow needs the image writer.");
                    // Chrome prints nothing in the page margins, so a blur that spills into them is cut at the page area.
                    if (pageArea is { } o)
                    {
                        AppendRect(output, o.MarginLeft, o.MarginBottom, o.ContentWidth, o.ContentHeight);
                        output.Append("W n ");
                    }
                    var (name, blur) = images.Shadow(key);
                    output.AppendInvariant(blur.ImageWidth, Number).Append(" 0 0 ").AppendInvariant(blur.ImageHeight, Number).Append(' ')
                        .AppendInvariant(shapeLeft - blur.Reach, Number).Append(' ')
                        .AppendInvariant(pageHeight - (shapeTop - blur.Reach) - blur.ImageHeight, Number)
                        .Append(" cm /").Append(name).Append(" Do Q\n");
                }
                else
                {
                    output.AppendInvariant(c.R, Number).Append(' ').AppendInvariant(c.G, Number).Append(' ').AppendInvariant(c.B, Number).Append(" rg ");
                    AppendRect(output, shapeLeft, pageHeight - shapeTop - shapeHeight, shapeWidth, shapeHeight);
                    output.Append("f Q\n");
                }
            }
            else
            {
                // Clip to the padding box, then fill everything outside the moved, shrunk hole (even-odd).
                AppendRect(output, left, pageHeight - top - height, width, height);
                output.Append("W n ");
                output.AppendInvariant(c.R, Number).Append(' ').AppendInvariant(c.G, Number).Append(' ').AppendInvariant(c.B, Number).Append(" rg ");
                AppendRect(output, -Unbounded, -Unbounded, 2 * Unbounded, 2 * Unbounded);
                if (shapeWidth > 0 && shapeHeight > 0)
                    AppendRect(output, shapeLeft, pageHeight - shapeTop - shapeHeight, shapeWidth, shapeHeight);
                output.Append("f* Q\n");
            }
            if (output.Length > maxOutputBytes)
                throw new FactsPdfException("FPDF1401", "PDF box-shadow content exceeds MaxOutputBytes.", box.SourceOffset);
        }
    }

    private static void AppendRect(StringBuilder output, double x, double y, double width, double height) =>
        output.AppendInvariant(x, Number).Append(' ').AppendInvariant(y, Number).Append(' ')
            .AppendInvariant(width, Number).Append(' ').AppendInvariant(height, Number).Append(" re ");

    // One PDF paint operation, separated from border geometry and text flow.
    // Side strokes continue on every page; horizontal strokes are present
    // only on the first and last page fragment, respectively.
    private static void AppendOutline(StringBuilder output, PaintedBox box,
        double pageHeight, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        var edge = box.Style.Outline;
        if (edge.EffectiveWidth <= 0 || box.Width <= 0 || box.Height <= 0) return;
        var thickness = edge.EffectiveWidth;
        var (offsetX, offsetY) = BorderBands.OutlineOffsets(box.Style, box.Width, box.Height);
        if (edge.Pattern == BorderPattern.Auto)
        {
            // Chrome's focus ring is fixed at two CSS-pixel strokes around a three-pixel radius,
            // independent of outline-width: a white halo on the border box and a #currentColor stroke
            // one CSS pixel inside it. The lower layer is always opaque white for contrast.
            var autoInk = edge.Color ?? box.TextColor;
            if (autoInk.IsInvisible) return;
            var widthPx = 2 * 0.75;
            var radius = Math.Min(3 * 0.75, Math.Min(box.Width, box.Height) / 2);
            var white = new Rgb(1, 1, 1);
            var x = box.X - offsetX;
            var y = pageHeight - box.Top - box.Height - offsetY;
            output.Append("q ").AppendInvariant(widthPx, Number).Append(" w 0 J 0 j 4 M ")
                .AppendInvariant(white.R, Number).Append(' ').AppendInvariant(white.G, Number).Append(' ').AppendInvariant(white.B, Number).Append(" RG ");
            RoundedPath(output, x, y, box.Width, box.Height, radius, radius, radius, radius);
            output.Append("S Q\n");
            alpha.BeginPaint(output, autoInk).AppendInvariant(widthPx, Number).Append(" w 0 J 0 j 4 M ")
                .AppendInvariant(autoInk.R, Number).Append(' ').AppendInvariant(autoInk.G, Number).Append(' ').AppendInvariant(autoInk.B, Number).Append(" RG ");
            var inset = 0.75;
            var darkRadius = Math.Min(radius, Math.Min(box.Width - 2 * inset, box.Height - 2 * inset) / 2);
            RoundedPath(output, x + inset, y + inset, box.Width - 2 * inset, box.Height - 2 * inset,
                darkRadius, darkRadius, darkRadius, darkRadius);
            output.Append("S Q\n");
            if (output.Length > maxOutputBytes)
                throw new FactsPdfException("FPDF1401", "PDF outline content exceeds MaxOutputBytes.", box.SourceOffset);
            return;
        }
        // Chrome paints a dashed, double, groove, ridge, inset or outset outline as those borders of the
        // outline box: the border box grown by the offset and the outline width.
        if (edge.Pattern is not (BorderPattern.Solid or BorderPattern.Dotted))
        {
            var growX = offsetX + thickness;
            var growY = offsetY + thickness;
            var ring = new PaintedBox(box.X - growX, box.Top - growY, box.Width + 2 * growX, box.Height + 2 * growY,
                BorderBands.OutlineRing(edge, box.TextColor), box.TextColor, box.Order,
                box.IsFirstFragment, box.IsLastFragment, box.SourceOffset);
            BandedBorders(output, ring, pageHeight, maxOutputBytes, ref alpha);
            return;
        }
        // The stroke's centre line: a negative offset never takes the outline past the box's centre.
        var gapX = offsetX + thickness / 2;
        var gapY = offsetY + thickness / 2;
        var xLeft = box.X - gapX;
        var xRight = box.X + box.Width + gapX;
        var yTop = pageHeight - box.Top + gapY;
        var yBottom = pageHeight - box.Top - box.Height - gapY;
        if (!double.IsFinite(xLeft + xRight + yTop + yBottom))
            throw new FactsPdfException("FPDF1302", "Invalid report outline geometry.", box.SourceOffset);
        var ink = edge.Color ?? box.TextColor;
        if (ink.IsInvisible) return;
        alpha.BeginPaint(output, ink).AppendInvariant(ink.R, Number).Append(' ').AppendInvariant(ink.G, Number).Append(' ')
            .AppendInvariant(ink.B, Number).Append(" RG ").AppendInvariant(thickness, Number).Append(" w ");
        if (edge.Pattern == BorderPattern.Dotted)
            output.Append("1 J [0.001 ").AppendInvariant(2 * thickness, Number).Append("] 0 d ");
        else if (edge.Pattern != BorderPattern.Solid)
            throw new InvalidOperationException("Invalid outline pattern.");
        if (edge.Pattern == BorderPattern.Solid)
        {
            // A solid outline must be one joined path at each visible corner.
            // Independent butt-capped edge subpaths leave an unpainted outer
            // quadrant at thick corners. The default miter join closes it.
            // Continuations have no imaginary top/bottom cap across pages.
            output.Append("0 j ");
            if (box.IsFirstFragment && box.IsLastFragment)
                output.AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" m ")
                    .AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yTop, Number).Append(" l ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yTop, Number).Append(" l ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" l h ");
            else if (box.IsFirstFragment)
                output.AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" m ")
                    .AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yTop, Number).Append(" l ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yTop, Number).Append(" l ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" l ");
            else if (box.IsLastFragment)
                output.AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yTop, Number).Append(" m ")
                    .AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" l ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" l ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yTop, Number).Append(" l ");
            else
                output.AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yTop, Number).Append(" m ")
                    .AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" l ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yTop, Number).Append(" m ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" l ");
        }
        else
        {
            // Dotted paths intentionally remain separate: their dash phase
            // and rounded caps restart at each scoped report-panel edge.
            output.AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yTop, Number).Append(" m ")
                .AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" l ")
                .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yTop, Number).Append(" m ")
                .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" l ");
            if (box.IsFirstFragment)
                output.AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yTop, Number).Append(" m ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yTop, Number).Append(" l ");
            if (box.IsLastFragment)
                output.AppendInvariant(xLeft, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" m ")
                    .AppendInvariant(xRight, Number).Append(' ').AppendInvariant(yBottom, Number).Append(" l ");
        }
        output.Append("S Q\n");
        if (output.Length > maxOutputBytes)
            throw new FactsPdfException("FPDF1401", "PDF outline content exceeds MaxOutputBytes.", box.SourceOffset);
    }

    // The distances from the border box to the edge the background colour is clipped to
    // (background-clip). The top and bottom borders and paddings belong to the first and last page
    // fragment only, as everywhere else in a sliced box.
    private static (double Left, double Top, double Right, double Bottom) ClipInsets(PaintedBox box)
    {
        var style = box.Style;
        if (style.BackgroundClip == BackgroundClip.BorderBox) return default;
        var left = box.OmitLeftEdge ? 0 : style.BorderLeft.EffectiveWidth;
        var right = box.OmitRightEdge ? 0 : style.BorderRight.EffectiveWidth;
        var top = box.TopBorderHeight;
        var bottom = box.BottomBorderHeight;
        if (style.BackgroundClip == BackgroundClip.ContentBox)
        {
            if (!box.OmitLeftEdge) left += style.PaddingLeft.Value;
            if (!box.OmitRightEdge) right += style.PaddingRight.Value;
            if (box.IsFirstFragment) top += style.PaddingTop.Value;
            if (box.IsLastFragment) bottom += style.PaddingBottom.Value;
        }
        return (left, top, right, bottom);
    }

    // Four physical corners paint one closed outer background and one even-odd
    // border ring. On continued boxes the top two radii belong only to the
    // first fragment; the bottom two belong only to the final fragment.
    private static void RoundedBox(StringBuilder output, PaintedBox box,
        double pageHeight, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        if (box.Width <= 0 || box.Height <= 0) return;
        var style = box.Style;
        var x = box.X;
        var y = pageHeight - box.Top - box.Height;
        var w = box.Width;
        var h = box.Height;
        var top = box.IsFirstFragment;
        var bottom = box.IsLastFragment;
        var uniform = style.CornerRadius == style.CornerTopRightRadius &&
            style.CornerRadius == style.CornerBottomRightRadius &&
            style.CornerRadius == style.CornerBottomLeftRadius;
        double tl, tr, br, bl;
        if (uniform)
        {
            // Preserve historical one-radius rounding and PDF byte output.
            var r = Math.Min(style.CornerRadius,
                Math.Min(w / 2, h / (top && bottom ? 2 : 1)));
            tl = tr = top ? r : 0;
            br = bl = bottom ? r : 0;
        }
        else
        {
            (tl, tr, br, bl) = FitCorners(
                top ? style.CornerRadius : 0,
                top ? style.CornerTopRightRadius : 0,
                bottom ? style.CornerBottomRightRadius : 0,
                bottom ? style.CornerBottomLeftRadius : 0, w, h);
        }

        if (style.BackgroundColor is Rgb { IsInvisible: false } bg)
        {
            alpha.BeginPaint(output, bg).AppendInvariant(bg.R, Number).Append(' ').AppendInvariant(bg.G, Number).Append(' ')
                .AppendInvariant(bg.B, Number).Append(" rg ");
            var filled = true;
            if (style.BackgroundClip == BackgroundClip.BorderBox)
                RoundedPath(output, x, y, w, h, tl, tr, br, bl);
            else
            {
                // The clip edge is inset by the border (and the padding for the content box) and its
                // corner radii shrink by the same distance, never below zero.
                var (insetLeft, insetTop, insetRight, insetBottom) = ClipInsets(box);
                var clipWidth = w - insetLeft - insetRight;
                var clipHeight = h - insetTop - insetBottom;
                filled = clipWidth > 0 && clipHeight > 0;
                if (filled)
                {
                    double ctl, ctr, cbr, cbl;
                    if (uniform)
                    {
                        var clamp = Math.Min(clipWidth / 2, clipHeight / (top && bottom ? 2 : 1));
                        ctl = ctr = top ? Math.Min(Math.Max(0, tl - insetLeft), clamp) : 0;
                        cbr = cbl = bottom ? Math.Min(Math.Max(0, bl - insetLeft), clamp) : 0;
                    }
                    else
                        (ctl, ctr, cbr, cbl) = FitCorners(Math.Max(0, tl - insetLeft), Math.Max(0, tr - insetLeft),
                            Math.Max(0, br - insetLeft), Math.Max(0, bl - insetLeft), clipWidth, clipHeight);
                    RoundedPath(output, x + insetLeft, y + insetBottom, clipWidth, clipHeight, ctl, ctr, cbr, cbl);
                }
            }
            output.Append(filled ? "f Q\n" : "Q\n");
            if (output.Length > maxOutputBytes)
                throw new FactsPdfException("FPDF1401", "PDF rounded background exceeds MaxOutputBytes.", box.SourceOffset);
        }

        var border = style.BorderLeft.EffectiveWidth;
        if (border <= 0 || style.BorderLeft.Transparent) return;
        var color = style.BorderLeft.Color ?? box.TextColor;
        if (color.IsInvisible) return;
        alpha.BeginPaint(output, color).AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ')
            .AppendInvariant(color.B, Number).Append(" rg ");
        RoundedPath(output, x, y, w, h, tl, tr, br, bl);
        var topInset = top ? Math.Min(border, h) : 0;
        var bottomInset = bottom ? Math.Min(border, h - topInset) : 0;
        var innerWidth = w - 2 * border;
        var innerHeight = h - topInset - bottomInset;
        if (innerWidth > 0 && innerHeight > 0)
        {
            double itl, itr, ibr, ibl;
            if (uniform)
            {
                // The legacy inner-ring clamp must remain byte-for-byte
                // identical for every formerly supported single-radius card.
                var topInner = top ? Math.Max(0, tl - border) : 0;
                var bottomInner = bottom ? Math.Max(0, bl - border) : 0;
                var clamp = Math.Min(innerWidth / 2,
                    innerHeight / (top && bottom ? 2 : 1));
                itl = itr = Math.Min(topInner, clamp);
                ibr = ibl = Math.Min(bottomInner, clamp);
            }
            else
                (itl, itr, ibr, ibl) = FitCorners(
                    Math.Max(0, tl - border), Math.Max(0, tr - border),
                    Math.Max(0, br - border), Math.Max(0, bl - border),
                    innerWidth, innerHeight);
            RoundedPath(output, x + border, y + bottomInset,
                innerWidth, innerHeight, itl, itr, ibr, ibl);
            output.Append("f* Q\n");
        }
        else output.Append("f Q\n");
        if (output.Length > maxOutputBytes)
            throw new FactsPdfException("FPDF1401", "PDF rounded border exceeds MaxOutputBytes.", box.SourceOffset);
    }

    // CSS's proportional corner fitting rule prevents adjacent curves from
    // overlapping even on narrow cards and short first/last page fragments.
    // There is no elliptical syntax: both axes use the same radius at a corner.
    private static (double TL, double TR, double BR, double BL) FitCorners(
        double tl, double tr, double br, double bl, double width, double height)
    {
        var scale = 1d;
        if (tl + tr > width) scale = Math.Min(scale, width / (tl + tr));
        if (bl + br > width) scale = Math.Min(scale, width / (bl + br));
        if (tl + bl > height) scale = Math.Min(scale, height / (tl + bl));
        if (tr + br > height) scale = Math.Min(scale, height / (tr + br));
        return (tl * scale, tr * scale, br * scale, bl * scale);
    }

    // PDF uses bottom-origin coordinates. Cubic arcs are tangent to adjacent
    // straight edges at each independently measured corner.
    private static void RoundedPath(StringBuilder output, double x, double y,
        double width, double height, double tl, double tr, double br, double bl)
    {
        const double k = 0.5522847498307936;
        var right = x + width;
        var upper = y + height;
        output.AppendInvariant(x + bl, Number).Append(' ').AppendInvariant(y, Number).Append(" m ");
        output.AppendInvariant(right - br, Number).Append(' ').AppendInvariant(y, Number).Append(" l ");
        if (br > 0)
            output.AppendInvariant(right - br + k * br, Number).Append(' ').AppendInvariant(y, Number).Append(' ')
                .AppendInvariant(right, Number).Append(' ').AppendInvariant(y + br - k * br, Number).Append(' ')
                .AppendInvariant(right, Number).Append(' ').AppendInvariant(y + br, Number).Append(" c ");
        else output.AppendInvariant(right, Number).Append(' ').AppendInvariant(y, Number).Append(" l ");
        output.AppendInvariant(right, Number).Append(' ').AppendInvariant(upper - tr, Number).Append(" l ");
        if (tr > 0)
            output.AppendInvariant(right, Number).Append(' ').AppendInvariant(upper - tr + k * tr, Number).Append(' ')
                .AppendInvariant(right - tr + k * tr, Number).Append(' ').AppendInvariant(upper, Number).Append(' ')
                .AppendInvariant(right - tr, Number).Append(' ').AppendInvariant(upper, Number).Append(" c ");
        else output.AppendInvariant(right, Number).Append(' ').AppendInvariant(upper, Number).Append(" l ");
        output.AppendInvariant(x + tl, Number).Append(' ').AppendInvariant(upper, Number).Append(" l ");
        if (tl > 0)
            output.AppendInvariant(x + tl - k * tl, Number).Append(' ').AppendInvariant(upper, Number).Append(' ')
                .AppendInvariant(x, Number).Append(' ').AppendInvariant(upper - tl + k * tl, Number).Append(' ')
                .AppendInvariant(x, Number).Append(' ').AppendInvariant(upper - tl, Number).Append(" c ");
        else output.AppendInvariant(x, Number).Append(' ').AppendInvariant(upper, Number).Append(" l ");
        output.AppendInvariant(x, Number).Append(' ').AppendInvariant(y + bl, Number).Append(" l ");
        if (bl > 0)
            output.AppendInvariant(x, Number).Append(' ').AppendInvariant(y + bl - k * bl, Number).Append(' ')
                .AppendInvariant(x + bl - k * bl, Number).Append(' ').AppendInvariant(y, Number).Append(' ')
                .AppendInvariant(x + bl, Number).Append(' ').AppendInvariant(y, Number).Append(" c ");
        else output.AppendInvariant(x, Number).Append(' ').AppendInvariant(y, Number).Append(" l ");
        output.Append("h ");
    }

    // A stroked edge replaces exactly one solid-border rectangle in the
    // display-command budget. Each stroke is independently enclosed in q/Q,
    // so PDF dash state never leaks into later text, images or panel borders.
    // Stroke centre lines are inset by half the visible width, including the
    // round caps on dotted strokes. Top/bottom are omitted on middle fragments;
    // side patterns restart on each retained page fragment (no CSS slice clone).
    private static void Border(StringBuilder output, BorderEdge edge, Rgb textColor,
        double x, double top, double width, double height, bool horizontal,
        double pageHeight, int maxOutputBytes, int sourceOffset, ref PdfAlphaStates alpha)
    {
        if (width <= 0 || height <= 0 || edge.EffectiveWidth <= 0 || edge.Transparent) return;
        var color = edge.Color ?? textColor;
        if (color.IsInvisible) return;
        if (edge.Pattern == BorderPattern.Solid)
        {
            Rect(output, color, x, top, width, height, pageHeight, maxOutputBytes, sourceOffset, ref alpha);
            return;
        }
        var stroke = horizontal ? height : width;
        // Reject genuinely sub-millipoint widths, but tolerate the roundoff
        // introduced when page coordinates are subtracted for a 0.001pt edge.
        // Both values serialize to the same visible 0.001pt PDF linewidth.
        if (stroke < 0.001 - 1e-10)
            throw new FactsPdfException("FPDF1302", "Patterned border is too thin to paint.", sourceOffset);
        // Border strokes span the *full* measured edge and are clipped to the
        // edge rectangle. An inset centreline can disappear after formatting rounds
        // two nearby endpoints to the same PDF coordinate (even when the
        // edge is longer than its thickness). Clipping also contains the
        // round end caps of dotted strokes on every page fragment.
        // The solid branch above deliberately retains its original PDF bytes.
        var x1 = horizontal ? x : x + width / 2;
        var x2 = horizontal ? x + width : x1;
        var y1 = horizontal ? pageHeight - top - height / 2 : pageHeight - top;
        var y2 = horizontal ? y1 : pageHeight - top - height;
        if (!double.IsFinite(x1 + x2 + y1 + y2 + stroke))
            throw new InvalidOperationException("Invalid patterned border geometry.");
        if (SamePdfNumber(x1, x2) && SamePdfNumber(y1, y2))
            throw new FactsPdfException("FPDF1302", "Patterned border edge is too short to paint.", sourceOffset);
        alpha.BeginPaint(output, color).AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ')
            .AppendInvariant(color.B, Number).Append(" RG ").AppendInvariant(stroke, Number).Append(" w ");
        if (edge.Pattern == BorderPattern.Dashed)
            output.Append('[').AppendInvariant(3 * stroke, Number).Append(' ').AppendInvariant(3 * stroke, Number).Append("] 0 d ");
        else if (edge.Pattern == BorderPattern.Dotted)
            output.Append("1 J [0.001 ").AppendInvariant(2 * stroke, Number).Append("] 0 d ");
        else
            throw new InvalidOperationException("Invalid patterned border kind.");
        // One clip per stroke, inside the q/Q state pair. This prevents both
        // dash fragments and round caps from painting outside the measured box.
        output.AppendInvariant(x, Number).Append(' ').AppendInvariant(pageHeight - top - height, Number)
            .Append(' ').AppendInvariant(width, Number).Append(' ').AppendInvariant(height, Number)
            .Append(" re W n ");
        output.AppendInvariant(x1, Number).Append(' ').AppendInvariant(y1, Number).Append(" m ")
            .AppendInvariant(x2, Number).Append(' ').AppendInvariant(y2, Number).Append(" l S Q\n");
        if (output.Length > maxOutputBytes)
            throw new FactsPdfException("FPDF1401", "PDF patterned border exceeds MaxOutputBytes.", sourceOffset);
    }

    private enum Side { Top, Right, Bottom, Left }

    // Every side of a box whose sides paint as mitred polygons (BorderBands.Applies), as Chrome paints
    // them: each side is a filled polygon between the outer and the inner border edge, mitred along the
    // diagonals from the outer to the inner corners, in one band or two; a dashed side is its dashes
    // clipped to that polygon. A band meets each adjacent side at the same fraction of that side's
    // width, so the bands join into rings. A continued page fragment has no top or bottom side and an
    // inline fragment no left or right side; the adjacent sides then end square there. Counted by
    // BorderBands.CountCommands.
    private static void BandedBorders(StringBuilder output, PaintedBox box, double pageHeight,
        int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        if (box.Width <= 0 || box.Height <= 0) return;
        var style = box.Style;
        var (top, right, bottom, left) = BorderBands.Thicknesses(box.Width, box.Height, style,
            box.IsFirstFragment, box.IsLastFragment, box.OmitLeftEdge, box.OmitRightEdge);
        BandedSide(output, box, Side.Top, style.BorderTop, top, left, right, pageHeight, maxOutputBytes, ref alpha);
        BandedSide(output, box, Side.Bottom, style.BorderBottom, bottom, left, right, pageHeight, maxOutputBytes, ref alpha);
        BandedSide(output, box, Side.Left, style.BorderLeft, left, top, bottom, pageHeight, maxOutputBytes, ref alpha);
        BandedSide(output, box, Side.Right, style.BorderRight, right, top, bottom, pageHeight, maxOutputBytes, ref alpha);
    }

    // One side: before and after are the thicknesses of the adjacent sides (left and right of a
    // horizontal side, top and bottom of a vertical one).
    private static void BandedSide(StringBuilder output, PaintedBox box, Side side, BorderEdge edge,
        double thickness, double before, double after, double pageHeight, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        if (thickness <= 0 || edge.Transparent) return;
        if (edge.Pattern == BorderPattern.Dotted)
            throw new InvalidOperationException("A dotted side cannot share a box with mitred sides.");
        var color = BorderBands.BaseInk(edge, box.TextColor);
        if (color.IsInvisible) return;
        if (edge.Pattern == BorderPattern.Dashed)
        {
            DashedSide(output, box, side, thickness, before, after, color, pageHeight, maxOutputBytes, ref alpha);
            return;
        }
        var (outerEnd, innerStart) = BorderBands.Split(edge.Pattern, thickness, own: true);
        // A side that paints as one band (solid, or a double narrower than 3px) is mitred against the whole
        // adjacent widths, as Chrome strokes such a border; a split side mitres each band against the same
        // fraction of the adjacent sides.
        var oneBand = outerEnd >= thickness && innerStart >= thickness;
        var (beforeOuterEnd, beforeInnerStart) = oneBand ? (before, before) : BorderBands.Split(edge.Pattern, before, own: false);
        var (afterOuterEnd, afterInnerStart) = oneBand ? (after, after) : BorderBands.Split(edge.Pattern, after, own: false);
        var (outerInk, innerInk) = BorderBands.Inks(edge.Pattern, side is Side.Top or Side.Left, color);
        if (outerEnd > 0)
            Band(output, box, side, (0, outerEnd), (0, beforeOuterEnd), (0, afterOuterEnd), outerInk,
                pageHeight, maxOutputBytes, ref alpha);
        if (thickness - innerStart > 0)
            Band(output, box, side, (innerStart, thickness), (beforeInnerStart, before), (afterInnerStart, after), innerInk,
                pageHeight, maxOutputBytes, ref alpha);
    }

    // A dashed side as Chrome prints it (BorderBands.Dashes): dashes along the side's whole outer length,
    // from its left or top end, clipped to the side's mitred polygon; a side too short for two dashes
    // and a gap is the solid polygon. One filled path.
    private static void DashedSide(StringBuilder output, PaintedBox box, Side side, double thickness,
        double before, double after, Rgb ink, double pageHeight, int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        var horizontal = side is Side.Top or Side.Bottom;
        var length = horizontal ? box.Width : box.Height;
        var (dash, gap, count) = BorderBands.Dashes(thickness, length);
        if (count == 0)
        {
            Band(output, box, side, (0, thickness), (0, before), (0, after), ink, pageHeight, maxOutputBytes, ref alpha);
            return;
        }
        var (x0, y0, x1, y1, x2, y2, x3, y3) = Quad(box, side, (0, thickness), (0, before), (0, after), pageHeight);
        alpha.BeginPaint(output, ink).AppendInvariant(ink.R, Number).Append(' ').AppendInvariant(ink.G, Number).Append(' ')
            .AppendInvariant(ink.B, Number).Append(" rg ")
            .AppendInvariant(x0, Number).Append(' ').AppendInvariant(y0, Number).Append(" m ")
            .AppendInvariant(x1, Number).Append(' ').AppendInvariant(y1, Number).Append(" l ")
            .AppendInvariant(x2, Number).Append(' ').AppendInvariant(y2, Number).Append(" l ")
            .AppendInvariant(x3, Number).Append(' ').AppendInvariant(y3, Number).Append(" l h W n ");
        var upper = pageHeight - box.Top;
        var lower = upper - box.Height;
        for (var i = 0; i < count; i++)
        {
            var start = i * (dash + gap);
            var end = Math.Min(length, start + dash);
            if (horizontal)
                AppendRect(output, box.X + start, side == Side.Top ? upper - thickness : lower, end - start, thickness);
            else
                AppendRect(output, side == Side.Left ? box.X : box.X + box.Width - thickness, upper - end, thickness, end - start);
            if (output.Length > maxOutputBytes)
                throw new FactsPdfException("FPDF1401", "PDF dashed border exceeds MaxOutputBytes.", box.SourceOffset);
        }
        output.Append("f Q\n");
    }

    // One band of a side, from depth.From to depth.To measured inwards from the outer edge; its ends
    // are mitred between the same depths of the side before it (left of a horizontal side, top of a
    // vertical one) and of the side after it.
    private static void Band(StringBuilder output, PaintedBox box, Side side, (double From, double To) depth,
        (double From, double To) before, (double From, double To) after, Rgb ink, double pageHeight,
        int maxOutputBytes, ref PdfAlphaStates alpha)
    {
        if (ink.IsInvisible) return;
        var (x0, y0, x1, y1, x2, y2, x3, y3) = Quad(box, side, depth, before, after, pageHeight);
        alpha.BeginPaint(output, ink).AppendInvariant(ink.R, Number).Append(' ').AppendInvariant(ink.G, Number).Append(' ')
            .AppendInvariant(ink.B, Number).Append(" rg ")
            .AppendInvariant(x0, Number).Append(' ').AppendInvariant(y0, Number).Append(" m ")
            .AppendInvariant(x1, Number).Append(' ').AppendInvariant(y1, Number).Append(" l ")
            .AppendInvariant(x2, Number).Append(' ').AppendInvariant(y2, Number).Append(" l ")
            .AppendInvariant(x3, Number).Append(' ').AppendInvariant(y3, Number).Append(" l h f Q\n");
        if (output.Length > maxOutputBytes)
            throw new FactsPdfException("FPDF1401", "PDF border band exceeds MaxOutputBytes.", box.SourceOffset);
    }

    // The four PDF corners of a band (see Band), in path order.
    private static (double X0, double Y0, double X1, double Y1, double X2, double Y2, double X3, double Y3) Quad(
        PaintedBox box, Side side, (double From, double To) depth, (double From, double To) before,
        (double From, double To) after, double pageHeight)
    {
        var left = box.X;
        var right = box.X + box.Width;
        // PDF y grows upwards: the layout top of the box is the larger PDF y.
        var upper = pageHeight - box.Top;
        var lower = pageHeight - box.Top - box.Height;
        double x0, y0, x1, y1, x2, y2, x3, y3;
        switch (side)
        {
            case Side.Top:
                x0 = left + before.From; y0 = upper - depth.From; x1 = right - after.From; y1 = y0;
                x2 = right - after.To; y2 = upper - depth.To; x3 = left + before.To; y3 = y2;
                break;
            case Side.Bottom:
                x0 = left + before.From; y0 = lower + depth.From; x1 = right - after.From; y1 = y0;
                x2 = right - after.To; y2 = lower + depth.To; x3 = left + before.To; y3 = y2;
                break;
            case Side.Left:
                x0 = left + depth.From; y0 = upper - before.From; x1 = left + depth.To; y1 = upper - before.To;
                x2 = x1; y2 = lower + after.To; x3 = x0; y3 = lower + after.From;
                break;
            default:
                x0 = right - depth.From; y0 = upper - before.From; x1 = right - depth.To; y1 = upper - before.To;
                x2 = x1; y2 = lower + after.To; x3 = x0; y3 = lower + after.From;
                break;
        }
        if (!double.IsFinite(x0 + y0 + x1 + y1 + x2 + y2 + x3 + y3))
            throw new InvalidOperationException("Invalid border band geometry.");
        return (x0, y0, x1, y1, x2, y2, x3, y3);
    }

    private static void Rect(StringBuilder output, Rgb color, double x, double top,
        double width, double height, double pageHeight, int maxOutputBytes, int sourceOffset, ref PdfAlphaStates alpha)
    {
        if (width <= 0 || height <= 0 || color.IsInvisible) return;
        var y = pageHeight - top - height;
        alpha.BeginPaint(output, color).AppendInvariant(color.R, Number).Append(' ').AppendInvariant(color.G, Number).Append(' ')
            .AppendInvariant(color.B, Number).Append(" rg ").AppendInvariant(x, Number).Append(' ').AppendInvariant(y, Number)
            .Append(' ').AppendInvariant(width, Number).Append(' ').AppendInvariant(height, Number)
            .Append(" re f Q\n");
        // Bound the temporary PDF content stream as rectangles are appended.
        // A command can exceed the limit by at most its own small encoding;
        // never build an unbounded string before the serializer rejects it.
        if (output.Length > maxOutputBytes)
            throw new FactsPdfException("FPDF1401", "PDF paint content exceeds MaxOutputBytes.", sourceOffset);
    }

    private const string Number = "0.###";

    // True when both values serialize to the same PDF number, compared without allocating
    // the two strings (falls back to them only for values longer than 64 characters).
    private static bool SamePdfNumber(double a, double b)
    {
        Span<char> left = stackalloc char[64];
        Span<char> right = stackalloc char[64];
        return a.TryFormat(left, out var leftLength, Number, CultureInfo.InvariantCulture)
            && b.TryFormat(right, out var rightLength, Number, CultureInfo.InvariantCulture)
            ? left[..leftLength].SequenceEqual(right[..rightLength])
            : a.ToString(Number, CultureInfo.InvariantCulture) == b.ToString(Number, CultureInfo.InvariantCulture);
    }
}
