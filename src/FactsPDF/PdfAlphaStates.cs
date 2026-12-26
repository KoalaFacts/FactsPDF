using System.Text;

namespace FactsPDF;

/// <summary>
/// The constant-alpha graphics states one page's content uses. Every translucent paint selects
/// the page's single ExtGState for its alpha byte, named /A followed by the two hex digits, which
/// sets both the fill (/ca) and stroke (/CA) alpha; each paint is enclosed in q/Q, so the state
/// never leaks into later operators. An opaque colour selects nothing and keeps its legacy bytes.
/// Gradients register their shadings and soft masks here too, as resources of the same page.
/// A plain struct passed by reference: pages without translucency or gradients allocate nothing.
/// </summary>
internal struct PdfAlphaStates
{
    private ulong used0, used1, used2, used3;
    // The page's gradient shadings, and the object numbers of its soft masks (PdfGradients); null without any.
    private Dictionary<string, int>? shadings;
    private Dictionary<int, int>? masks;
    private long shadingBytes;

    internal readonly bool Any => (used0 | used1 | used2 | used3) != 0 || masks is not null || shadings is not null;

    internal void Clear()
    {
        used0 = used1 = used2 = used3 = 0;
        shadings = null;
        shadingBytes = 0;
        masks = null;
    }

    /// <summary>The page's resource name of a shading dictionary; the page's shadings may not exceed the output limit.</summary>
    internal string Shading(string dictionary, int maxOutputBytes)
    {
        var known = shadings?.Count ?? 0;
        var name = "Sh" + Named(shadings ??= [], dictionary);
        if (shadings.Count > known && (shadingBytes += dictionary.Length) > maxOutputBytes)
            throw new FactsPdfException("FPDF1401", "PDF gradient content exceeds MaxOutputBytes.");
        return name;
    }

    /// <summary>The page's graphics state name that applies a luminosity mask form.</summary>
    internal string Mask(int form) => "Sm" + Named(masks ??= [], form);

    private static string Named<T>(Dictionary<T, int> entries, T entry) where T : notnull
    {
        if (!entries.TryGetValue(entry, out var number)) entries.Add(entry, number = entries.Count + 1);
        return number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Appends "q " and, for a translucent colour, the gs operator selecting its alpha.</summary>
    internal StringBuilder BeginPaint(StringBuilder output, Rgb color) => Select(output.Append("q "), color);

    /// <summary>Appends the gs operator selecting a translucent colour's alpha; nothing when opaque.</summary>
    internal StringBuilder Select(StringBuilder output, Rgb color)
    {
        if (color.A >= 1) return output;
        var alpha = AlphaByte(color);
        switch (alpha >> 6)
        {
            case 0: used0 |= 1UL << alpha; break;
            case 1: used1 |= 1UL << (alpha - 64); break;
            case 2: used2 |= 1UL << (alpha - 128); break;
            default: used3 |= 1UL << (alpha - 192); break;
        }
        return output.Append("/A").AppendHex(alpha, 2).Append(" gs ");
    }

    /// <summary>Appends the page's /Shading entries and " /ExtGState &lt;&lt; ... &gt;&gt;" with one entry per alpha used, in byte order.</summary>
    internal readonly void AppendResources(StringBuilder page)
    {
        if (!Any) return;
        if (shadings is not null)
        {
            page.Append(" /Shading <<");
            foreach (var (dictionary, number) in shadings.OrderBy(entry => entry.Value)) page.Append(" /Sh").Append(number).Append(' ').Append(dictionary);
            page.Append(" >>");
        }
        if ((used0 | used1 | used2 | used3) == 0 && masks is null) return;
        page.Append(" /ExtGState <<");
        for (var alpha = 0; alpha < 255; alpha++)
        {
            var word = (alpha >> 6) switch { 0 => used0, 1 => used1, 2 => used2, _ => used3 };
            if ((word & (1UL << (alpha & 63))) == 0) continue;
            page.Append(" /A").AppendHex(alpha, 2).Append(" << /CA ").AppendInvariant(alpha / 255d, Number)
                .Append(" /ca ").AppendInvariant(alpha / 255d, Number).Append(" >>");
        }
        if (masks is not null)
            foreach (var (form, number) in masks.OrderBy(entry => entry.Value))
                page.Append(" /Sm").Append(number).Append(" << /SMask << /S /Luminosity /G ").Append(form).Append(" 0 R >> >>");
        page.Append(" >>");
    }

    internal static int AlphaByte(Rgb color) =>
        (int)Math.Round(Math.Clamp(color.A, 0, 1) * 255, MidpointRounding.AwayFromZero);

    private const string Number = "0.####";
}
