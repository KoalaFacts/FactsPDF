using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>font-variant-caps and the supported font-variant shorthand synthesise small capitals at 11/16 size.</summary>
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
