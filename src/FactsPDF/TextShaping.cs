namespace FactsPDF;

/// <summary>The Unicode scripts FactsPDF's simple text subset holds, as OpenType shaping selects lookups by them.</summary>
internal enum ShapingScript : byte { Common, Latin, Greek, Cyrillic, Han, Kana, Hangul, Bopomofo, Yi, Arabic, Hebrew }

internal static class ShapingScripts
{
    internal const int Count = 11;
    private static readonly uint[] Tags =
    [
        Tag("DFLT"), Tag("latn"), Tag("grek"), Tag("cyrl"), Tag("hani"), Tag("kana"), Tag("hang"), Tag("bopo"), Tag("yi  "), Tag("arab"), Tag("hebr"),
    ];

    private static uint Tag(string tag) => (uint)(tag[0] << 24 | tag[1] << 16 | tag[2] << 8 | tag[3]);

    /// <summary>The OpenType script tag HarfBuzz selects first for a script (Common text uses DFLT).</summary>
    internal static uint Tag(ShapingScript script) => Tags[(int)script];

    internal static bool IsRightToLeft(ShapingScript script) => script is ShapingScript.Arabic or ShapingScript.Hebrew;

    /// <summary>
    /// The Unicode Script property of a scalar in the simple subset (TextLines.CheckSimpleScalar): letters of
    /// the scripts above, Common for digits, punctuation, symbols and spaces (they take the script of the text
    /// around them when shaped, as Blink's script itemizer does).
    /// </summary>
    internal static ShapingScript Of(int scalar) => scalar switch
    {
        >= 'A' and <= 'Z' or >= 'a' and <= 'z' or 0xAA or 0xBA => ShapingScript.Latin,
        < 0xC0 => ShapingScript.Common,
        0xD7 or 0xF7 => ShapingScript.Common,
        <= 0x2B8 => ShapingScript.Latin,
        <= 0x2DF => ShapingScript.Common,
        <= 0x2E4 => ShapingScript.Latin,
        < 0x370 => ShapingScript.Common,
        0x374 or 0x37E or 0x385 or 0x387 => ShapingScript.Common,
        <= 0x3FF => ShapingScript.Greek,
        <= 0x484 => ShapingScript.Cyrillic,
        0x485 or 0x486 => ShapingScript.Common,
        <= 0x52F => ShapingScript.Cyrillic,
        >= 0x590 and <= 0x5FF => ShapingScript.Hebrew,
        // The Arabic comma, semicolon, question mark, tatweel and Arabic-Indic digits are shared with other scripts.
        0x60C or 0x61B or 0x61F or 0x640 or >= 0x660 and <= 0x669 => ShapingScript.Common,
        >= 0x600 and <= 0x6FF or >= 0xFB50 and <= 0xFD3D or >= 0xFD50 and <= 0xFDFF or >= 0xFE70 and <= 0xFEFC => ShapingScript.Arabic,
        >= 0x1C80 and <= 0x1C8F => ShapingScript.Cyrillic,
        >= 0x1D00 and <= 0x1D25 => ShapingScript.Latin,
        >= 0x1D26 and <= 0x1D2A => ShapingScript.Greek,
        >= 0x1D2C and <= 0x1D5C => ShapingScript.Latin,
        >= 0x1D5D and <= 0x1D61 => ShapingScript.Greek,
        >= 0x1D62 and <= 0x1D65 => ShapingScript.Latin,
        >= 0x1D66 and <= 0x1D6A => ShapingScript.Greek,
        >= 0x1D6B and <= 0x1D77 => ShapingScript.Latin,
        0x1D78 => ShapingScript.Cyrillic,
        >= 0x1D79 and <= 0x1DBE => ShapingScript.Latin,
        0x1DBF => ShapingScript.Greek,
        >= 0x1E00 and <= 0x1EFF => ShapingScript.Latin,
        >= 0x1F00 and <= 0x1FFF => ShapingScript.Greek,
        0x2071 or 0x207F or >= 0x2090 and <= 0x209C or 0x212A or 0x212B or 0x2132 or 0x214E
            or >= 0x2160 and <= 0x2188 or >= 0x2C60 and <= 0x2C7F => ShapingScript.Latin,
        0x2126 => ShapingScript.Greek,
        >= 0x2DE0 and <= 0x2DFF => ShapingScript.Cyrillic,
        >= 0x2E80 and <= 0x2FDF or 0x3005 or 0x3007 or >= 0x3021 and <= 0x3029 or >= 0x3038 and <= 0x303B
            or >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF
            or >= 0x20000 and <= 0x3347F => ShapingScript.Han,
        >= 0x3041 and <= 0x3096 or >= 0x309D and <= 0x309F or >= 0x30A1 and <= 0x30FA or >= 0x30FD and <= 0x30FF
            or >= 0x31F0 and <= 0x31FF or >= 0x32D0 and <= 0x32FE or >= 0x3300 and <= 0x3357
            or >= 0xFF66 and <= 0xFF6F or >= 0xFF71 and <= 0xFF9D or >= 0x1B000 and <= 0x1B2FF => ShapingScript.Kana,
        >= 0x1100 and <= 0x11FF or >= 0x3131 and <= 0x318E or >= 0x3200 and <= 0x321E or >= 0x3260 and <= 0x327E
            or >= 0xAC00 and <= 0xD7A3 or >= 0xFFA0 and <= 0xFFDC => ShapingScript.Hangul,
        >= 0x3105 and <= 0x312F or >= 0x31A0 and <= 0x31BF => ShapingScript.Bopomofo,
        >= 0xA000 and <= 0xA4C6 => ShapingScript.Yi,
        >= 0xFB00 and <= 0xFB06 or >= 0xFF21 and <= 0xFF3A or >= 0xFF41 and <= 0xFF5A => ShapingScript.Latin,
        _ => ShapingScript.Common,
    };
}

