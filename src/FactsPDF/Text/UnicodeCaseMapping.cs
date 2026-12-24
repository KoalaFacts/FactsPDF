using System.Globalization;
using System.Text;

namespace FactsPDF;

/// <summary>
/// The language-sensitive case mapping rules Chrome applies for text-transform (Blink's CaseMap over
/// ICU): Turkic (<c>tr</c>, <c>az</c>), Lithuanian (<c>lt</c>) and Greek (<c>el</c>) differ from the root
/// rules; every other language, and text without a language, uses the root rules.
/// </summary>
internal enum CaseLanguage : byte { Root, Turkic, Lithuanian, Greek }

/// <summary>
/// The scalars text-transform turns one source scalar into: one to three (ICU full case mappings expand
/// at most to three, as U+1FB7 to U+0391 U+0342 U+0399), zero meaning absent.
/// </summary>
internal readonly record struct CaseMapped(int First, int Second = 0, int Third = 0);

/// <summary>
/// The word-boundary state capitalize needs: the Unicode word break classes (UAX #29, with ICU's root
/// tailoring) of the last two characters that are not ignored by rule WB4.
/// </summary>
internal struct CaseWordState
{
    private UnicodeCaseMapping.WordClass previous, beforePrevious;

    /// <summary>Starts a new word segmentation context: a line break, a br or an atomic inline.</summary>
    internal void Reset() { previous = beforePrevious = UnicodeCaseMapping.WordClass.None; }

    /// <summary>Whether a word starts at <paramref name="scalar"/>, then records it as the latest character.</summary>
    internal bool StartsWord(int scalar)
    {
        var current = UnicodeCaseMapping.Classify(scalar);
        // WB4: extending and format characters attach to what precedes them.
        if (current == UnicodeCaseMapping.WordClass.Ignored) return false;
        var starts = current != UnicodeCaseMapping.WordClass.ALetter
            || !(previous is UnicodeCaseMapping.WordClass.ALetter or UnicodeCaseMapping.WordClass.Numeric
                    or UnicodeCaseMapping.WordClass.ExtendNumLet // WB5, WB10, WB13b
                || previous is UnicodeCaseMapping.WordClass.MidLetter or UnicodeCaseMapping.WordClass.MidNumLet
                    && beforePrevious == UnicodeCaseMapping.WordClass.ALetter); // WB6/WB7
        beforePrevious = previous;
        previous = current;
        return starts;
    }
}

/// <summary>
/// Chrome's text-transform case conversion. uppercase and lowercase are ICU's full, context-sensitive
/// string case mappings (u_strToUpper/u_strToLower): SpecialCasing.txt expansions such as ß to SS and the
/// ligature ﬁ to FI, the final form of Greek capital sigma, and the Turkic and Lithuanian rules for the
/// element's language. capitalize, as Blink implements it, maps only the first character of each word
/// (UAX #29 word boundaries) to its simple titlecase (u_totitle) and leaves the rest untouched, for every
/// language: ß and the ligatures stay as they are, DŽ becomes the titlecase Dž.
/// </summary>
/// <remarks>
/// Mappings that produce a combining mark (ǰ to J + U+030C, Lithuanian dotted i) and Greek-language
/// uppercasing (which removes accents) need text processing FactsPDF does not implement, and fail
/// <c>FPDF1305</c> instead of printing other text than Chrome.
/// </remarks>
internal static class UnicodeCaseMapping
{
    internal enum WordClass : byte { None, Other, ALetter, Numeric, MidLetter, MidNumLet, ExtendNumLet, Katakana, Ignored }

    private const int GreekCapitalSigma = 0x03A3, GreekSmallFinalSigma = 0x03C2, CombiningDotAbove = 0x0307;

    /// <summary>The case language of a BCP 47 tag, matched as Blink's CaseMap::Locale does (language subtag only).</summary>
    internal static CaseLanguage LanguageOf(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return CaseLanguage.Root;
        static bool Is(string tag, string language) => tag.StartsWith(language, StringComparison.OrdinalIgnoreCase)
            && (tag.Length == language.Length || tag[language.Length] is '-' or '_' or '@');
        return Is(tag, "tr") || Is(tag, "az") ? CaseLanguage.Turkic
            : Is(tag, "lt") ? CaseLanguage.Lithuanian
            : Is(tag, "el") ? CaseLanguage.Greek
            : CaseLanguage.Root;
    }

