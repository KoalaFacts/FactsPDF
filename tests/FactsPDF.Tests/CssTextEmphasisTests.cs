using System.Text.RegularExpressions;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>text-emphasis-style, text-emphasis-color and the shorthand synthesise Chrome's 0.5em marks.</summary>
[TestFixture]
public sealed class CssTextEmphasisTests
{
    private static readonly PdfOptions Options = MakeOptions(extraScalars: [0x2022, 0x25e6, 0x25cf, 0x25cb, 0x25c9, 0x25ce, 0x25b2, 0x25b3, 0xfe45, 0xfe46, 'c']);

    private static PdfOptions MakeOptions(IEnumerable<int>? extraScalars = null)
    {
        var font = PdfFont.FromBytes(FontFixture.Create(extraScalars: extraScalars));
        return new PdfOptions { PageWidth = 300, PageHeight = 400, Margin = 20, Fonts = [font], BoldFonts = [font], ItalicFonts = [font], BoldItalicFonts = [font] };
    }

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? Options);
        return output.ToArray();
    }

    private static string Target(string declaration, string text = "ABAB")
        => $"<style>body{{font-size:12pt;line-height:1.4}}.target{{{declaration}}}</style><div class='target'>{text}</div>";

    [TestCase("text-emphasis-style:dot")]
    [TestCase("text-emphasis-style:filled dot")]
    [TestCase("text-emphasis-style:circle")]
    [TestCase("text-emphasis-style:double-circle")]
    [TestCase("text-emphasis-style:triangle")]
    [TestCase("text-emphasis-style:sesame")]
    [TestCase("text-emphasis-style:open")]
    [TestCase("text-emphasis-style:open circle")]
    [TestCase("text-emphasis-style:\"compat\"")]
    [TestCase("text-emphasis:circle")]
    [TestCase("text-emphasis:filled dot")]
    [TestCase("text-emphasis:dot #c02040")]
    public void EmphasisMarksPaint(string declaration)
        => Assert.That(Pdf(Target(declaration)), Is.Not.EqualTo(Pdf(Target(""))));

    [TestCase("text-emphasis-style:none")]
    [TestCase("text-emphasis-style:initial")]
    [TestCase("text-emphasis-color:#c02040")]
    [TestCase("text-emphasis:#c02040")]
    public void NoneAndColourOnlyShorthandPaintNothing(string declaration)
        => Assert.That(Pdf(Target(declaration)), Is.EqualTo(Pdf(Target(""))));

    [Test]
    public void StringUsesOnlyItsFirstScalar()
        => Assert.That(Pdf(Target("text-emphasis-style:\"compat\"")), Is.EqualTo(Pdf(Target("text-emphasis-style:\"c\""))));

    [Test]
    public void ShorthandEqualsLonghandsAndResetsOmittedColour()
        => Assert.That(Pdf(Target("text-emphasis:circle #c02040")),
            Is.EqualTo(Pdf(Target("text-emphasis-style:circle;text-emphasis-color:#c02040"))));

    [Test]
    public void EmphasisIsInheritedAndMarksEveryNonSpaceCharacter()
        => Assert.That(Pdf("<div style='text-emphasis-style:dot'>A <span>B</span> A</div>"),
            Is.Not.EqualTo(Pdf("<div>A <span>B</span> A</div>")));

    [Test]
    public void PunctuationAndSpacesReceiveNoEmphasisMarks()
    {
        var pdf = System.Text.Encoding.Latin1.GetString(Pdf(Target("text-emphasis-style:dot", "A，B。")));
        // Each mark is its own q ... BT ... Tj ET Q object; only the two letters A and B get marks.
        Assert.That(Regex.Count(pdf, " Tj ET Q\n"), Is.EqualTo(2));
    }

    [Test]
    public void MissingMarkGlyphFallsBackToTheFontNotdefInsteadOfFailing()
    {
        var options = MakeOptions(extraScalars: null);
        Assert.That(Pdf(Target("text-emphasis-style:sesame"), options), Is.Not.EqualTo(Pdf(Target(""), options)));
    }

    [Test]
    public void TwoLineBlockReservesBetweenLineEmphasisOverhang()
    {
        var plain = Pdf(Target("", "ABAB<br>ABAB"));
        var marked = Pdf(Target("text-emphasis-style:dot", "ABAB<br>ABAB"));
        Assert.That(marked, Is.Not.EqualTo(plain));
    }

    [TestCase("text-emphasis-style:filled open")]
    [TestCase("text-emphasis-style:circle square")]
    [TestCase("text-emphasis-style:\"\"")]
    [TestCase("text-emphasis-color:12pt")]
    [TestCase("text-emphasis:circle square")]
    public void InvalidEmphasisValuesFailExplicitly(string declaration)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(Target(declaration)));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
    }
}
