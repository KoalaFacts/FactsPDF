namespace FactsPDF;

/// <summary>The operating system whose Chrome a PDF is laid out like. Chrome takes the height of a line of
/// text from different font tables on each, so the same page and font differ by up to a few points.</summary>
public enum ChromePlatform
{
    /// <summary>Chrome on Linux: the hhea metrics.</summary>
    Linux,
    /// <summary>Chrome on Windows: the OS/2 Windows metrics.</summary>
    Windows,
    /// <summary>Chrome on macOS: the hhea metrics, with a taller ascent for Times, Helvetica and Courier.</summary>
    MacOS,
}

/// <summary>A font's ascent, descent (positive, below the baseline) and line gap at a size in CSS pixels, before
/// the rounding to whole pixels that Chrome lays lines out with.</summary>
internal readonly record struct FontVerticalMetrics(double Ascent, double Descent, double LineGap)
{
    /// <summary>Each value rounded to whole pixels, as Blink's SimpleFontData does.</summary>
    internal FontVerticalMetrics Rounded() => new(Round(Ascent), Round(Descent), Round(LineGap));

    internal static double Round(double value) => Math.Round(value, MidpointRounding.AwayFromZero);
}