    /// <summary>
    /// Converts the scalar at <paramref name="start"/>..<paramref name="end"/> of <paramref name="text"/>
    /// (the text around it is the context of the final sigma rule, as ICU sees one text node).
    /// </summary>
    internal static CaseMapped Apply(TextTransform transform, CaseLanguage language, int scalar, bool startsWord,
        string text, int start, int end, int sourceOffset)
    {
        var mapped = transform switch
        {
            TextTransform.Uppercase => Upper(scalar, language, sourceOffset),
            TextTransform.Lowercase => Lower(scalar, language, text, start, end),
            TextTransform.Capitalize => startsWord ? new CaseMapped(Title(scalar)) : new CaseMapped(scalar),
            _ => new CaseMapped(scalar)
        };
        if (IsCombining(mapped.Second) || IsCombining(mapped.Third))
            throw new FactsPdfException("FPDF1305",
                $"text-transform turns U+{scalar:X4} into a letter with a combining mark (U+{(IsCombining(mapped.Second) ? mapped.Second : mapped.Third):X4}), which needs mark positioning; shaping is not implemented.",
                sourceOffset);
        return mapped;
    }

    /// <summary>
    /// The capitals a synthesised small capital prints. Rules that are not implemented do not fail here: Greek keeps
    /// its accents, and a letter whose capital needs a combining mark (ΐ) uses its simple mapping, itself if it has none.
    /// </summary>
    internal static CaseMapped SmallCapital(int scalar, CaseLanguage language, int sourceOffset)
    {
        var mapped = Upper(scalar, language == CaseLanguage.Greek ? CaseLanguage.Root : language, sourceOffset);
        return IsCombining(mapped.Second) || IsCombining(mapped.Third) ? new(Rune.ToUpperInvariant(new Rune(scalar)).Value) : mapped;
    }

