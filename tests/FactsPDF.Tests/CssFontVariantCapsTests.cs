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

    [TestCase("font-variant-caps:small-caps")]
    [TestCase("font-variant-caps:all-small-caps")]
    [TestCase("font-variant-caps:petite-caps")]
    [TestCase("font-variant-caps:all-petite-caps")]
    [TestCase("font-variant-caps:unicase")]
    [TestCase("font-variant:small-caps")]
    [TestCase("font-variant:common-ligatures all-petite-caps")]
    public void CapsVariantsChangeThePaintedGlyphs(string declaration)
        => Assert.That(Pdf(Target(declaration)), Is.Not.EqualTo(Pdf(Target(""))));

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
