using System.Collections.ObjectModel;

namespace FactsPDF;

/// <summary>Which of the four explicit default chains a weight and style select.</summary>
internal enum FontRoleKind { Normal, Bold, Italic, BoldItalic }

/// <summary>
/// What selects a text style's font chain: its resolved font-family list (null when no entry names a
/// family this conversion has, so only the default chains apply), its weight, style and stretch, and
/// which synthesized styles font-synthesis allows (bit 1 forbids bold, bit 2 italic). Equal roles
/// share glyph resolution caches.
/// </summary>
internal readonly record struct FontRole(FontFamilyList? Families, float Weight, FontSlant Slant, float Stretch, byte Synthesis = 0)
{
    /// <summary>The default chain role: CSS matching against faces of weight 400 and 700 picks bold above 500, and italic for italic or oblique.</summary>
    internal FontRoleKind Kind => (Weight > 500, Slant != FontSlant.Normal) switch
    {
        (true, true) => FontRoleKind.BoldItalic,
        (true, false) => FontRoleKind.Bold,
        (false, true) => FontRoleKind.Italic,
        _ => FontRoleKind.Normal,
    };

    /// <summary>Plain normal text in the default chain (whose diagnostics keep their original wording).</summary>
    internal bool IsPlainNormal => Families is null && Kind == FontRoleKind.Normal;
    internal bool AllowsSyntheticBold => (Synthesis & 1) == 0;
    internal bool AllowsSyntheticItalic => (Synthesis & 2) == 0;
}

internal static class FontRoles
{
    private const int MaxFontFaces = 64, MaxFontResources = 32;

    internal static FontRole Role(TextStyle style)
    {
        // Without a resolved family only the default chains apply at normal stretch: canonical
        // weights keep one cache entry per chain, as before font-family resolution existed.
        // Preserve non-normal stretch (except on unmapped generic monospace, where IsEmpty is true)
        // so Chain can match stretched faces on the mapped default serif family.
        if (style.Families is { IsEmpty: true } || style.Families is null && style.Stretch == 100)
            return new(null, style.Weight > 500 ? 700 : 400, style.Slant == FontSlant.Normal ? FontSlant.Normal : FontSlant.Italic, 100, style.FontSynthesis);
        return new(style.Families, style.Weight, style.Slant, style.Stretch, style.FontSynthesis);
    }

    internal static string Name(FontRole role) => role.Kind switch
    {
        FontRoleKind.Bold => "bold", FontRoleKind.Italic => "italic",
        FontRoleKind.BoldItalic => "bold-italic", _ => "normal"
    };

    /// <summary>The text is drawn with the built-in Courier fallback: plain normal text and no regular chain.</summary>
    internal static bool UsesBuiltInFont(PdfOptions options, TextStyle style) => options.Fonts.Count == 0 && Role(style).IsPlainNormal;

    internal static IReadOnlyList<PdfFont> Chain(PdfOptions options, FontRole role, int sourceOffset)
    {
        var fonts = DefaultChain(options, role);
        if (role.Families is { } families)
            fonts = families.Chain(role, fonts);
        else if (role.Stretch != 100 && options.DefaultFamily is { } defaultFamily)
            fonts = defaultFamily.Chain(role, fonts);
        if (role.Kind != FontRoleKind.Normal && fonts.Count == 0)
            throw new FactsPdfException("FPDF1507",
                $"Supply an explicit font chain for {Name(role)} text.", sourceOffset);
        return fonts;
    }

    /// <summary>
    /// The explicit default chain of a role. The four chains act as one family whose faces are
    /// regular (400), bold (700), italic and bold-italic: when the requested chain is empty, CSS font
    /// matching picks the nearest supplied chain (style narrows before weight) and Chrome synthesizes
    /// the missing bold and/or italic from it, unless font-synthesis forbids it, when the face prints
    /// as it is. Empty only when there is no chain to start from (the built-in Courier fallback has
    /// no bold or italic and is never synthesized).
    /// </summary>
    internal static IReadOnlyList<PdfFont> DefaultChain(PdfOptions options, FontRole role)
    {
        var kind = role.Kind;
        var direct = kind switch
        {
            FontRoleKind.Bold => options.BoldFonts, FontRoleKind.Italic => options.ItalicFonts,
            FontRoleKind.BoldItalic => options.BoldItalicFonts, _ => options.Fonts
        };
        if (kind == FontRoleKind.Normal || direct.Count > 0) return direct;
        (IReadOnlyList<PdfFont> Source, bool Bold, bool Italic) pick = kind switch
        {
            FontRoleKind.Bold => (options.Fonts, true, false),
            FontRoleKind.Italic => (options.Fonts, false, true),
            _ => options.ItalicFonts.Count > 0 ? (options.ItalicFonts, true, false)
                : options.BoldFonts.Count > 0 ? (options.BoldFonts, false, true)
                : (options.Fonts, true, true),
        };
        if (pick.Source.Count == 0) return pick.Source;
        var bold = pick.Bold && role.AllowsSyntheticBold; var italic = pick.Italic && role.AllowsSyntheticItalic;
        if (!bold && !italic) return pick.Source;
        var cache = options.SyntheticChains;
        if (cache is not null && cache.TryGetValue((kind, role.Synthesis), out var known)) return known;
        // A loop, not a lambda: a closure over bold and italic would be allocated on every call, early returns included.
        var chain = new PdfFont[pick.Source.Count];
        for (var i = 0; i < chain.Length; i++) chain[i] = pick.Source[i].Synthetic(bold, italic);
        cache?.TryAdd((kind, role.Synthesis), chain);
        return chain;
    }

