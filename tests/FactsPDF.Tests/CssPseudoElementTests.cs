using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>::first-letter, ::first-line and ::details-content paint their colour and background on the matching range.</summary>
[TestFixture]
public sealed class CssPseudoElementTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return output.ToArray();
    }

    [TestCase(".lead::first-letter")]
    [TestCase(".lead:first-letter")]
    public void FirstLetterPaintsTheFirstGlyph(string selector)
        => Assert.That(Pdf($"<style>{selector}{{color:#b02040;background:#dde8f8}}</style><p class='lead'>First word</p>"),
            Is.Not.EqualTo(Pdf("<p class='lead'>First word</p>")));

    [TestCase(".second::first-line")]
    [TestCase(".second:first-line")]
    public void FirstLinePaintsTheLine(string selector)
        => Assert.That(Pdf($"<style>{selector}{{color:#b02040;background:#dde8f8}}</style><p class='second'>Second line text</p>"),
            Is.Not.EqualTo(Pdf("<p class='second'>Second line text</p>")));

    [Test]
    public void DetailsContentPaintsItsColourAndBackground()
        => Assert.That(Pdf("<style>details::details-content{color:#b02040;background:#dde8f8}</style>" +
                "<details open><summary>Sum</summary><p>Open body</p></details>"),
            Is.Not.EqualTo(Pdf("<details open><summary>Sum</summary><p>Open body</p></details>")));

    [Test]
    public void UnsupportedPseudoBoxPropertiesFailExplicitly()
    {
        var error = Assert.Throws<FactsPdfException>(() =>
            Pdf("<style>details::details-content{padding:4pt}</style><details open><summary>S</summary>C</details>"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1201"));
    }
}
