using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using static FactsPDF.Tests.KerningFontFixture;

namespace FactsPDF.Tests;

/// <summary>
/// OpenType contextual (GSUB type 5) and chaining contextual (type 6) substitution through calt, in all three
/// subtable formats. Each fixture font holds one rule: "o" after "T" becomes "a", and the chaining fonts also ask
/// for an "A" before and an "e" after. The expected letters are what Chrome draws with the same fonts.
/// </summary>
[TestFixture]
public sealed class ContextualSubstitutionTests
{
    private static readonly TextStyle Style = new(12, 1.2, new Rgb(0, 0, 0), TextAlignment.Left);

    // Lookup 1, which only the contextual rule runs: o becomes a.
    private static readonly (int, byte[]) OToA = (1, Part(2, Coverage(Glyph('o')), 1, Glyph('a')));

    private static byte[] Classes(params (char Letter, int Class)[] letters) =>
        Part([2, letters.Length, .. letters.OrderBy(l => Glyph(l.Letter)).SelectMany(l => new object[] { Glyph(l.Letter), Glyph(l.Letter), l.Class })]);

    // A rule for the input letters (T first) that runs lookup 1 on the last of them.
    private static byte[] Subtable(int type, int format, string input = "To", char before = 'A', char after = 'e')
    {
        int count = input.Length, at = count - 1, back = Glyph(before), ahead = Glyph(after), other = Glyph('P');
        // Format 1 names the following letters, format 2 their classes: T is class 1, the space 2 and o 3.
        object[] letters = [.. input.Skip(1).Select(c => (object)Glyph(c))];
        object[] classes = [.. input.Skip(1).Select(c => (object)(c == ' ' ? 2 : 3))];
        object[] coverages = [.. input.Select(c => (object)Coverage(Glyph(c)))];
        var inputClasses = Classes(('T', 1), (' ', 2), ('o', 3));
        // The first rule of each set never matches these texts, so the engine has to try the second one too.
        return (type, format) switch
        {
            (5, 1) => Part(1, Coverage(Glyph('T')), 1, Part(2, Part(2, 1, other, 1, 1), Part([count, 1, .. letters, at, 1]))),
            (5, 2) => Part(2, Coverage(Glyph('T')), inputClasses, 4, 0, Part(2, Part(2, 1, 1, 1, 1), Part([count, 1, .. classes, at, 1])), 0, 0),
            (5, 3) => Part([3, count, 1, .. coverages, at, 1]),
            (6, 1) => Part(1, Coverage(Glyph('T')), 1, Part(2,
                Part([1, other, count, .. letters, 1, ahead, 1, at, 1]), Part([1, back, count, .. letters, 1, ahead, 1, at, 1]))),
            (6, 2) => Part(2, Coverage(Glyph('T')), Classes((before, 5)), inputClasses, Classes((after, 6)), 4, 0, Part(2,
                Part([1, 1, count, .. classes, 1, 6, 1, at, 1]), Part([1, 5, count, .. classes, 1, 6, 1, at, 1])), 0, 0),
            _ => Part([3, 1, Coverage((ushort)back), count, .. coverages, 1, Coverage((ushort)ahead), 1, at, 1]),
        };
    }

    private static PdfFont Font(params (int, byte[])[] lookups) => PdfFont.FromBytes(Create(Kerning.None, contextual: lookups));

    // What the shaped glyphs show, letter by letter; a letter joined into the ligature before it shows as "_".
    private static string Shaped(PdfFont font, string text, TextStyle? style = null) =>
        string.Concat(TextShaping.ShapeRun(font, style ?? Style, text).Select(g => g.LigatureTail ? '_' : "\0 .AVToWaLPFfilceytsE|\ufb01\ufb03\ufb00-"[g.GlyphId]));

    [Test]
    public void AContextualRuleActsOnlyOnItsSequence([Values(1, 2, 3)] int format)
    {
        var font = Font((5, Subtable(5, format)), OToA);
        Assert.That(Shaped(font, "To"), Is.EqualTo("Ta"));
        Assert.That(Shaped(font, "ToTo o Vo oT"), Is.EqualTo("TaTa o Vo oT"));
        Assert.That(Shaped(font, "T"), Is.EqualTo("T"), "the text ends before the rule does");
    }

