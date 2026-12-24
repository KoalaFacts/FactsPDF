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

    // As in Chrome: a mark of half the font size, 0.9375em above the baseline. Each glyph of the fixture font is
    // 600 units wide, so a 12pt letter advances 7.2pt and its 6pt mark 3.6pt, which centres the mark 1.8pt in.
    // Chrome centres the ink of the mark instead of its advance: 2.1pt here, as this font's ink is left of centre.
    // The tolerance holds both. A lone "open" is Chrome's white bullet, where the specification names a circle.
    [TestCase("text-emphasis-style:dot", "\u2022")]
    [TestCase("text-emphasis-style:filled dot", "\u2022")]
    [TestCase("text-emphasis-style:circle", "\u25cf")]
    [TestCase("text-emphasis-style:double-circle", "\u25c9")]
    [TestCase("text-emphasis-style:open double-circle", "\u25ce")]
    [TestCase("text-emphasis-style:triangle", "\u25b2")]
    [TestCase("text-emphasis-style:open triangle", "\u25b3")]
    [TestCase("text-emphasis-style:sesame", "\ufe45")]
    [TestCase("text-emphasis-style:open sesame", "\ufe46")]
    [TestCase("text-emphasis-style:open", "\u25e6")]
    [TestCase("text-emphasis-style:open circle", "\u25cb")]
    [TestCase("text-emphasis-style:\"compat\"", "c")]
    [TestCase("text-emphasis:circle", "\u25cf")]
    [TestCase("text-emphasis:filled dot", "\u2022")]
    [TestCase("text-emphasis:dot #c02040", "\u2022", "#c02040")]
    [TestCase("color:#0000ff;text-emphasis:dot", "\u2022", "#0000ff")]
    public void AMarkIsCentredOverEachLetter(string declaration, string mark, string colour = "#000000")
    {
        var pdf = Pdf(Target(declaration, "AA"));
        var texts = PaintedContent.Texts(pdf);
        var text = texts.Single(t => t.Size == 12);
        var marks = texts.Where(t => t.Size != 12).ToArray();
        Assert.That(marks.Select(m => PaintedContent.Character(pdf, m.Codes)), Is.EqualTo(new[] { mark, mark }));
        Assert.That(marks.Select(m => m.Size), Is.All.EqualTo(6));
        Assert.That(marks.Select(m => m.Ink), Is.All.EqualTo(colour));
        Assert.That(marks.Select(m => m.X - text.X), Is.EqualTo(new[] { 1.8, 9.0 }).Within(0.35));
        Assert.That(marks.Select(m => m.Baseline - text.Baseline), Is.All.EqualTo(11.25).Within(1e-4));
    }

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
    {
        var pdf = Pdf("<div style='text-emphasis-style:dot'>A <span>B</span> A</div>");
        var marks = PaintedContent.Texts(pdf).Where(t => PaintedContent.Character(pdf, t.Codes) == "\u2022");
        Assert.That(marks.Count(), Is.EqualTo(3));
    }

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
        var marks = PaintedContent.Texts(Pdf(Target("text-emphasis-style:sesame"), options)).Where(t => t.Size == 6);
        Assert.That(marks.Count(), Is.EqualTo(4));
    }

    // The first baseline in Chrome's PDF, whose page origin is 0.25pt lower than in this layout: marks use the element's own padding, not that of the box around it.
    [TestCase("<div style=\"font-size:12pt;padding-top:9pt;text-emphasis:'o'\">A</div>", 20.5)]
    [TestCase("<div style='padding-top:9pt'><p style=\"font-size:12pt;margin:0;text-emphasis:'o'\">A</p></div>", 25)]
    [TestCase("<div style=\"font-size:12pt;border:3pt solid;padding-top:3pt;text-emphasis:'o'\">A</div>", 19)]
    public void MarksUseOnlyTheElementsOwnPadding(string html, double baseline)
    {
        var options = new PdfOptions { PageWidth = 300, PageHeight = 400, Margin = 20, Fonts = [PdfFont.FromBytes(KerningFontFixture.Create())] };
        Assert.That(380 - TableLayoutTests.Layout("<style>body{margin:0}</style>" + html, options)[0].Runs[0].Baseline, Is.EqualTo(baseline).Within(0.3));
    }

    // Baselines of two lines below the top of the page area, as Chrome prints them with the same font: marks push a
    // line down only by what the line, the space under the text above it, or the padding above it cannot hold.
    [TestCase("line-height:normal", 11.5, 25.75)]
    [TestCase("line-height:normal;text-emphasis:'o'", 16, 34.75)]
    [TestCase("line-height:normal;text-emphasis:'o';padding-top:9pt", 20.5, 39.25)]
    [TestCase("line-height:1.5;text-emphasis:'o'", 16, 34.75)]
    [TestCase("line-height:2;text-emphasis:'o'", 16, 40)]
    public void MarksPushALineDownOnlyWhenTheyDoNotFit(string css, double first, double second)
    {
        var options = new PdfOptions { PageWidth = 300, PageHeight = 400, Margin = 20, Fonts = [PdfFont.FromBytes(KerningFontFixture.Create())] };
        var runs = TableLayoutTests.Layout($"<style>body{{margin:0}}</style><div style=\"font-size:12pt;{css}\">A<br>A</div>", options)[0].Runs;
        // A set line-height keeps fractions of a pixel that Chrome rounds away.
        Assert.That(runs.Select(r => 380 - r.Baseline), Is.EqualTo(new[] { first, second }).Within(0.5));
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
