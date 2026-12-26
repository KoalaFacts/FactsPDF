using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>CSS inline line-box strut and fallback-font baseline contracts.</summary>
[TestFixture]
public sealed class CssLineBoxMetricsTests
{
    private static PdfFont UnusualFallback(int ascender = 1250, int descender = -150)
    {
        var bytes = FontFixture.Create();
        var os2 = FontFixture.Table(bytes, "OS/2");
        // Use the hhea metrics and vary them independently of the primary font.
        FontFixture.U16(bytes, os2 + 62, 0);
        var hhea = FontFixture.Table(bytes, "hhea");
        FontFixture.U16(bytes, hhea + 4, ascender);
        FontFixture.U16(bytes, hhea + 6, descender);
        return PdfFont.FromBytes(bytes);
    }

    private static LayoutPage Page(string markup, IReadOnlyList<PdfFont> fonts)
    {
        var options = new PdfOptions { Fonts = fonts };
        var paragraphs = HtmlDocumentReader.Read(
            "<style>p{font-size:12pt;line-height:1.3;margin-top:0pt;margin-bottom:0pt}</style>" + markup,
            options, CancellationToken.None);
        return TextLayout.Layout(paragraphs, options, CancellationToken.None)[0];
    }

    private static byte[] Pdf(string html, PdfOptions options)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options);
        return output.ToArray();
    }

    [Test]
    public void QuirksModeOmitsTheBlockStrutForALineOfInlineBoxes()
    {
        const string html = "<html><body style='margin:0'><div><span style='font-size:10pt;line-height:1'>A<br>B</span></div></body></html>";
        var font = PdfFont.FromBytes(FontFixture.Create());
        var quirksOptions = new PdfOptions { Fonts = [font], Strict = false, QuirksMode = true };
        var standardsOptions = quirksOptions with { QuirksMode = false };
        double Gap(PdfOptions options)
        {
            var page = TextLayout.Layout(HtmlDocumentReader.Read(html, options, CancellationToken.None), options, CancellationToken.None)[0];
            var runs = page.Runs.Where(r => r.Text is "A" or "B").ToArray();
            Assert.That(runs, Has.Length.EqualTo(2));
            return runs[0].Baseline - runs[1].Baseline;
        }
        Assert.That(Gap(quirksOptions), Is.EqualTo(9.99609375).Within(0.0001)); // 13.33px in whole 1/64px
        Assert.That(Gap(standardsOptions), Is.GreaterThan(10));
        // The public conversion path enables quirks only in browser-recovery mode for a document
        // without a doctype; strict mode stays standards.
        var browser = quirksOptions with { QuirksMode = false };
        Assert.That(Encoding.Latin1.GetString(Pdf(html, browser)), Is.Not.EqualTo(Encoding.Latin1.GetString(Pdf("<!doctype html>" + html, browser))));
        Assert.That(Pdf(html, browser with { Strict = true }), Is.EqualTo(Pdf("<!doctype html>" + html, browser with { Strict = true })));
    }

    // The distance from the baseline of "A" to the baseline of "B", with one block between them.
    private static double Between(string block, PdfOptions options)
    {
        var html = "<div>A</div>" + block + "<div>B</div>";
        var page = TextLayout.Layout(HtmlDocumentReader.Read(html, options, CancellationToken.None), options, CancellationToken.None)[0];
        return page.Runs.Single(r => r.Text == "A").Baseline - page.Runs.Single(r => r.Text == "B").Baseline;
    }

    private static PdfOptions WithImage(bool quirks) => new()
    {
        Fonts = [PdfFont.FromBytes(FontFixture.Create())], Strict = false, QuirksMode = quirks, Tagged = false,
        Images = new Dictionary<string, PdfImage> { ["i.jpg"] = PdfImage.FromBytes(JpegResourceTests.Bytes("rgb-420")) },
    };

    // Chrome in quirks mode gives a line that holds only images the height of the images: the block's
    // strut adds no room for descenders under them (the line height calculation quirk). 40px is 30pt.
    [TestCase("<div><img src='i.jpg' style='height:40px'></div>", 30)]
    [TestCase("<div><img src='i.jpg' style='height:4px'></div>", 3, Description = "shorter than a line of text")]
    [TestCase("<div> <img src='i.jpg' style='height:40px'> </div>", 30, Description = "collapsed white space is not text")]
    [TestCase("<div><img src='i.jpg' style='height:40px;width:20px'><img src='i.jpg' style='height:20px;width:20px'></div>", 30)]
    [TestCase("<table style='border-spacing:0'><tr><td style='padding:0'><img src='i.jpg' style='height:40px'></td></tr></table>", 30)]
    public void QuirksModeGivesALineOfImagesTheHeightOfTheImages(string block, double height)
    {
        var line = Between("", WithImage(quirks: true));
        Assert.That(Between(block, WithImage(quirks: true)), Is.EqualTo(height + line).Within(0.0001));
        // Without the quirk the same line also holds the block's strut, so it is taller than the image.
        Assert.That(Between(block, WithImage(quirks: false)), Is.GreaterThan(height + line + 1));
    }

    // Text beside the image brings the strut back, in quirks mode as well.
    [Test]
    public void QuirksModeKeepsTheStrutOnALineWithTextBesideTheImage()
    {
        const string block = "<div><img src='i.jpg' style='height:40px'> AB</div>";
        Assert.That(Between(block, WithImage(quirks: true)), Is.EqualTo(Between(block, WithImage(quirks: false))).Within(0.0001));
    }

    // A document without a doctype is in quirks mode with or without an html element, in non-strict mode.
    [TestCase("<div>A</div><div><img src='i.jpg' style='height:40px'></div><div>B</div>")]
    [TestCase("<html><body><div>A</div><div><img src='i.jpg' style='height:40px'></div><div>B</div></body></html>")]
    [TestCase("  <!-- saved by a tool -->\n<div>A</div><div><img src='i.jpg' style='height:40px'></div><div>B</div>")]
    public void ADocumentWithoutADoctypeIsLaidOutInQuirksMode(string html)
    {
        var options = WithImage(quirks: false);
        Assert.That(Encoding.Latin1.GetString(Pdf(html, options)), Is.Not.EqualTo(Encoding.Latin1.GetString(Pdf("<!DOCTYPE html>" + html, options))));
        Assert.That(Pdf(html, options with { Strict = true }), Is.EqualTo(Pdf("<!DOCTYPE html>" + html, options with { Strict = true })));
    }

    [Test]
    public void FallbackTypefaceCannotShiftThePrimaryFontLineBaseline()
    {
        var latin = PdfFont.FromBytes(FontFixture.Create(latinOnly: true));
        var fallback = UnusualFallback();
        var plain = Page("<p>A</p>", [latin, fallback]);
        var mixed = Page("<p>A中</p>", [latin, fallback]);
        Assert.That(mixed.Runs.Count, Is.EqualTo(2));
        Assert.That(mixed.Runs[1].Font, Is.SameAs(fallback));
        Assert.That(mixed.Runs[0].Baseline, Is.EqualTo(plain.Runs[0].Baseline).Within(0.0001));
        Assert.That(mixed.Runs[1].Baseline, Is.EqualTo(plain.Runs[0].Baseline).Within(0.0001));
    }

    [Test]
    public void FallbackTypefaceCannotChangeFollowingParagraphLineSpacing()
    {
        var latin = PdfFont.FromBytes(FontFixture.Create(latinOnly: true));
        var fallback = UnusualFallback();
        var plain = Page("<p>A</p><p>A</p>", [latin, fallback]);
        var mixed = Page("<p>A中</p><p>A</p>", [latin, fallback]);
        Assert.That(plain.Runs.Count, Is.EqualTo(2));
        Assert.That(mixed.Runs.Count, Is.EqualTo(3));
        Assert.That(mixed.Runs[2].Baseline, Is.EqualTo(plain.Runs[1].Baseline).Within(0.0001));
        Assert.That(plain.Runs[0].Baseline - plain.Runs[1].Baseline, Is.EqualTo(15.59765625).Within(0.0001)); // 20.8px in whole 1/64px
    }

    [Test]
    public void ExplicitLineHeightMustNotGrowToTheFontBoundingMetrics()
    {
        var font = UnusualFallback(ascender: 1200, descender: -500);
        var options = new PdfOptions { Fonts = [font] };
        var paragraphs = HtmlDocumentReader.Read(
            "<style>p{font-size:12pt;line-height:1;margin-top:0pt;margin-bottom:0pt}</style>" +
            "<p>A</p><p>A</p>",
            options, CancellationToken.None);
        var runs = TextLayout.Layout(paragraphs, options, CancellationToken.None)[0].Runs;
        Assert.That(runs, Has.Count.EqualTo(2));
        Assert.That(runs[0].Baseline - runs[1].Baseline, Is.EqualTo(12).Within(0.0001));
    }

    [Test]
    public void LargerInlineFontStillContributesToLineBoxHeight()
    {
        var font = PdfFont.FromBytes(FontFixture.Create());
        var options = new PdfOptions { Fonts = [font] };
        var paragraphs = HtmlDocumentReader.Read(
            "<style>p{font-size:12pt;line-height:1.3;margin-top:0pt;margin-bottom:0pt}</style>" +
            "<p>A<span style='font-size:24pt'>B</span></p><p>A</p>",
            options, CancellationToken.None);
        var runs = TextLayout.Layout(paragraphs, options, CancellationToken.None)[0].Runs;
        Assert.That(runs, Has.Count.EqualTo(3));
        Assert.That(runs[0].Baseline, Is.EqualTo(runs[1].Baseline).Within(0.0001));
        Assert.That(runs[0].Baseline - runs[2].Baseline, Is.GreaterThan(15.6),
            "Larger inline text should expand the line above the 12pt strut.");
    }
}