    /// <summary>A whole string as text-transform prints it, as one word segmentation context (a list marker).</summary>
    internal static string Transform(string text, TextTransform transform, CaseLanguage language, int sourceOffset)
    {
        if (transform == TextTransform.None) return text;
        var result = new StringBuilder(text.Length + 4);
        var words = default(CaseWordState);
        for (var at = 0; at < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(at), out var rune, out var consumed) != System.Buffers.OperationStatus.Done)
                throw new FactsPdfException("FPDF1304", "Invalid UTF-16 text; unpaired surrogate.", sourceOffset);
            var mapped = Apply(transform, language, rune.Value, words.StartsWord(rune.Value), text, at, at + consumed, sourceOffset);
            at += consumed;
            result.Append(char.ConvertFromUtf32(mapped.First));
            if (mapped.Second != 0) result.Append(char.ConvertFromUtf32(mapped.Second));
            if (mapped.Third != 0) result.Append(char.ConvertFromUtf32(mapped.Third));
        }
        return result.ToString();
    }

    private static CaseMapped Upper(int scalar, CaseLanguage language, int sourceOffset)
    {
        // Turkic: i uppercases to the dotted capital İ.
        if (scalar < 0x80) return new(language == CaseLanguage.Turkic && scalar == 'i' ? 0x0130 : scalar is >= 'a' and <= 'z' ? scalar - 0x20 : scalar);
        if (language == CaseLanguage.Greek && HasGreekDiacritic(scalar))
            throw new FactsPdfException("FPDF1305",
                $"Greek-language (lang=el) uppercasing removes the accents of U+{scalar:X4} as Chrome's ICU does; that rule is not implemented.",
                sourceOffset);
        var special = SpecialUpper(scalar);
        if (special.First != 0) return special;
        return new(SimpleUpper(scalar));
    }

    private static CaseMapped Lower(int scalar, CaseLanguage language, string text, int start, int end)
    {
        // Turkic: I lowercases to the dotless ı.
        if (scalar < 0x80)
            return new(language == CaseLanguage.Turkic && scalar == 'I' ? 0x0131 : scalar is >= 'A' and <= 'Z' ? scalar + 0x20 : scalar);
        switch (scalar)
        {
            // Root: İ lowercases to i with a combining dot above; Turkic to a plain i.
            case 0x0130: return language == CaseLanguage.Turkic ? new('i') : new('i', CombiningDotAbove);
            case GreekCapitalSigma when IsFinalSigma(text, start, end): return new(GreekSmallFinalSigma);
        }
        if (language == CaseLanguage.Lithuanian)
            switch (scalar)
            {
                // Lithuanian keeps the dot of i under a grave, acute or tilde (SpecialCasing.txt).
                case 0x00CC: return new('i', CombiningDotAbove, 0x0300);
                case 0x00CD: return new('i', CombiningDotAbove, 0x0301);
                case 0x0128: return new('i', CombiningDotAbove, 0x0303);
            }
        return new(Rune.IsValid(scalar) ? Rune.ToLowerInvariant(new Rune(scalar)).Value : scalar);
    }

    /// <summary>The simple titlecase mapping (u_totitle), which differs from the simple uppercase only for the
    /// four Latin digraphs and the Georgian Mkhedruli letters, whose titlecase is themselves.</summary>
    internal static int Title(int scalar) => scalar switch
    {
        >= 'a' and <= 'z' => scalar - 0x20,
        < 0x80 => scalar,
        >= 0x01C4 and <= 0x01C6 => 0x01C5,
        >= 0x01C7 and <= 0x01C9 => 0x01C8,
        >= 0x01CA and <= 0x01CC => 0x01CB,
        >= 0x01F1 and <= 0x01F3 => 0x01F2,
        >= 0x10D0 and <= 0x10FA or >= 0x10FD and <= 0x10FF => scalar,
        _ => SimpleUpper(scalar)
    };

    // ICU's simple uppercase. .NET keeps dotless i and long s unchanged in its invariant casing (a Windows
    // compatibility rule); ICU and Chrome map them to I and S.
    private static int SimpleUpper(int scalar) => scalar switch
    {
        0x0131 => 'I',
        0x017F => 'S',
        _ => Rune.IsValid(scalar) ? Rune.ToUpperInvariant(new Rune(scalar)).Value : scalar
    };

    // The unconditional uppercase expansions of SpecialCasing.txt.
    private static CaseMapped SpecialUpper(int s) => s switch
    {
        0x00DF => new(0x0053, 0x0053),
        0x0149 => new(0x02BC, 0x004E),
        0x01F0 => new(0x004A, 0x030C),
        0x0390 => new(0x0399, 0x0308, 0x0301),
        0x03B0 => new(0x03A5, 0x0308, 0x0301),
        0x0587 => new(0x0535, 0x0552),
        0x1E96 => new(0x0048, 0x0331),
        0x1E97 => new(0x0054, 0x0308),
        0x1E98 => new(0x0057, 0x030A),
        0x1E99 => new(0x0059, 0x030A),
        0x1E9A => new(0x0041, 0x02BE),
        0x1F50 => new(0x03A5, 0x0313),
        0x1F52 => new(0x03A5, 0x0313, 0x0300),
        0x1F54 => new(0x03A5, 0x0313, 0x0301),
        0x1F56 => new(0x03A5, 0x0313, 0x0342),
        >= 0x1F80 and <= 0x1F87 => new(s - 0x1F80 + 0x1F08, 0x0399),
        >= 0x1F88 and <= 0x1F8F => new(s - 0x1F88 + 0x1F08, 0x0399),
        >= 0x1F90 and <= 0x1F97 => new(s - 0x1F90 + 0x1F28, 0x0399),
        >= 0x1F98 and <= 0x1F9F => new(s - 0x1F98 + 0x1F28, 0x0399),
        >= 0x1FA0 and <= 0x1FA7 => new(s - 0x1FA0 + 0x1F68, 0x0399),
        >= 0x1FA8 and <= 0x1FAF => new(s - 0x1FA8 + 0x1F68, 0x0399),
        0x1FB2 => new(0x1FBA, 0x0399),
        0x1FB3 or 0x1FBC => new(0x0391, 0x0399),
        0x1FB4 => new(0x0386, 0x0399),
        0x1FB6 => new(0x0391, 0x0342),
        0x1FB7 => new(0x0391, 0x0342, 0x0399),
        0x1FC2 => new(0x1FCA, 0x0399),
        0x1FC3 or 0x1FCC => new(0x0397, 0x0399),
        0x1FC4 => new(0x0389, 0x0399),
        0x1FC6 => new(0x0397, 0x0342),
        0x1FC7 => new(0x0397, 0x0342, 0x0399),
        0x1FD2 => new(0x0399, 0x0308, 0x0300),
        0x1FD3 => new(0x0399, 0x0308, 0x0301),
        0x1FD6 => new(0x0399, 0x0342),
        0x1FD7 => new(0x0399, 0x0308, 0x0342),
        0x1FE2 => new(0x03A5, 0x0308, 0x0300),
        0x1FE3 => new(0x03A5, 0x0308, 0x0301),
        0x1FE4 => new(0x03A1, 0x0313),
        0x1FE6 => new(0x03A5, 0x0342),
        0x1FE7 => new(0x03A5, 0x0308, 0x0342),
        0x1FF2 => new(0x1FFA, 0x0399),
        0x1FF3 or 0x1FFC => new(0x03A9, 0x0399),
        0x1FF4 => new(0x038F, 0x0399),
        0x1FF6 => new(0x03A9, 0x0342),
        0x1FF7 => new(0x03A9, 0x0342, 0x0399),
        0xFB00 => new(0x0046, 0x0046),
        0xFB01 => new(0x0046, 0x0049),
        0xFB02 => new(0x0046, 0x004C),
        0xFB03 => new(0x0046, 0x0046, 0x0049),
        0xFB04 => new(0x0046, 0x0046, 0x004C),
        0xFB05 or 0xFB06 => new(0x0053, 0x0054),
        0xFB13 => new(0x0544, 0x0546),
        0xFB14 => new(0x0544, 0x0535),
        0xFB15 => new(0x0544, 0x053B),
        0xFB16 => new(0x054E, 0x0546),
        0xFB17 => new(0x0544, 0x053D),
        _ => default
    };

    // Greek letters whose Greek-language uppercase drops a tonos, dialytika or other diacritic (ICU's
    // GreekUpper): the accented letters of the Greek block and the whole Greek Extended block.
    private static bool HasGreekDiacritic(int scalar) => scalar is 0x0386 or >= 0x0388 and <= 0x038A or 0x038C
        or >= 0x038E and <= 0x0390 or >= 0x03AA and <= 0x03B0 or >= 0x03CA and <= 0x03CE or >= 0x1F00 and <= 0x1FFF;

    // Final_Sigma (Unicode 3.13): a cased letter before (skipping case-ignorable characters) and no cased
    // letter after, within the text ICU lowercases.
    private static bool IsFinalSigma(string text, int start, int end)
    {
        var before = false;
        for (var at = start; at > 0;)
        {
            var rune = RuneBefore(text, ref at);
            if (IsCaseIgnorable(rune)) continue;
            before = IsCased(rune);
            break;
        }
        if (!before) return false;
        for (var at = end; at < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(at), out var rune, out var consumed) != System.Buffers.OperationStatus.Done) return true;
            at += consumed;
            if (IsCaseIgnorable(rune.Value)) continue;
            return !IsCased(rune.Value);
        }
        return true;
    }

    private static int RuneBefore(string text, ref int at)
    {
        if (Rune.DecodeLastFromUtf16(text.AsSpan(0, at), out var rune, out var consumed) != System.Buffers.OperationStatus.Done)
        { at = 0; return 0; }
        at -= consumed;
        return rune.Value;
    }

    /// <summary>Unicode's Cased property: letters with case, plus the cased letter numbers and symbols.</summary>
    internal static bool IsCased(int scalar)
    {
        if (!Rune.IsValid(scalar)) return false;
        return Rune.GetUnicodeCategory(new Rune(scalar)) is UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter
                or UnicodeCategory.TitlecaseLetter
            || scalar is 0x00AA or 0x00BA or >= 0x02B0 and <= 0x02B8 or 0x02C0 or 0x02C1 or >= 0x02E0 and <= 0x02E4
                or 0x0345 or 0x037A or >= 0x2160 and <= 0x217F or >= 0x24B6 and <= 0x24E9;
    }

    /// <summary>Unicode's Case_Ignorable property: marks, format characters, modifier letters and symbols, and the
    /// word-internal punctuation (Word_Break MidLetter, MidNumLet and Single_Quote).</summary>
    internal static bool IsCaseIgnorable(int scalar)
    {
        if (!Rune.IsValid(scalar)) return false;
        return scalar is '\'' or '.' or ':' or 0x00B7 or 0x0387 or 0x055F or 0x05F4 or 0x2018 or 0x2019 or 0x2024 or 0x2027
                or 0xFE13 or 0xFE52 or 0xFE55 or 0xFF07 or 0xFF0E or 0xFF1A
            || Rune.GetUnicodeCategory(new Rune(scalar)) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark
                or UnicodeCategory.Format or UnicodeCategory.ModifierLetter or UnicodeCategory.ModifierSymbol;
    }

    private static bool IsCombining(int scalar) => scalar != 0 && Rune.IsValid(scalar)
        && Rune.GetUnicodeCategory(new Rune(scalar)) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
            or UnicodeCategory.EnclosingMark;

    /// <summary>
    /// The UAX #29 word break class of a scalar, as far as finding the first letter of a word needs it,
    /// with ICU's root tailoring (the colons are not MidLetter; Han, Hiragana and Katakana are no letters).
    /// </summary>
    internal static WordClass Classify(int scalar)
    {
        switch (scalar)
        {
            case '\'' or '.' or 0x2018 or 0x2019 or 0x2024 or 0xFE52 or 0xFF07 or 0xFF0E: return WordClass.MidNumLet;
            case 0x00B7 or 0x0387 or 0x055F or 0x05F4 or 0x2027 or 0xFE13: return WordClass.MidLetter;
            case '_' or 0x202F or 0x203F or 0x2040 or 0x2054 or 0xFE33 or 0xFE34 or >= 0xFE4D and <= 0xFE4F or 0xFF3F:
                return WordClass.ExtendNumLet;
            case 0x200D or 0x200C or >= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF: return WordClass.Ignored;
            case 0x200B or 0x2028 or 0x2029: return WordClass.Other;
            case >= 0x3031 and <= 0x3035 or 0x309B or 0x309C or >= 0x30A0 and <= 0x30FA or >= 0x30FC and <= 0x30FF
                or >= 0x31F0 and <= 0x31FF or >= 0x32D0 and <= 0x32FE or >= 0x3300 and <= 0x3357 or >= 0xFF66 and <= 0xFF9D
                or 0x1B000:
                return WordClass.Katakana;
            // Han ideographs and Hiragana are segmented by ICU's dictionary, never joined to letters.
            case >= 0x2E80 and <= 0x2FDF or >= 0x3005 and <= 0x3007 or >= 0x3021 and <= 0x3029 or >= 0x3038 and <= 0x303B
                or >= 0x3041 and <= 0x309F or >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF or >= 0xF900 and <= 0xFAFF
                or >= 0x1B001 and <= 0x1B2FF or >= 0x20000 and <= 0x3347F:
                return WordClass.Other;
            // Modifier symbols that UAX #29 counts as letters.
            case >= 0x02C2 and <= 0x02C5 or >= 0x02D2 and <= 0x02D7 or 0x02DE or 0x02DF or >= 0x02E5 and <= 0x02EB or 0x02ED
                or >= 0x02EF and <= 0x02FF or >= 0x24B6 and <= 0x24E9:
                return WordClass.ALetter;
        }
        if (!Rune.IsValid(scalar)) return WordClass.Other;
        return Rune.GetUnicodeCategory(new Rune(scalar)) switch
        {
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.LetterNumber => WordClass.ALetter,
            UnicodeCategory.DecimalDigitNumber => WordClass.Numeric,
            UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark
                or UnicodeCategory.Format => WordClass.Ignored,
            _ => WordClass.Other
        };
    }
}
