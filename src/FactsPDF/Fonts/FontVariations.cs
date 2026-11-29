using System.Globalization;
using System.Text;
using static FactsPDF.SfntDirectory;

namespace FactsPDF;

/// <summary>One axis of a variable font's fvar table: its tag (wght, wdth, slnt, ital, opsz, ...) and range.</summary>
internal readonly record struct VariationAxis(string Tag, double Minimum, double Default, double Maximum)
{
    internal static VariationAxis[] Read(ReadOnlySpan<byte> fvar)
    {
        Need(U16(fvar, 0) == 1 && U16(fvar, 6) == 2, "Invalid fvar version.");
        var at = U16(fvar, 4); var count = U16(fvar, 8); var size = U16(fvar, 10);
        Need(count is > 0 and <= 64 && size >= 20 && at + (long)count * size <= fvar.Length, "Invalid fvar axis records.");
        var axes = new VariationAxis[count];
        for (var i = 0; i < count; i++)
        {
            var record = at + i * size;
            var tag = Encoding.ASCII.GetString(fvar.Slice(record, 4));
            var axis = new VariationAxis(tag, unchecked((int)U32(fvar, record + 4)) / 65536d,
                unchecked((int)U32(fvar, record + 8)) / 65536d, unchecked((int)U32(fvar, record + 12)) / 65536d);
            Need(axis.Minimum <= axis.Default && axis.Default <= axis.Maximum, "Invalid fvar axis range.");
            axes[i] = axis;
        }
        return axes;
    }
}

/// <summary>
/// Where a variable font prints as Chrome prints it. FactsPDF embeds and measures the default instance
/// (glyf, hmtx and the font-wide metrics, untouched by gvar, HVAR and MVAR); Chrome sets the registered
/// axes from the text's style: wght from font-weight, wdth from font-stretch, slnt or ital for italic and
/// oblique text, and opsz to the font size in CSS pixels (font-optical-sizing:auto). Text whose style
/// would move any of those axes off its default needs an instance FactsPDF does not compute, and fails
/// <c>FPDF1502</c>. Other axes (GRAD and custom ones) stay at their defaults in Chrome too.
/// </summary>
internal static class FontVariations
{
    /// <summary>Fails when Chrome would draw <paramref name="font"/> at a non-default instance for this text.</summary>
    internal static void RequireDefaultInstance(PdfFont font, TextStyle style, int sourceOffset)
    {
        if (font.Axes is not { } axes) return;
        foreach (var axis in axes)
        {
            var requested = axis.Tag switch
            {
                // The face's own class must name the default too: a registered face matches by it.
                "wght" => style.Weight != axis.Default ? style.Weight : font.Weight,
                "wdth" => style.Stretch != axis.Default ? style.Stretch : font.Stretch,
                "slnt" or "ital" => style.Slant == FontSlant.Normal && axis.Default == 0 ? axis.Default : double.NaN,
                "opsz" => style.FontSize * 4 / 3,
                _ => axis.Default
            };
            if (Math.Abs(requested - axis.Default) < 1e-9) continue;
            throw new FactsPdfException("FPDF1502", double.IsNaN(requested)
                ? $"Chrome sets the '{axis.Tag}' axis of the variable font {font.PostScriptName} for italic or oblique text (or the axis default is not upright); FactsPDF prints only the default instance: use a static italic face."
                : $"Chrome draws the variable font {font.PostScriptName} with its '{axis.Tag}' axis at {requested.ToString("0.###", CultureInfo.InvariantCulture)} for this text, but FactsPDF prints only the default instance ({axis.Default.ToString("0.###", CultureInfo.InvariantCulture)}): use a static instance of the font.",
                sourceOffset);
        }
    }

    /// <summary>
    /// An <c>@font-face</c> face Chrome clamps the requested weight and width into its descriptor ranges:
    /// a range that leaves out the axis default never draws the default instance.
    /// </summary>
    internal static void RequireDescriptorsCoverDefaults(PdfFont font, FontFaceCandidate face)
    {
        if (font.Axes is not { } axes) return;
        foreach (var axis in axes)
        {
            var covered = axis.Tag switch
            {
                "wght" => face.MinWeight <= axis.Default && axis.Default <= face.MaxWeight,
                "wdth" => face.MinStretch <= axis.Default && axis.Default <= face.MaxStretch,
                "slnt" or "ital" => face.Slant == FontSlant.Normal,
                _ => true
            };
            if (!covered)
                throw new FactsPdfException("FPDF1502",
                    $"The @font-face descriptors of the variable font {font.PostScriptName} exclude the default of its '{axis.Tag}' axis, so Chrome never draws its default instance; FactsPDF prints only that instance: use a static instance of the font.");
        }
    }
}