/// <summary>The shaping switches a text style carries and the OpenType feature groups they leave on.</summary>
internal static class TextShaping
{
    /// <summary>TextStyle.Shaping bit: font-kerning:none.</summary>
    internal const byte NoKerning = 1;
    /// <summary>TextStyle.Shaping bit: text-rendering:optimizeSpeed, which turns Chrome's default ligatures off.</summary>
    internal const byte OptimizeSpeed = 2;
    /// <summary>
    /// TextStyle.Shaping bit: a synthesised capital of a lowercase letter. Chrome shapes these apart from the
    /// letters that were capitals already, so all-small-caps does not kern the two with each other.
    /// </summary>
    internal const byte FromLowercase = 64;
    // The bits between select the font's own capital variants: FontLayout's smcp, c2sc, pcap and c2pc groups.
    private const int CapsShift = 2;

    /// <summary>
    /// The TextStyle.Shaping bits that make <paramref name="font"/> draw its own small or petite capitals for a
    /// font-variant-caps value, or 0 when Chrome synthesises them (Blink's OpenTypeCapsSupport): petite capitals
    /// fall back to the font's small capitals, and all-* needs both the lowercase and the capital feature.
    /// </summary>
    internal static byte NativeCaps(PdfFont? font, FontVariantCaps caps, ShapingScript script)
    {
        if (font?.Layout is not { } layout) return 0;
        var features = layout.Plan(script).Features;
        const ushort small = FontLayout.SmallCaps, allSmall = FontLayout.SmallCaps | FontLayout.CapitalsToSmallCaps,
            petite = FontLayout.PetiteCaps, allPetite = FontLayout.PetiteCaps | FontLayout.CapitalsToPetiteCaps;
        ushort Pick(ushort wanted) => (features & wanted) == wanted ? wanted : (ushort)0;
        var chosen = caps switch
        {
            FontVariantCaps.SmallCaps => Pick(small),
            FontVariantCaps.AllSmallCaps => Pick(allSmall),
            FontVariantCaps.PetiteCaps => Pick(petite) is var own and not 0 ? own : Pick(small),
            FontVariantCaps.AllPetiteCaps => Pick(allPetite) is var own and not 0 ? own : Pick(allSmall),
            _ => (ushort)0,
        };
        return (byte)(chosen >> CapsShift);
    }

    /// <summary>Whether the font's own capitals draw this letter as several glyphs, as ß as two small capitals S.</summary>
    internal static bool CapsSplit(PdfFont font, byte nativeCaps, ShapingScript script, int scalar) =>
        font.Layout is { } layout && layout.Splits(layout.Plan(script), (ushort)(nativeCaps << CapsShift), font.GlyphFor(scalar));

    /// <summary>
    /// The feature groups Chrome (Blink's FontFeatures) applies for a style: kerning unless font-kerning is none
    /// (auto and normal both kern in print); liga, clig and calt unless letter-spacing is not zero or
    /// text-rendering is optimizeSpeed.
    /// </summary>
    internal static ushort Features(TextStyle style)
    {
        var features = (ushort)(FontLayout.Required | (style.Shaping & ~(NoKerning | OptimizeSpeed | FromLowercase)) << CapsShift);
        if ((style.Shaping & NoKerning) == 0) features |= FontLayout.Kerning;
        if (style.LetterSpacing == 0 && (style.Shaping & OptimizeSpeed) == 0) features |= FontLayout.CommonLigatures | FontLayout.Contextual;
        return features;
    }