    [Test]
    public void AChainingRuleAlsoNeedsTheGlyphsAround([Values(1, 2, 3)] int format)
    {
        var font = Font((6, Subtable(6, format)), OToA);
        Assert.That(Shaped(font, "AToe"), Is.EqualTo("ATae"));
        foreach (var other in new[] { "VToe", "Toe", "ATol", "ATo", "AVoe", "ATee" })
            Assert.That(Shaped(font, other), Is.EqualTo(other));
    }

    // Words are shaped apart unless a rule of the font names the space. These rules read across it, so the words
    // on both sides have to be shaped together: with the space inside the sequence, or before a chaining one.
    [TestCase(5, "T o", 'A', "LT o", "LTe o")]
    [TestCase(6, "T o", 'A', "AT oe", "AT ol")]
    [TestCase(6, "To", ' ', "A Toe", "AToe")]
    public void ARuleThatNamesTheSpaceReadsAcrossWords(int type, string input, char before, string applies, string other)
    {
        for (var format = 1; format <= 3; format++)
        {
            var font = Font((type, Subtable(type, format, input, before)), OToA);
            Assert.That(Shaped(font, applies), Is.EqualTo(applies.Replace('o', 'a')), $"format {format}");
            Assert.That(Shaped(font, other), Is.EqualTo(other), $"format {format}");
        }
    }

    [Test]
    public void TheReplacementGlyphIsPaintedAndStillCopiesAsItsLetter()
    {
        var pdf = TableLayoutTests.Pdf("<div>To</div>", new PdfOptions { Tagged = false, Fonts = [Font((5, Subtable(5, 3)), OToA)] });
        var codes = PaintedContent.Texts(pdf).Single().Codes;
        Assert.That(PaintedContent.Character(pdf, codes[..4]) + PaintedContent.Character(pdf, codes[4..]), Is.EqualTo("To"));
        // The width the PDF gives the second code is that of the painted glyph, an a.
        var widths = Regex.Match(Encoding.Latin1.GetString(pdf), @"/W \[1 \[([\d. ]+)\]").Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Assert.That(double.Parse(widths[1], CultureInfo.InvariantCulture), Is.EqualTo(KerningFontFixture.Advance1000('a')).Within(0.01));
        Assert.That(KerningFontFixture.Advance1000('o'), Is.Not.EqualTo(KerningFontFixture.Advance1000('a')).Within(0.01));
    }

    [Test]
    public void AContextualRuleCanFormALigature()
    {
        // f i joins into the fi ligature only after T.
        var rule = Part(3, 1, Coverage(Glyph('T')), 1, Coverage(Glyph('f')), 0, 1, 0, 1);
        var ligature = Part(1, Coverage(Glyph('f')), 1, Part(1, Part(Glyph('\ufb01'), 2, Glyph('i'))));
        var font = Font((6, rule), (4, ligature));
        Assert.That(Shaped(font, "Tfi fi"), Is.EqualTo("T\ufb01_ fi"));
    }

    // A zero-width non-joiner breaks the sequence; letter-spacing turns calt off, as Chrome does.
    [Test]
    public void NonJoinersAndLetterSpacingStopTheRule()
    {
        var font = Font((5, Subtable(5, 1)), OToA);
        Assert.That(TextShaping.ShapeRun(font, Style, "T\u200co")[^1].GlyphId, Is.EqualTo(Glyph('o')));
        Assert.That(Shaped(font, "To", Style with { LetterSpacing = 1 }), Is.EqualTo("To"));
    }

    // What the engine does not implement fails where the rule applies, and only there.
    [TestCase(2)]
    [TestCase(5)]
    public void UnsupportedLookupsInsideARuleFailExplicitly(int inner)
    {
        var lookup = inner == 2 ? Part(1, Coverage(Glyph('o')), 1, Part(2, Glyph('a'), Glyph('a')))
            : Part(3, 1, 1, Coverage(Glyph('o')), 0, 1);
        var font = Font((5, Subtable(5, 3)), (inner, lookup));
        Assert.That(Shaped(font, "Vo"), Is.EqualTo("Vo"));
        var error = Assert.Throws<FactsPdfException>(() => Shaped(font, "To"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1305"));
        Assert.That(error.Message, Does.Contain($"(lookup type {inner})"));
    }
}
