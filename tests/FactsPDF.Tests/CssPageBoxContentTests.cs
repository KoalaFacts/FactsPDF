using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>@page background-color and padding paint and shift content like Chrome's page box.</summary>
[TestFixture]
public sealed class CssPageBoxContentTests
{
    private const string Body = "<p>Page box text</p>";

    private static PdfOptions Effective(string html, PdfOptions? options = null)
    {
        options ??= new PdfOptions { PageWidth = 300, PageHeight = 400, Margin = 20 };
        var document = HtmlDocumentReader.ReadTree(html, options, default);
        return document.PageRules?.Apply(options, document.RootStyle, document.RootBox) ?? options;
    }

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, new PdfOptions { PageWidth = 300, PageHeight = 400, Margin = 20 });
        return output.ToArray();
    }

    [Test]
    public void UniformPaddingAddsToThePageMargins()
    {
        var effective = Effective("<style>@page{padding:9pt}</style>" + Body);
        Assert.That(effective.Margin, Is.EqualTo(29).Within(0.000001));
        Assert.That(effective.SideMargins, Is.Null);
    }

    [TestCase("padding:9pt", 9, 9, 9, 9)]
    [TestCase("padding-block:12px", 9, 0, 9, 0)]
    [TestCase("padding-inline-start:12px", 0, 0, 0, 9)]
    [TestCase("padding-top:9pt;padding-right:6pt;padding-bottom:3pt;padding-left:12pt", 9, 6, 3, 12)]
    public void PaddingSidesShiftTheContentArea(string declaration, double top, double right, double bottom, double left)
    {
        var effective = Effective($"<style>@page{{{declaration}}}</style>" + Body);
        Assert.That(effective.MarginTop, Is.EqualTo(20 + top).Within(0.000001));
        Assert.That(effective.MarginRight, Is.EqualTo(20 + right).Within(0.000001));
        Assert.That(effective.MarginBottom, Is.EqualTo(20 + bottom).Within(0.000001));
        Assert.That(effective.MarginLeft, Is.EqualTo(20 + left).Within(0.000001));
    }

    [Test]
    public void LaterPaddingResetsTheEarlierValue()
    {
        var zeroed = Effective("<style>@page{padding:12px}@page{padding:0px}</style>" + Body);
        Assert.That(zeroed.Margin, Is.EqualTo(20).Within(0.000001));
    }

    [Test]
    public void PageBackgroundColourPaintsTheWholeSheet()
        => Assert.That(Pdf("<style>@page{background-color:#c02040}</style>" + Body), Is.Not.EqualTo(Pdf(Body)));

    [TestCase("transparent")]
    [TestCase("initial")]
    [TestCase("revert")]
    public void TransparentOrResetPageBackgroundPaintsNothing(string colour)
        => Assert.That(Pdf($"<style>@page{{background-color:{colour}}}</style>" + Body), Is.EqualTo(Pdf(Body)));

    [Test]
    public void InheritBackgroundTakesTheHtmlBackground()
    {
        var document = HtmlDocumentReader.ReadTree(
            "<style>html{background-color:#2060c0}@page{background-color:inherit}</style>" + Body,
            new PdfOptions(), default);
        var effective = document.PageRules!.Apply(new PdfOptions(), document.RootStyle, document.RootBox);
        Assert.That(effective.PageBackground, Is.EqualTo(document.RootBox?.BackgroundColor));
        Assert.That(effective.PageBackground, Is.Not.Null);
    }

    [Test]
    public void InheritPageMarginKeepsTheEarlierRule()
    {
        var effective = Effective("<style>@page{margin-block:0px}@page{margin-block:inherit}</style>" + Body);
        Assert.That(effective.MarginTop, Is.EqualTo(0).Within(0.000001));
        Assert.That(effective.MarginBottom, Is.EqualTo(0).Within(0.000001));
        Assert.That(effective.MarginLeft, Is.EqualTo(20).Within(0.000001));
    }

    [TestCase("@page{padding:-1px}", "FPDF1202")]
    [TestCase("@page{padding:50%}", "FPDF1202")]
    [TestCase("@page{padding-top:9pt}@page :first{@top-left{content:'x'}}", "FPDF1201")]
    [TestCase("@page :first{background-color:#c02040}", "FPDF1204")]
    [TestCase("@page :first{padding:9pt}", "FPDF1204")]
    public void InvalidOrSelectorPageBoxesFail(string css, string code)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf("<style>" + css + "</style>" + Body));
        Assert.That(error!.Code, Is.EqualTo(code));
    }
}