    /// <summary>
    /// Whether two glyphs are shaped together: Blink shapes across element boundaries only while the font (face,
    /// synthetic style, size, letter- and word-spacing and features) stays the same.
    /// </summary>
    internal static bool SameFont(in TextLines.Glyph a, in TextLines.Glyph b)
    {
        if (!ReferenceEquals(a.Font, b.Font)) return false;
        if (ReferenceEquals(a.Style, b.Style)) return true;
        return a.Style.FontSize == b.Style.FontSize && a.Style.LetterSpacing == b.Style.LetterSpacing
            && a.Style.WordSpacing == b.Style.WordSpacing && ((a.Style.Shaping ^ b.Style.Shaping) & FromLowercase) == 0
            && Features(a.Style) == Features(b.Style);
    }

    [ThreadStatic] private static List<TextLines.Glyph>? runGlyphs;

    /// <summary>
    /// Shapes the text of one placed run (one font and style) on its own, exactly as the line wrapper shaped it,
    /// into a reused per-thread list (one glyph per scalar, in reading order; read it before the next call).
    /// </summary>
    internal static List<TextLines.Glyph> ShapeRun(PdfFont font, TextStyle style, string text)
    {
        var glyphs = runGlyphs ??= [];
        glyphs.Clear();
        foreach (var rune in text.EnumerateRunes())
        {
            var glyph = font.GlyphFor(rune.Value);
            glyphs.Add(new TextLines.Glyph(rune.Value, style, font, glyph == 0 ? 0 : font.Width1000(glyph)));
        }
        if (Bidi.IsRightToLeft(text))
            for (var i = 0; i < glyphs.Count; i++) glyphs[i] = glyphs[i].AtLevel(1);
        var chunker = default(ShapingChunker);
        chunker.Advance(glyphs, complete: true);
        return glyphs;
    }

    /// <summary>The extra advance kerning and ligatures give a short text drawn in one font, in points (list markers).</summary>
    internal static double AdvanceChange(PdfFont font, TextStyle style, string text)
    {
        if (font.Layout is null) return 0;
        var change = 0d;
        foreach (var glyph in ShapeRun(font, style, text))
        {
            var natural = font.GlyphFor(glyph.Scalar);
            change += glyph.Width1000 + glyph.Kern1000 - (natural == 0 ? 0 : font.Width1000(natural));
        }
        return change * style.FontSize / 1000;
    }
}

/// <summary>
/// Shapes a growing list of glyphs as they are read, in closed ranges: a range ends where Blink stops shaping
/// text together (another font, size, spacing or feature set, another script or bidi level, a tab, a line break, an inline
/// image, an inline box edge that takes room) or after a space no lookup of the font can see, which gives what
/// shaping the whole text would. Default-ignorable characters and zero-width box edges are stepped over.
/// Glyphs before <see cref="Shaped"/> are final. No allocation per glyph: one per-thread slot array is reused.
/// </summary>
internal struct ShapingChunker
{
    private enum Role : byte { Boundary, Transparent, Shapable }
    private int shaped, scan;
    private TextLines.Glyph key;
    private bool hasKey;
    private ShapingScript script;
    private bool scriptKnown;
    // The last answer of FollowingScript and where its scan stopped: it holds for every range that ends before there.
    private ShapingScript following;
    private int followingEnd;
    [ThreadStatic] private static ShapeSlot[]? slots;

    /// <summary>Glyphs before this index are shaped and final.</summary>
    internal readonly int Shaped => shaped;

    /// <summary>Moves the indices after the list dropped its first <paramref name="removed"/> glyphs.</summary>
    internal void Rebase(int removed) { shaped -= removed; scan -= removed; followingEnd -= removed; }

    /// <summary>Shapes again from <paramref name="at"/>, whose glyphs were reset to their natural form, keeping the script context.</summary>
    internal void Restart(int at) { shaped = scan = at; hasKey = false; followingEnd = 0; }

    private static Role RoleOf(in TextLines.Glyph glyph)
    {
        if (glyph.Kind == TextLines.GlyphKind.Text)
        {
            if (TextLines.IsInvisible(glyph.Scalar)) return Role.Transparent;
            if (glyph.Scalar is 9 or 10 || glyph.ShapeBreak) return Role.Boundary;
            return glyph.Font?.Layout is null ? Role.Boundary : Role.Shapable;
        }
        return glyph.IsBoxEdge && glyph.Width1000 == 0 ? Role.Transparent : Role.Boundary;
    }

