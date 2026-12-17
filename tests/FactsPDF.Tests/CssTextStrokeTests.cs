using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>-webkit-text-stroke paints the glyph outline over the fill with Chrome's thin/medium/thick widths.</summary>
[TestFixture]
public sealed class CssTextStrokeTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return output.ToArray();
    }

    private static string Target(string declaration) =>
        $"<style>.target{{font-size:12pt;{declaration}}}</style><div class='target'>Target text</div>";

    [TestCase("-webkit-text-stroke:1pt")]
    [TestCase("-webkit-text-stroke:2px #c02040")]
    [TestCase("-webkit-text-stroke:thin")]
    [TestCase("-webkit-text-stroke:medium")]
    [TestCase("-webkit-text-stroke:thick")]
    [TestCase("-webkit-text-stroke-width:2px")]
    [TestCase("-webkit-text-stroke-width:calc(8px + 4px)")]
    public void StrokePaintsTheOutline(string declaration)
        => Assert.That(Pdf(Target(declaration)), Is.Not.EqualTo(Pdf(Target(""))));

    [TestCase("-webkit-text-stroke-color:#c02040")]
    [TestCase("-webkit-text-stroke:#c02040")]
    public void ColourWithoutWidthDoesNotPaint(string declaration)
        => Assert.That(Pdf(Target(declaration)), Is.EqualTo(Pdf(Target(""))));

    [Test]
    public void ShorthandColourResetsPreviousWidth()
        => Assert.That(Pdf(Target("-webkit-text-stroke-width:2px;-webkit-text-stroke:#c02040")), Is.EqualTo(Pdf(Target(""))));

    [Test]
    public void WidthAndColourLonghandsEqualTheShorthand()
        => Assert.That(Pdf(Target("-webkit-text-stroke-width:2px;-webkit-text-stroke-color:#c02040")),
            Is.EqualTo(Pdf(Target("-webkit-text-stroke:2px #c02040"))));

    [TestCase("-webkit-text-stroke:2px 3px")]
    [TestCase("-webkit-text-stroke-width:50%")]
    [TestCase("-webkit-text-stroke:#c02040 #112233")]
    public void InvalidStrokeValuesFailExplicitly(string declaration)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(Target(declaration)));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
    }
}
