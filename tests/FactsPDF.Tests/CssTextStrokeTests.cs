using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>-webkit-text-stroke paints the glyph outline over the fill with Chrome's thin/medium/thick widths.</summary>
[TestFixture]
public sealed class CssTextStrokeTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? Options);
        return output.ToArray();
    }

    private static string Target(string declaration) =>
        $"<style>.target{{font-size:12pt;{declaration}}}</style><div class='target'>Target text</div>";

    // The text stays in place and gains an outline of the declared width and colour, over its fill. The keywords are 1/48, 3/48 and 5/48 of the font size in Chrome, so these widths hold at 12pt only.
    [TestCase("-webkit-text-stroke:1pt", 1, "#000000")]
    [TestCase("-webkit-text-stroke:2px #c02040", 1.5, "#c02040")]
    [TestCase("-webkit-text-stroke:#c02040 2px", 1.5, "#c02040")]
    [TestCase("-webkit-text-stroke:thin", 0.25, "#000000")]
    [TestCase("-webkit-text-stroke:medium", 0.75, "#000000")]
    [TestCase("-webkit-text-stroke:thick", 1.25, "#000000")]
    [TestCase("-webkit-text-stroke-width:2px", 1.5, "#000000")]
    [TestCase("color:#0000ff;-webkit-text-stroke-width:2px", 1.5, "#0000ff")]
    [TestCase("-webkit-text-stroke-width:calc(8px + 4px)", 9, "#000000")]
    [TestCase("-webkit-text-stroke-width:0.25em", 3, "#000000")]
    public void StrokePaintsTheOutline(string declaration, double width, string colour)
    {
        var plain = PaintedContent.Texts(Pdf(Target(""))).Single();
        if (declaration.StartsWith("color:", StringComparison.Ordinal)) plain = plain with { Ink = colour };
        Assert.That(PaintedContent.Texts(Pdf(Target(declaration))),
            Is.EqualTo(new[] { plain with { Outline = colour, OutlineWidth = width } }));

        // Embedded fonts go through another writer, which outlines in a second pass on top of the fill.
        var embedded = new PdfOptions { PageWidth = 300, PageHeight = 400, Margin = 20, Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        static string Ab(string css) => $"<div style='font-size:12pt;{css}'>AB</div>";
        var fill = PaintedContent.Texts(Pdf(Ab(""), embedded)).Single() with { Ink = plain.Ink };
        Assert.That(PaintedContent.Texts(Pdf(Ab(declaration), embedded)),
            Is.EqualTo(new[] { fill, fill with { Ink = null, Outline = colour, OutlineWidth = width } }));
    }

    // Chrome's keywords follow the font size of the element that declares them; children inherit the width.
    [TestCase("thin", 0.5)]
    [TestCase("medium", 1.5)]
    [TestCase("thick", 2.5)]
    public void KeywordsScaleWithTheFontSize(string keyword, double width)
    {
        var texts = PaintedContent.Texts(Pdf($"<div style='font-size:24pt;-webkit-text-stroke:{keyword}'>A<span style='font-size:12pt'>B</span></div>"));
        Assert.That(texts.Select(t => (t.Size, t.OutlineWidth)), Is.EqualTo(new[] { (24d, width), (12d, width) }));
    }

    [Test]
    public void EmbeddedStrokedTextClosesEveryTextObjectOnce()
    {
        var options = new PdfOptions { PageWidth = 300, PageHeight = 400, Margin = 20, Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        var words = System.Text.Encoding.Latin1.GetString(Pdf("<div style='-webkit-text-stroke:1pt'>AB</div>", options)).Split([' ', '\n']);
        Assert.That(words.Count(w => w == "BT"), Is.EqualTo(2));
        Assert.That(words.Count(w => w == "ET"), Is.EqualTo(2));
    }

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
