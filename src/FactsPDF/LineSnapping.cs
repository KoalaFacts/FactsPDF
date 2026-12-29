namespace FactsPDF;

/// <summary>
/// Chrome paints the text of a line box from the line's top rounded to a whole CSS pixel, and keeps the text's
/// offset inside the line (Blink's TextFragmentPainter: "We round the y-axis to ensure consistent line heights").
/// Layout keeps the fractional position; only the painted baseline moves.
/// </summary>
internal static class LineSnapping
{
    private const double PixelsPerPoint = 4d / 3;
    // Layout sums points, so a whole or half pixel can come out a hair below itself.
    private const double Tolerance = 1e-4;

    /// <summary>The part of a baseline's depth below its line box's top that is not whole pixels, in pixels.</summary>
    internal static float Fraction(double depth)
    {
        var pixels = depth * PixelsPerPoint;
        var fraction = pixels - Math.Floor(pixels + Tolerance);
        return fraction < Tolerance ? 0 : (float)fraction;
    }

    /// <summary>Moves the runs of a finished page to where Chrome paints them. The built-in font has no
    /// counterpart in Chrome and its lines keep their place.</summary>
    internal static void Snap(List<PlacedText> runs, double pageHeight, double originTop = 0)
    {
        foreach (var run in runs)
        {
            if (run.Font is null) continue;
            // Whole pixels between the line's top and this point do not change which way it rounds.
            var top = (pageHeight - originTop - run.Baseline) * PixelsPerPoint - run.LineFraction;
            run.Baseline = pageHeight - originTop - (Math.Floor(top + 0.5 + Tolerance) + run.LineFraction) / PixelsPerPoint;
        }
    }
}