    /// <summary>Shapes glyphs [<paramref name="from"/>, <paramref name="to"/>) on their own, as text that ends there.</summary>
    internal static void ShapeRange(List<TextLines.Glyph> glyphs, int from, int to)
    {
        var range = default(ShapingChunker);
        range.shaped = range.scan = from;
        range.Advance(glyphs, complete: true, to);
    }

    /// <summary>Shapes every range whose end has been read; with <paramref name="complete"/>, the rest as well.</summary>
    internal void Advance(List<TextLines.Glyph> glyphs, bool complete) => Advance(glyphs, complete, glyphs.Count);

    private void Advance(List<TextLines.Glyph> glyphs, bool complete, int limit)
    {
        var i = scan;
        for (; i < limit; i++)
        {
            var glyph = glyphs[i];
            var role = RoleOf(glyph);
            if (role == Role.Boundary)
            {
                Flush(glyphs, i);
                shaped = i + 1; hasKey = false; scriptKnown = false;
                continue;
            }
            if (role == Role.Transparent) continue;
            if (hasKey && !TextShaping.SameFont(key, glyph))
            {
                Flush(glyphs, i);
                shaped = i; scriptKnown = false;
            }
            if (hasKey && key.Level != glyph.Level)
            {
                // Another direction: the script carries over, and text before any letter takes the next one's.
                Flush(glyphs, i);
                shaped = i;
            }
            key = glyph; hasKey = true;
            var glyphScript = ShapingScripts.Of(glyph.Scalar);
            if (glyphScript != ShapingScript.Common)
            {
                if (scriptKnown && glyphScript != script)
                {
                    Flush(glyphs, i);
                    shaped = i;
                    // The run painted here has to be shaped apart from the space before it as well.
                    if (ShapingScripts.IsRightToLeft(script) || ShapingScripts.IsRightToLeft(glyphScript))
                        glyphs[i] = glyph with { Shaping = (byte)(glyph.Shaping | TextLines.Glyph.ScriptMark) };
                }
                script = glyphScript; scriptKnown = true;
            }
            if (glyph.Scalar == 32 && scriptKnown && glyph.Font!.Layout!.Plan(script).SpaceInert)
            {
                Flush(glyphs, i + 1);
                shaped = i + 1;
            }
        }
        scan = i;
        if (complete)
        {
            Flush(glyphs, limit);
            shaped = scan = limit;
        }
    }

    // Shapes glyphs [shaped, end): one font, style and script.
    private void Flush(List<TextLines.Glyph> glyphs, int end)
    {
        var first = -1;
        for (var k = shaped; k < end; k++)
            if (RoleOf(glyphs[k]) == Role.Shapable) { first = k; break; }
        if (first < 0) return;
        var font = glyphs[first].Font!;
        var layout = font.Layout!;
        var length = end - shaped;
        var buffer = slots;
        if (buffer is null || buffer.Length < length) slots = buffer = new ShapeSlot[Math.Max(length, Math.Max(64, (buffer?.Length ?? 0) * 2))];
        var span = buffer.AsSpan(0, length);
        var used = scriptKnown ? script : end < glyphs.Count && !glyphs[end].IsBoxEdge && glyphs[end].Level != glyphs[first].Level ? FollowingScript(glyphs, end) : ShapingScript.Common;
        var plan = layout.Plan(used);
        var rightToLeft = (glyphs[first].Level & 1) != 0;
        for (var k = 0; k < length; k++)
        {
            var glyph = glyphs[shaped + k];
            ref var slot = ref span[k];
            slot = default;
            slot.Index = shaped + k;
            slot.Scalar = glyph.Scalar;
            if (RoleOf(glyph) == Role.Shapable)
            {
                slot.Glyph = font.GlyphFor(rightToLeft ? Bidi.Mirror(glyph.Scalar) : glyph.Scalar);
                if (slot.Glyph == 0 && glyph.Font!.GlyphFor(glyph.Scalar) != 0)
                    throw new FactsPdfException("FPDF1504", $"Font {font.PostScriptName} has no glyph for U+{Bidi.Mirror(glyph.Scalar):X4}, the mirror image of U+{glyph.Scalar:X4} that right-to-left text draws.", glyph.SourceOffset);
                // HarfBuzz gives such a glyph no advance and hangs it on the letter before it (U+0674 in Times New Roman).
                if (glyph.Scalar >= 0x0590 && glyph.Level > 0 && layout.IsMark(slot.Glyph))
                    throw new FactsPdfException("FPDF1305", $"U+{glyph.Scalar:X4} is a combining mark in font {font.PostScriptName}, which needs mark positioning.", glyph.SourceOffset);
                if (Bidi.Joining(glyph.Scalar) != JoiningType.None) slot.Form = FormOf(glyphs, shaped + k, shaped, end, plan);
                slot.Advance1000 = slot.Glyph == 0 ? 0 : font.Width1000(slot.Glyph);
            }
            else
            {
                slot.Glyph = 0xFFFF;
                slot.Flags = glyph.Kind == TextLines.GlyphKind.Text && glyph.Scalar == 0x200C ? ShapeSlot.NonJoiner : ShapeSlot.Skip;
            }
        }
        layout.Shape(plan, (ushort)(TextShaping.Features(glyphs[first].Style) | (rightToLeft ? FontLayout.RightToLeft : FontLayout.LeftToRight)), span);
        foreach (ref readonly var slot in span)
        {
            if ((slot.Flags & (ShapeSlot.Skip | ShapeSlot.NonJoiner)) != 0) continue;
            var glyph = glyphs[slot.Index];
            glyphs[slot.Index] = glyph with
            {
                GlyphId = slot.Glyph,
                Width1000 = slot.Advance1000,
                Kern1000 = (float)slot.Kern1000,
                Shaping = (byte)((glyph.Shaping & (TextLines.Glyph.BreakMark | TextLines.Glyph.LevelMask | TextLines.Glyph.ScriptMark)) | ((slot.Flags & ShapeSlot.Tail) != 0 ? TextLines.Glyph.TailMark : 0)),
            };
        }
    }

