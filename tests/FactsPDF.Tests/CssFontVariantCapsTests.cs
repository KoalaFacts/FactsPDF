using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>font-variant-caps and the supported font-variant shorthand draw the font's own small capitals or synthesise them.</summary>
[TestFixture]
public sealed class CssFontVariantCapsTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return output.ToArray();
    }

    private static string Target(string declaration) =>
        $"<style>.target{{font-size:12pt;{declaration}}}</style><div class='target'>Target text<br>Second line</div>";

    // Chrome's runs for "Ab1c" at 12pt with a font that has no small capitals of its own: capitals at 8.25pt
    // stand in for lowercase letters, for everything, or (unicase) for everything but lowercase letters.
    [TestCase("font-variant-caps:small-caps", "A@12 B@8.25 1@12 C@8.25")]
    [TestCase("font-variant-caps:petite-caps", "A@12 B@8.25 1@12 C@8.25")]
    [TestCase("font-variant:small-caps", "A@12 B@8.25 1@12 C@8.25")]
    [TestCase("font-variant-caps:all-small-caps", "AB1C@8.25")]
    [TestCase("font-variant-caps:all-petite-caps", "AB1C@8.25")]
    [TestCase("font-variant:common-ligatures all-petite-caps", "AB1C@8.25")]
    [TestCase("font-variant-caps:unicase", "A@8.25 b@12 1@8.25 c@12")]
    [TestCase("font-variant-caps:titling-caps", "Ab1c@12")]
    public void CapsVariantsPaintChromesLettersAndSizes(string declaration, string expected)
    {
        var texts = PaintedContent.Texts(Pdf($"<div style='font-size:12pt;{declaration}'>Ab1c</div>"));
        Assert.That(string.Join(' ', texts.Select(t => FormattableString.Invariant(
            $"{System.Text.Encoding.Latin1.GetString(Convert.FromHexString(t.Codes))}@{t.Size}"))), Is.EqualTo(expected));
        Assert.That(texts.Select(t => t.Baseline).Distinct().Count(), Is.EqualTo(1), "all sizes share one baseline");
        // Each run starts where the one before it ends (every Courier glyph advances 0.6em).
        var pen = texts[0].X;
        foreach (var text in texts)
        {
            Assert.That(text.X, Is.EqualTo(pen).Within(1e-4));
            pen += text.Codes.Length / 2 * 0.6 * text.Size;
        }
    }

    // Synthesised capitals are 0.7 of the font size in whole CSS pixels (Chrome's sizes).
    [TestCase(9, 6)]
    [TestCase(10, 6.75)]
    [TestCase(14, 9.75)]
    [TestCase(18, 12.75)]
    [TestCase(36, 25.5)]
    public void SynthesisedCapitalsRoundToWholePixels(double size, double capitals)
        => Assert.That(PaintedContent.Texts(Pdf(FormattableString.Invariant($"<div style='font-size:{size}pt;font-variant-caps:small-caps'>Ab</div>"))).Select(t => t.Size),
            Is.EqualTo(new[] { size, capitals }));

    // A font with an smcp feature draws its own glyphs at the full size, kerned; here its small capital o is the
    // glyph a, reached by a single (type 1) or an alternate (type 3) substitution. all-small-caps needs c2sc too.
    [TestCase(1)]
    [TestCase(3)]
    public void TheFontsOwnSmallCapitalsAreUsed(int type)
    {
        ushort o = KerningFontFixture.Glyph('o'), a = KerningFontFixture.Glyph('a'), e = KerningFontFixture.Glyph('e');
        var lookup = type == 1 ? KerningFontFixture.Part(2, KerningFontFixture.Coverage(o), 1, a)
            : KerningFontFixture.Part(1, KerningFontFixture.Coverage(o), 1, KerningFontFixture.Part(2, a, e));
        var options = new PdfOptions { Fonts = [PdfFont.FromBytes(KerningFontFixture.Create(contextual: [(type, lookup)], feature: "smcp"))] };
        PlacedText[] Runs(string css) => [.. TableLayoutTests.Layout($"<div style='font-size:12pt;{css}'>To</div>", options)[0].Runs];

        var native = Runs("font-variant-caps:small-caps").Single();
        Assert.That(native.Style.FontSize, Is.EqualTo(12));
        var expected = (KerningFontFixture.Advance1000('T') + KerningFontFixture.Advance1000('a') - 339 * 1000d / KerningFontFixture.UnitsPerEm) * 12 / 1000;
        Assert.That(native.Width, Is.EqualTo(expected).Within(0.01));
        // Without the property the feature stays off.
        Assert.That(Runs("").Single().Width, Is.Not.EqualTo(expected).Within(0.01));
    }

    // Some fonts turn one letter into several small capitals, as Chrome prints a small-caps ß.
    [Test]
    public void ALetterTheFontSplitsIntoSeveralSmallCapitalsIsSplit()
    {
        var split = KerningFontFixture.Part(1, KerningFontFixture.Coverage(KerningFontFixture.Glyph('\u00df')), 1,
            KerningFontFixture.Part(2, KerningFontFixture.Glyph('s'), KerningFontFixture.Glyph('s')));
        var options = new PdfOptions { Fonts = [PdfFont.FromBytes(KerningFontFixture.Create(contextual: [(2, split)], feature: "smcp"))] };
        Assert.That(TableLayoutTests.Layout("<div style='font-variant-caps:small-caps'>\u00df</div>", options)[0].Runs.Single().Text, Is.EqualTo("ss"));
        Assert.That(TableLayoutTests.Layout("<div>\u00df</div>", options)[0].Runs.Single().Text, Is.EqualTo("\u00df"));
    }

    [Test]
    public void SharpSBecomesTwoSmallCapitals()
    {
        var options = new PdfOptions { Fonts = [PdfFont.FromBytes(FontFixture.Create(extraScalars: [0xDF, 'S']))] };
        var runs = TableLayoutTests.Layout("<div style='font-size:12pt;font-variant-caps:small-caps'>A\u00df</div>", options)[0].Runs;
        Assert.That(runs.Select(r => (r.Text, r.Style.FontSize)), Is.EqualTo(new[] { ("A", 12d), ("SS", 8.25) }));
    }

    // The capital of ΐ needs a combining mark, which cannot be placed; the letter keeps its own form instead of failing.
    [TestCase("")]
    [TestCase(" lang='el'")]
    public void ALetterWhoseCapitalNeedsACombiningMarkStillPrints(string language)
    {
        var options = new PdfOptions { Fonts = [PdfFont.FromBytes(FontFixture.Create(extraScalars: [0x390]))] };
        var runs = TableLayoutTests.Layout($"<div{language} style='font-size:12pt;font-variant-caps:small-caps'>A\u0390</div>", options)[0].Runs;
        Assert.That(runs.Select(r => (r.Text, r.Style.FontSize)), Is.EqualTo(new[] { ("A", 12d), ("\u0390", 8.25) }));
    }

    // Chrome kerns synthesised capitals of one size with each other: small "to" is a small T and O.
    [Test]
    public void SynthesisedCapitalsKern()
    {
        var options = new PdfOptions { Fonts = [PdfFont.FromBytes(KerningFontFixture.Create())] };
        var run = TableLayoutTests.Layout("<div style='font-size:12pt;font-variant-caps:small-caps'>lt</div>", options)[0].Runs.Single();
        var expected = (KerningFontFixture.Advance1000('L') + KerningFontFixture.Advance1000('T') - 282 * 1000d / KerningFontFixture.UnitsPerEm) * 8.25 / 1000;
        Assert.That(run.Width, Is.EqualTo(expected).Within(0.01));
    }

    // Chrome shapes small capitals of capitals and of lowercase letters apart: "LT" and "lt" kern, "Lt" does not.
    [TestCase("LT", true)]
    [TestCase("lt", true)]
    [TestCase("Lt", false)]
    public void AllSmallCapitalsKernOnlyWithinTheirOriginalCase(string text, bool kerned)
    {
        var options = new PdfOptions { Fonts = [PdfFont.FromBytes(KerningFontFixture.Create())] };
        var runs = TableLayoutTests.Layout($"<div style='font-size:12pt;font-variant-caps:all-small-caps'>{text}</div>", options)[0].Runs;
        var expected = (KerningFontFixture.Advance1000('L') + KerningFontFixture.Advance1000('T')
            - (kerned ? 282 * 1000d / KerningFontFixture.UnitsPerEm : 0)) * 8.25 / 1000;
        Assert.That(runs[^1].X + runs[^1].Width - runs[0].X, Is.EqualTo(expected).Within(0.01));
    }

    // Chrome spaces the letters of the source: the two small capitals of one sharp s stay together.
    [TestCase("font-variant-caps:small-caps", 1)]
    [TestCase("text-transform:uppercase", 2)]
    public void LetterSpacingFollowsTheSourceLetters(string css, int spaces)
    {
        var options = new PdfOptions { Fonts = [PdfFont.FromBytes(FontFixture.Create(extraScalars: [0xDF, 'S']))] };
        double End(string spacing)
        {
            var run = TableLayoutTests.Layout($"<div style='font-size:12pt;{css};letter-spacing:{spacing}'>\u00dfA</div>", options)[0].Runs[^1];
            return run.X + run.Width;
        }
        // The A after it is spaced as well.
        Assert.That(End("5pt") - End("0"), Is.EqualTo(5 * (spaces + 1)).Within(0.01));
    }

    [TestCase("font-variant-caps:normal")]
    [TestCase("font-variant-caps:initial")]
    [TestCase("font-variant:normal")]
    [TestCase("font-variant:common-ligatures")]
    public void NormalAndResetValuesMatchThePlainPage(string declaration)
        => Assert.That(Pdf(Target(declaration)), Is.EqualTo(Pdf(Target(""))));

    [Test]
    public void FontShorthandSmallCapsMatchesTheLonghand()
        => Assert.That(Pdf("<style>.target{font:small-caps 12pt serif}</style><div class='target'>Target text</div>"),
            Is.EqualTo(Pdf("<style>.target{font-variant-caps:small-caps;font-size:12pt;font-family:serif}</style><div class='target'>Target text</div>")));

    [TestCase("font-variant-caps:super")]
    [TestCase("font-variant:none")]
    [TestCase("font-variant:small-caps petite-caps")]
    public void UnsupportedCapsValuesFailExplicitly(string declaration)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(Target(declaration)));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
    }
}
