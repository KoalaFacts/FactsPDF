using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Where Chrome paints a line of text. Measured on Windows (Arial, Times New Roman, Calibri, Segoe UI, Verdana,
/// Georgia) and Linux (Liberation Sans, Liberation Serif, FreeSans): 17 sizes by 14 line heights each, all matched.
/// The fixture font's ascent is 0.8em and its descent 0.2em.
/// </summary>
[TestFixture]
public sealed class LineSnappingTests
{
    private static readonly PdfOptions Page = new()
    {
        PageWidth = 300, PageHeight = 300, Margin = 0, Fonts = [PdfFont.FromBytes(FontFixture.Create())]
    };

    // Baselines in CSS pixels below the page's top, as laid out and as painted.
    private static double[] Baselines(string html, bool painted = false)
    {
        var page = TextLayout.Layout(HtmlDocumentReader.ReadTree("<style>body{margin:0}</style>" + html, Page, default), Page, default).Single();
        if (painted) LineSnapping.Snap(page.Runs, Page.PageHeight);
        return [.. page.Runs.Select(run => Math.Round((Page.PageHeight - run.Baseline) * 4 / 3, 4))];
    }

    // The ascent and descent round to whole pixels and the ascent takes the whole pixels of half the leading.
    [TestCase("20px", "20px", 16)]
    [TestCase("20px", "23px", 17)]
    [TestCase("20px", "24px", 18)]
    [TestCase("20px", "17px", 14)]
    [TestCase("13px", "13px", 10)]
    [TestCase("13px", "1.5", 13)]
    // 19.98px is 19 63/64px: a layout unit short of the font's height, which halves to nothing.
    [TestCase("20px", "19.98px", 16)]
    [TestCase("20px", "19.96px", 15)]
    public void TheLeadingAboveALineIsWholePixels(string size, string lineHeight, double baseline)
        => Assert.That(Baselines($"<div style='font-size:{size};line-height:{lineHeight}'>A</div>"), Is.EqualTo(new[] { baseline }));

    [Test]
    public void LinesAdvanceByLayoutUnitsAndPaintOnWholePixels()
    {
        const string html = "<div style='font-size:14.4px;line-height:1.5'>A<br>A<br>A<br>A</div>";
        Assert.That(Baselines(html), Is.EqualTo(new[] { 15, 36.6094, 58.2188, 79.8281 }));
        Assert.That(Baselines(html, painted: true), Is.EqualTo(new[] { 15d, 37, 58, 80 }));
    }

    // A number multiplies the font size rounded to a layout unit; a length is rounded itself. 266 combinations of
    // size and line height equal Chrome 159's.
    [TestCase("14.4px", "1.55", 1429)]
    [TestCase("21.6px", "1.55", 2142)]
    [TestCase("12.8px", "150%", 1229)]
    [TestCase("16px", "17.3px", 1107)]
    public void ALineHeightIsWholeLayoutUnits(string size, string lineHeight, double units)
    {
        var lines = Baselines($"<div style='font-size:{size};line-height:{lineHeight}'>A<br>A</div>");
        Assert.That((lines[1] - lines[0]) * 64, Is.EqualTo(units).Within(0.01));
    }

    // The line moves as one: text raised by a fraction keeps its distance from the text beside it.
    [Test]
    public void AShiftedRunKeepsItsOffsetInTheLine()
    {
        const string html = "<div style='padding-top:0.4px;font-size:20px;line-height:30px'>A<span style='vertical-align:2.3px'>A</span></div>";
        var laidOut = Baselines(html);
        var painted = Baselines(html, painted: true);
        Assert.That(painted[0] - painted[1], Is.EqualTo(laidOut[0] - laidOut[1]).Within(0.001));
        Assert.That(painted[1] - laidOut[1], Is.EqualTo(-0.4).Within(0.02));
    }

    // A page shrunk to fit is laid out larger, so its margin is a fraction of a pixel there: the pixels count from the page area.
    [TestCase(0, 42)]
    [TestCase(20.25, 42.25)]
    public void LinesSnapFromTheGivenOrigin(double originTop, double expected)
    {
        var page = TextLayout.Layout(HtmlDocumentReader.ReadTree("<style>body{margin:0}</style><div style='padding-top:41.8px;font-size:20px;line-height:20px'>A</div>", Page, default), Page, default).Single();
        LineSnapping.Snap(page.Runs, Page.PageHeight, originTop * 0.75);
        Assert.That((Page.PageHeight - page.Runs[0].Baseline) * 4 / 3 - 16, Is.EqualTo(expected).Within(0.001));
    }

    [Test]
    public void TheBuiltInFontKeepsItsPlace()
    {
        var options = Page with { Fonts = [] };
        var page = TextLayout.Layout(HtmlDocumentReader.ReadTree("<p style='margin:0.7pt 0'>A</p>", options, default), options, default).Single();
        var before = page.Runs[0].Baseline;
        LineSnapping.Snap(page.Runs, options.PageHeight);
        Assert.That(page.Runs[0].Baseline, Is.EqualTo(before));
    }
}