    // The first letter's script after a range that has none, up to where shaping stops.
    private ShapingScript FollowingScript(List<TextLines.Glyph> glyphs, int from)
    {
        if (from <= followingEnd) return following;
        following = ShapingScript.Common;
        for (followingEnd = from; followingEnd < glyphs.Count && RoleOf(glyphs[followingEnd]) != Role.Boundary; followingEnd++)
            if (RoleOf(glyphs[followingEnd]) == Role.Shapable && ShapingScripts.Of(glyphs[followingEnd].Scalar) is var script and not ShapingScript.Common)
            {
                following = script;
                break;
            }
        return following;
    }

    // The positional form of an Arabic letter, from the letters it joins. Chrome joins letters across a change of
    // font or an inline box edge that takes room, where the two are shaped apart: that fails here.
    private static ushort FormOf(List<TextLines.Glyph> glyphs, int at, int start, int end, ShapingPlan plan)
    {
        var before = JoinedNeighbour(glyphs, at, -1);
        var after = Bidi.Joining(glyphs[at].Scalar) == JoiningType.Dual ? JoinedNeighbour(glyphs, at, 1) : -1;
        if (before >= 0 && before < start || after >= end) throw new FactsPdfException("FPDF1305",
            $"U+{glyphs[at].Scalar:X4} joins an Arabic letter in another font or style, or across the edge of an inline box, which FactsPDF does not implement. Give the whole word one style.", glyphs[at].SourceOffset);
        // Without these features HarfBuzz composes the forms from the presentation form characters.
        if ((plan.Features & FontLayout.Final) == 0) throw new FactsPdfException("FPDF1305",
            $"U+{glyphs[at].Scalar:X4} needs the Arabic joining features (init, medi, fina), which font {glyphs[at].Font!.PostScriptName} does not have. Supply a font with OpenType Arabic shaping.", glyphs[at].SourceOffset);
        return before >= 0 ? after >= 0 ? FontLayout.Medial : FontLayout.Final : after >= 0 ? FontLayout.Initial : FontLayout.Isolated;
    }

    // The letter a letter joins on one side, or -1. Default-ignorable characters and box edges lie between
    // joined letters, except the zero width non-joiner, which parts them.
    private static int JoinedNeighbour(List<TextLines.Glyph> glyphs, int at, int step)
    {
        for (var i = at + step; i >= 0 && i < glyphs.Count; i += step)
        {
            var glyph = glyphs[i];
            if (glyph.IsBoxEdge) continue;
            if (glyph.Kind != TextLines.GlyphKind.Text || glyph.Scalar == TextLines.ZeroWidthNonJoiner) return -1;
            if (glyph.Scalar == 0x200D) throw new FactsPdfException("FPDF1305", "U+200D ZERO WIDTH JOINER beside an Arabic letter is not supported.", glyph.SourceOffset);
            if (TextLines.IsInvisible(glyph.Scalar)) continue;
            var joining = Bidi.Joining(glyph.Scalar);
            return joining == JoiningType.Dual || step > 0 && joining == JoiningType.Right ? i : -1;
        }
        return -1;
    }
}
