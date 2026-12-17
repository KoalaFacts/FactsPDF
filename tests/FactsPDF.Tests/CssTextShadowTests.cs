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

    [TestCase("text-shadow:2pt 2pt")]
    [TestCase("text-shadow:-4px -4px")]
    [TestCase("text-shadow:#c02040 0px 0px")]
    [TestCase("text-shadow:0px 0px")]
    [TestCase("text-shadow:0px 0px, 0px 0px")]
    [TestCase("text-shadow:calc(8px + 4px) 0px")]
    public void ShadowsChangeThePaintedPdf(string declarations)
        => Assert.That(Pdf(Target(declarations)), Is.Not.EqualTo(Pdf(Target(""))));

    [TestCase("text-shadow:2pt 2pt 1pt", "FPDF1202")]
    [TestCase("text-shadow:2pt 2pt inset", "FPDF1202")]
    [TestCase("text-shadow:10% 2pt", "FPDF1202")]
    public void BlurInsetAndPercentagesFailExplicitly(string declarations, string code)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(Target(declarations)));
        Assert.That(error!.Code, Is.EqualTo(code));
    }
}
