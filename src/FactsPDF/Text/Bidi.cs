using System.Globalization;
using System.Text;

namespace FactsPDF;

/// <summary>How an Arabic letter joins its neighbours (Unicode Joining_Type).</summary>
internal enum JoiningType : byte { None, Right, Dual }

/// <summary>
/// Right-to-left text: the embedding levels of the Unicode Bidirectional
/// Algorithm (UAX #9) for text without explicit direction controls (they are refused), the mirrored characters
/// and the joining types of Arabic letters.
/// </summary>
internal static class Bidi
{
    // The bracket pairs of rule N0 come first; the rest are only mirrored.
    private const string Mirrored = "()[]{}<>\u00AB\u00BB\u2039\u203A\u2264\u2265";
    private const int BracketCharacters = 6;
    private const int MaxOpenBrackets = 63;

    /// <summary>Whether a scalar is a right-to-left letter (class R or AL).</summary>
    internal static bool IsRightToLeft(int scalar) => scalar >= 0x0590 && BidiData.Of(scalar) is BidiClass.R or BidiClass.AL;

    /// <summary>Whether text may hold a right-to-left letter: a quick test that never misses one.</summary>
    internal static bool MayHoldRightToLeft(ReadOnlySpan<char> text)
    {
        // A plain loop: the generic range searches box their bounds until the runtime has optimised them.
        foreach (var character in text)
            if (character >= '\u0590' && character is <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFC') return true;
        return false;
    }

    /// <summary>Whether the text of one placed run is written right to left: a run has one direction, which its letters show.</summary>
    internal static bool IsRightToLeft(string text)
    {
        if (!MayHoldRightToLeft(text)) return false;
        foreach (var character in text) if (IsRightToLeft((int)character)) return true;
        return false;
    }

    /// <summary>The character drawn for a scalar in right-to-left text: brackets and quotation marks turn around.</summary>
    internal static int Mirror(int scalar)
    {
        var at = scalar > 0xFFFF ? -1 : Mirrored.IndexOf((char)scalar);
        return at < 0 ? scalar : Mirrored[at ^ 1];
    }

    /// <summary>The text of a right-to-left run without letters, in the order it is painted from the left.</summary>
    internal static string Visual(string text)
    {
        var builder = new StringBuilder(text.Length);
        for (var i = text.Length - 1; i >= 0; i--)
        {
            if (char.IsLowSurrogate(text[i]) && i > 0) { builder.Append(text[i - 1]).Append(text[i]); i--; }
            else builder.Append((char)Mirror(text[i]));
        }
        return builder.ToString();
    }

    /// <summary>The joining type of a scalar the simple subset accepts (Unicode ArabicShaping; TATWEEL joins both ways).</summary>
    internal static JoiningType Joining(int scalar) => scalar switch
    {
        < 0x0620 or > 0x06FF => JoiningType.None,
        0x0621 or 0x0674 or 0x06D4 or 0x06DE or 0x06E9 or >= 0x0660 and <= 0x066D or >= 0x06F0 and <= 0x06F9
            or 0x06FD or 0x06FE or 0x06E5 or 0x06E6 => JoiningType.None,
        >= 0x0622 and <= 0x0625 or 0x0627 or 0x0629 or >= 0x062F and <= 0x0632 or 0x0648
            or >= 0x0671 and <= 0x0673 or >= 0x0675 and <= 0x0677 or >= 0x0688 and <= 0x0699
            or 0x06C0 or >= 0x06C3 and <= 0x06CB or 0x06CD or 0x06CF or 0x06D2 or 0x06D3 or 0x06D5
            or 0x06EE or 0x06EF => JoiningType.Right,
        _ => JoiningType.Dual,
    };

    [ThreadStatic] private static List<(int Glyph, BidiClass Class)>? pooled;

    /// <summary>
    /// Gives every glyph its embedding level. In a left-to-right paragraph that is 0 for left-to-right text, 1
    /// for right-to-left text and 2 for numbers inside it; in a right-to-left one, 1 for right-to-left text and
    /// 2 for left-to-right text and numbers. Forced breaks separate paragraphs, inline images are
    /// neutral, and default-ignorable characters take the level of the text before them.
    /// </summary>
    internal static void ResolveLevels(List<TextLines.Glyph> glyphs, CancellationToken cancellation, bool rightToLeft = false)
    {
        var items = pooled ??= [];
        items.Clear();
        for (var i = 0; i < glyphs.Count; i++)
        {
            if ((i & 1023) == 0) cancellation.ThrowIfCancellationRequested();
            var glyph = glyphs[i];
            if (glyph.IsBoxEdge && rightToLeft) throw new FactsPdfException("FPDF1305",
                "An inline element with a background, border, padding, margin or vertical-align in a right-to-left paragraph is not supported.", glyph.SourceOffset);
            if (glyph.IsBoxEdge || glyph.Kind == TextLines.GlyphKind.Text && TextLines.IsInvisible(glyph.Scalar)) continue;
            if (glyph.Kind == TextLines.GlyphKind.Text && glyph.Scalar == 10)
            {
                Apply(glyphs, items, rightToLeft);
                items.Clear();
                if (rightToLeft) glyphs[i] = glyph.AtLevel(1);
                continue;
            }
            items.Add((i, glyph.Kind != TextLines.GlyphKind.Text ? BidiClass.ON : glyph.Scalar == 9 ? BidiClass.S : BidiData.Of(glyph.Scalar)));
        }
        Apply(glyphs, items, rightToLeft);
        items.Clear();
        if (items.Capacity > 8192) pooled = null;
        var level = (byte)(rightToLeft ? 1 : 0);
        for (var i = 0; i < glyphs.Count; i++)
        {
            var glyph = glyphs[i];
            if (glyph.IsBoxEdge) continue;
            if (glyph.Kind == TextLines.GlyphKind.Text && TextLines.IsInvisible(glyph.Scalar)) glyphs[i] = glyph.AtLevel(level);
            else level = glyph.Level;
        }
    }

    // One paragraph: rules W2 to W7, N0 to N2, I1 and the separator part of L1, for embedding level 0 or 1.
    private static void Apply(List<TextLines.Glyph> glyphs, List<(int Glyph, BidiClass Class)> items, bool rightToLeft)
    {
        var paragraph = rightToLeft ? BidiClass.R : BidiClass.L;
        if (!rightToLeft && items.TrueForAll(item => item.Class is not (BidiClass.R or BidiClass.AL or BidiClass.AN))) return;
        var classes = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(items);
        // W2 and W3: a number after an Arabic letter is an Arabic number.
        var strong = paragraph;
        for (var i = 0; i < classes.Length; i++)
        {
            ref var type = ref classes[i].Class;
            if (type is BidiClass.L or BidiClass.R or BidiClass.AL) strong = type;
            else if (type == BidiClass.EN && strong == BidiClass.AL) type = BidiClass.AN;
            if (type == BidiClass.AL) type = BidiClass.R;
        }
        // W4: one separator between two numbers of the same kind.
        for (var i = 1; i + 1 < classes.Length; i++)
        {
            var before = classes[i - 1].Class;
            if (before != classes[i + 1].Class) continue;
            if (classes[i].Class == BidiClass.ES && before == BidiClass.EN
                || classes[i].Class == BidiClass.CS && before is BidiClass.EN or BidiClass.AN) classes[i].Class = before;
        }
        // W5 and W6: number signs beside a European number belong to it; the other separators are neutral.
        for (var i = 0; i < classes.Length; i++)
        {
            if (classes[i].Class != BidiClass.ET)
            {
                if (classes[i].Class is BidiClass.ES or BidiClass.CS) classes[i].Class = BidiClass.ON;
                continue;
            }
            var end = i;
            while (end < classes.Length && classes[end].Class == BidiClass.ET) end++;
            var number = i > 0 && classes[i - 1].Class == BidiClass.EN || end < classes.Length && classes[end].Class == BidiClass.EN;
            for (var k = i; k < end; k++) classes[k].Class = number ? BidiClass.EN : BidiClass.ON;
            i = end - 1;
        }
        // W7: a European number after left-to-right text is part of it.
        strong = paragraph;
        foreach (ref var item in classes)
        {
            if (item.Class is BidiClass.L or BidiClass.R) strong = item.Class;
            else if (item.Class == BidiClass.EN && strong == BidiClass.L) item.Class = BidiClass.L;
        }
        Brackets(glyphs, classes, paragraph);
        // N1 and N2: neutrals between two pieces of right-to-left text (numbers count as such) join them.
        var previous = paragraph;
        for (var i = 0; i < classes.Length;)
        {
            if (Direction(classes[i].Class) is var own and not BidiClass.ON) { previous = own; i++; continue; }
            var end = i;
            while (end < classes.Length && Direction(classes[end].Class) == BidiClass.ON) end++;
            var following = end < classes.Length ? Direction(classes[end].Class) : paragraph;
            for (var k = i; k < end; k++)
                if (classes[k].Class != BidiClass.S) classes[k].Class = previous == following ? following : paragraph;
            i = end;
        }
        for (var i = 0; i < classes.Length; i++)
        {
            byte level = classes[i].Class switch
            {
                BidiClass.R => 1, BidiClass.EN or BidiClass.AN => 2, BidiClass.L when rightToLeft => 2, _ => (byte)(rightToLeft ? 1 : 0)
            };
            if (level == 0) continue;
            // L1: white space before a tab keeps the paragraph's direction.
            var glyph = glyphs[classes[i].Glyph];
            if (glyph.Kind == TextLines.GlyphKind.Text && glyph.Scalar == 32)
            {
                var next = i + 1;
                while (next < classes.Length && glyphs[classes[next].Glyph] is { Kind: TextLines.GlyphKind.Text, Scalar: 32 }) next++;
                if (next < classes.Length && classes[next].Class == BidiClass.S)
                {
                    if (rightToLeft) for (var k = i; k <= next; k++) glyphs[classes[k].Glyph] = glyphs[classes[k].Glyph].AtLevel(1);
                    i = next;
                    continue;
                }
                for (var k = i; k < next; k++) glyphs[classes[k].Glyph] = glyphs[classes[k].Glyph].AtLevel(level);
                i = next - 1;
                continue;
            }
            Check(glyph, level, rightToLeft);
            glyphs[classes[i].Glyph] = glyph.AtLevel(level);
        }
    }

    // The direction a class gives the neutrals beside it: numbers act as right-to-left text; ON for a neutral.
    private static BidiClass Direction(BidiClass type) => type switch
    {
        BidiClass.L => BidiClass.L,
        BidiClass.R or BidiClass.EN or BidiClass.AN => BidiClass.R,
        _ => BidiClass.ON,
    };

    // N0: a bracket pair takes the paragraph's direction when it holds any text of it; when it holds only text of
    // the other direction it takes that one if such text also comes before it.
    private static void Brackets(List<TextLines.Glyph> glyphs, Span<(int Glyph, BidiClass Class)> classes, BidiClass paragraph)
    {
        Span<(int At, char Closing)> open = stackalloc (int, char)[MaxOpenBrackets];
        var depth = 0;
        List<(int Open, int Close)>? pairs = null;
        for (var i = 0; i < classes.Length; i++)
        {
            if (classes[i].Class != BidiClass.ON) continue;
            var glyph = glyphs[classes[i].Glyph];
            if (glyph.Kind != TextLines.GlyphKind.Text) continue;
            var at = glyph.Scalar > 0xFFFF ? -1 : Mirrored.IndexOf((char)glyph.Scalar);
            if (at is < 0 or >= BracketCharacters)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(glyph.Scalar) is UnicodeCategory.OpenPunctuation or UnicodeCategory.ClosePunctuation
                    && glyph.Scalar is not (0x201A or 0x201E or 0xFD3E or 0xFD3F)) throw Refused(glyph, "is a bracket FactsPDF does not order beside right-to-left text");
                continue;
            }
            if ((at & 1) == 0)
            {
                if (depth == MaxOpenBrackets) break;
                open[depth++] = (i, Mirrored[at + 1]);
                continue;
            }
            for (var k = depth - 1; k >= 0; k--)
                if (open[k].Closing == glyph.Scalar) { (pairs ??= []).Add((open[k].At, i)); depth = k; break; }
        }
        if (pairs is null) return;
        pairs.Sort(static (a, b) => a.Open.CompareTo(b.Open));
        foreach (var (first, last) in pairs)
        {
            var found = BidiClass.ON;
            for (var k = first + 1; k < last && found != paragraph; k++)
                if (Direction(classes[k].Class) is var direction and not BidiClass.ON) found = direction;
            if (found == BidiClass.ON) continue;
            if (found != paragraph)
            {
                var before = first - 1;
                while (before >= 0 && Direction(classes[before].Class) == BidiClass.ON) before--;
                if (before < 0 || Direction(classes[before].Class) == paragraph) found = paragraph;
            }
            classes[first] = (classes[first].Glyph, found);
            classes[last] = (classes[last].Glyph, found);
        }
    }

    // What right-to-left text cannot be drawn with yet.
    private static void Check(in TextLines.Glyph glyph, byte level, bool rightToLeft)
    {
        // An image stands in a right-to-left line like a letter, and left-to-right words are drawn as anywhere.
        if (rightToLeft && (level == 2 || glyph.Kind != TextLines.GlyphKind.Text)) return;
        if (glyph.Kind != TextLines.GlyphKind.Text) throw new FactsPdfException("FPDF1305",
            "An inline image or inline-block between right-to-left words is not supported.", glyph.SourceOffset);
        if (glyph.Style.LetterSpacing != 0) throw Refused(glyph, "is right-to-left text with letter-spacing, which FactsPDF does not implement");
        if (glyph.Style.Emphasis?.Mark is not null) throw Refused(glyph, "is right-to-left text with text-emphasis, which FactsPDF does not implement");
        if (glyph.Font?.Layout is null && IsRightToLeft(glyph.Scalar)) throw Refused(glyph, "is right-to-left text and its font has no OpenType layout tables, which its shaping needs");
        if (level != 1 || Mirror(glyph.Scalar) != glyph.Scalar) return;
        // A mirrored character outside the table above: refused rather than drawn facing the wrong way.
        if (CharUnicodeInfo.GetUnicodeCategory(glyph.Scalar) switch
            {
                UnicodeCategory.MathSymbol => glyph.Scalar is not ('+' or '=' or '|' or '~' or 0xAC or 0xB1 or 0xD7 or 0xF7 or 0x2212
                    or 0x2044 or >= 0x2190 and <= 0x2194),
                UnicodeCategory.InitialQuotePunctuation or UnicodeCategory.FinalQuotePunctuation => glyph.Scalar is not (>= 0x2018 and <= 0x201F),
                _ => false,
            }) throw Refused(glyph, "is mirrored in right-to-left text, which FactsPDF does not implement for it");
    }

    private static FactsPdfException Refused(in TextLines.Glyph glyph, string why) =>
        new("FPDF1305", $"U+{glyph.Scalar:X4} {why}.", glyph.SourceOffset);
}
