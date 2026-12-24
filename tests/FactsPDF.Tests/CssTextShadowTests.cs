using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>text-shadow paints offset copies of the glyphs behind the text, with no blur support.</summary>
[TestFixture]
public sealed class CssTextShadowTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return output.ToArray();
    }

    private static string Target(string declarations) =>
        $"<style>.target{{font-size:12pt;{declarations}}}</style><div class='target'>Shadow text</div>";

    [TestCase("text-shadow:none")]
    [TestCase("text-shadow:initial")]
    public void NoneAndInitialMatchThePlainPage(string declarations)
        => Assert.That(Pdf(Target(declarations)), Is.EqualTo(Pdf(Target(""))));

    // Offsets go right and down, as in Chrome; the shadow takes the text colour unless it names its own.
    [TestCase("text-shadow:2pt 3pt", 2, 3, "#112233")]
    [TestCase("text-shadow:-4px -8px", -3, -6, "#112233")]
    [TestCase("text-shadow:2pt 3pt #c02040", 2, 3, "#c02040")]
    [TestCase("text-shadow:#c02040 0px 0px", 0, 0, "#c02040")]
    [TestCase("text-shadow:0px 0px", 0, 0, "#112233")]
    [TestCase("text-shadow:0.5em 0", 6, 0, "#112233")]
    [TestCase("text-shadow:calc(8px + 4px) 0px", 9, 0, "#112233")]
    public void AShadowIsACopyBehindTheTextAtItsOffset(string declarations, double right, double down, string colour)
    {
        var plain = PaintedContent.Texts(Pdf(Target("color:#112233"))).Single();
        var texts = PaintedContent.Texts(Pdf(Target("color:#112233;" + declarations)));
        Assert.That(texts, Has.Length.EqualTo(2));
        Assert.That(texts[0], Is.EqualTo(plain with { X = plain.X + right, Baseline = plain.Baseline - down, Ink = colour }));
        Assert.That(texts[1], Is.EqualTo(plain), "the text itself stays in place, on top");
    }

    [Test]
    public void EveryLayerPaintsItsOwnShadow()
    {
        var plain = PaintedContent.Texts(Pdf(Target(""))).Single();
        var texts = PaintedContent.Texts(Pdf(Target("text-shadow:1pt 1pt #ff0000,2pt 2pt #0000ff")));
        // The first layer of the list lies on top of the second, and the text on top of both.
        Assert.That(texts, Is.EqualTo(new[]
        {
            plain with { X = plain.X + 2, Baseline = plain.Baseline - 2, Ink = "#0000ff" },
            plain with { X = plain.X + 1, Baseline = plain.Baseline - 1, Ink = "#ff0000" },
            plain,
        }));
    }

    [TestCase("text-shadow:2pt 2pt 1pt", "FPDF1202")]
    [TestCase("text-shadow:2pt 2pt inset", "FPDF1202")]
    [TestCase("text-shadow:10% 2pt", "FPDF1202")]
    public void BlurInsetAndPercentagesFailExplicitly(string declarations, string code)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(Target(declarations)));
        Assert.That(error!.Code, Is.EqualTo(code));
    }
}