    /// <summary>The bytes of every distinct font the caller supplied (chains, registered faces and font resources).</summary>
    internal static long SuppliedFontBytes(PdfOptions options)
    {
        var unique = new HashSet<PdfFont>(ReferenceEqualityComparer.Instance);
        long total = 0;
        foreach (var font in AllSupplied(options)) if (unique.Add(font)) total += font.ByteLength;
        return total;
    }

    private static IEnumerable<PdfFont> AllSupplied(PdfOptions options)
    {
        foreach (var chain in new[] { options.Fonts, options.BoldFonts, options.ItalicFonts, options.BoldItalicFonts })
            foreach (var font in chain) yield return font;
        foreach (var face in options.FontFaces) yield return face.Font;
        foreach (var font in options.FontResources.Values) yield return font;
    }

    internal static PdfOptions Snapshot(PdfOptions options)
    {
        if (options.Fonts is null || options.Fonts.Count > 8)
            throw new ArgumentException("Supply a non-null font list with at most eight entries.", nameof(options));
        IReadOnlyList<PdfFont>[] chains = [options.Fonts, options.BoldFonts, options.ItalicFonts, options.BoldItalicFonts];
        if (chains.Any(chain => chain is null) || chains.Sum(chain => (long)chain.Count) > 8)
            throw new ArgumentException("Supply non-null font lists with at most eight entries in total.", nameof(options));
        if (options.FontFaces is null || options.FontFaces.Count > MaxFontFaces || options.FontFaces.Any(face => face?.Font is null || string.IsNullOrEmpty(face.Family)))
            throw new ArgumentException($"Supply at most {MaxFontFaces} non-null registered font faces with family names.", nameof(options));
        if (options.FontResources is null || options.FontResources.Count > MaxFontResources || options.FontResources.Any(entry => entry.Value is null || !ValidResourceName(entry.Key)))
            throw new ArgumentException($"Supply at most {MaxFontResources} named non-null font resources.", nameof(options));
        if (options.GenericFamilies is null || options.GenericFamilies.Any(entry => !FontFamilyNames.IsGeneric(entry.Key)
                || !options.FontFaces.Any(face => face.Family == entry.Value)))
            throw new ArgumentException("Each generic family must map to a registered family name.", nameof(options));
        var unique = new HashSet<PdfFont>(ReferenceEqualityComparer.Instance);
        long totalFontBytes = 0;
        var snapshots = new PdfFont[chains.Length][];
        for (var i = 0; i < chains.Length; i++)
        {
            var chain = new List<PdfFont>();
            foreach (var font in chains[i])
            {
                if (font is null) throw new ArgumentException("Font entries cannot be null.", nameof(options));
                if (unique.Add(font))
                {
                    totalFontBytes += font.ByteLength;
                    if (totalFontBytes > options.MaxTotalFontBytes)
                        throw new FactsPdfException("FPDF1503", "Fonts exceed MaxTotalFontBytes.");
                }
                if (!chain.Contains(font)) chain.Add(font);
            }
            snapshots[i] = chain.ToArray();
        }
        var faces = options.FontFaces.ToArray();
        var resources = new Dictionary<string, PdfFont>(options.FontResources, StringComparer.Ordinal);
        foreach (var font in faces.Select(face => face.Font).Concat(resources.Values))
            if (unique.Add(font))
            {
                totalFontBytes += font.ByteLength;
                if (totalFontBytes > options.MaxTotalFontBytes)
                    throw new FactsPdfException("FPDF1503", "Fonts exceed MaxTotalFontBytes.");
            }
        FontFamilyList? defaultFamily = null;
        if (snapshots[0].Length > 0 && options.GenericFamilies.TryGetValue("serif", out var serifFamily))
        {
            var serifFaces = new List<FontFaceCandidate>();
            var matchesRegular = false;
            var hasStretched = false;
            for (var i = 0; i < faces.Length; i++)
            {
                if (faces[i].Family != serifFamily) continue;
                var font = faces[i].Font;
                serifFaces.Add(new FontFaceCandidate(serifFamily, font, -i));
                if (ReferenceEquals(font, snapshots[0][0])) matchesRegular = true;
                if (font.Stretch != 100) hasStretched = true;
            }
            if (matchesRegular && hasStretched)
                defaultFamily = new FontFamilyList([serifFaces], [serifFamily], genericMonospaceOnly: false);
        }
        return options with
        {
            Fonts = snapshots[0], BoldFonts = snapshots[1], ItalicFonts = snapshots[2], BoldItalicFonts = snapshots[3],
            FontFaces = faces,
            SyntheticChains = new(),
            DefaultFamily = defaultFamily,
            FontResources = resources.Count == 0 ? FontResourceDefaults.Empty : new ReadOnlyDictionary<string, PdfFont>(resources),
            GenericFamilies = options.GenericFamilies.Count == 0 ? FontResourceDefaults.NoGenerics
                : new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(options.GenericFamilies, StringComparer.Ordinal)),
        };
    }

    /// <summary>A font resource name is the exact URL text an <c>@font-face</c> src names: 1 to 2048 printable ASCII characters.</summary>
    internal static bool ValidResourceName(string? name)
    {
        if (name is null || name.Length is < 1 or > 2048) return false;
        foreach (var c in name) if (c is <= ' ' or > '~') return false;
        return true;
    }
}

/// <summary>The shared empty font registration maps.</summary>
internal static class FontResourceDefaults
{
    internal static readonly IReadOnlyDictionary<string, PdfFont> Empty =
        new ReadOnlyDictionary<string, PdfFont>(new Dictionary<string, PdfFont>(StringComparer.Ordinal));
    internal static readonly IReadOnlyDictionary<string, string> NoGenerics =
        new ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal));
}
