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
        Assert.That(Gap(quirksOptions), Is.EqualTo(10).Within(0.0001));
        Assert.That(Gap(standardsOptions), Is.GreaterThan(10));
        // The public conversion path enables quirks only in browser-recovery mode for a full document
        // without an HTML5 doctype; strict mode stays standards.
        var browser = quirksOptions with { QuirksMode = false };
        Assert.That(Encoding.Latin1.GetString(Pdf(html, browser)), Is.Not.EqualTo(Encoding.Latin1.GetString(Pdf("<!doctype html>" + html, browser))));
        Assert.That(Pdf(html, browser with { Strict = true }), Is.EqualTo(Pdf("<!doctype html>" + html, browser with { Strict = true })));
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
        Assert.That(plain.Runs[0].Baseline - plain.Runs[1].Baseline, Is.EqualTo(15.6).Within(0.0001));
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
