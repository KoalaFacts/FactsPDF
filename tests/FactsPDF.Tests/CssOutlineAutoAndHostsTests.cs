using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Chrome's auto focus-ring outline, currentcolor banded outlines and outlines on inline, list, table, image and page boxes.</summary>
[TestFixture]
public sealed class CssOutlineAutoAndHostsTests
{
    private static readonly PdfOptions Options = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Options);
        return output.ToArray();
    }

    [TestCase("outline-style:auto")]
    [TestCase("outline:auto")]
    [TestCase("outline:thin auto")]
    [TestCase("outline:2pt auto #c02040")]
    public void AutoOutlinePaintsTheFocusRing(string declaration)
        => Assert.That(Pdf($"<style>.target{{width:120pt;{declaration}}}</style><div class='target'>A</div>"),
            Is.Not.EqualTo(Pdf("<style>.target{width:120pt}</style><div class='target'>A</div>")));

    [Test]
    public void AutoIgnoresOutlineWidthAndColourDefaultsToCurrentcolor()
        => Assert.That(Pdf("<div style='color:#222222;outline:thin auto #222222'>A</div>"),
            Is.EqualTo(Pdf("<div style='color:#222222;outline-style:auto'>A</div>")));

    [TestCase("groove")]
    [TestCase("ridge")]
    [TestCase("inset")]
    [TestCase("outset")]
    public void CurrentcolorBandedOutlinesUseChromeShades(string style)
        => Assert.That(Pdf($"<div style='outline-style:{style}'>A</div>"),
            Is.Not.EqualTo(Pdf("<div>A</div>")));

    [Test]
    public void CurrentcolorGrooveUsesBlinkDarkAndLightShades()
    {
        var ink = new Rgb(0x22 / 255d, 0x22 / 255d, 0x22 / 255d);
        var (lit, dark) = BorderBands.Shades(ink);
        Assert.That(Math.Round(lit.R * 255), Is.EqualTo(0x76));
        Assert.That(Math.Round(dark.R * 255), Is.EqualTo(0));
    }

    [Test]
    public void OutlinesOnInlineSpansAndListItemsPaint()
    {
        const string inlinePlain = "<style>.target{background:#e8eef8;border:1pt solid #444}</style><p>Lead <span class='target'>Target</span> tail</p>";
        Assert.That(Pdf(inlinePlain + "<style>.target{outline-style:auto}</style>"),
            Is.Not.EqualTo(Pdf(inlinePlain)), "inline auto");
        Assert.That(Pdf(inlinePlain + "<style>.target{outline:3px groove}</style>"),
            Is.Not.EqualTo(Pdf(inlinePlain)), "inline groove");
        const string listPlain = "<style>ul{padding-left:20pt;margin:0}.target{background:#e8eef8;border:1pt solid #444}</style><ul><li class='target'>Item</li></ul>";
        Assert.That(Pdf(listPlain + "<style>.target{outline-style:auto}</style>"), Is.Not.EqualTo(Pdf(listPlain)), "li auto");
        Assert.That(Pdf(listPlain + "<style>.target{outline:3px groove}</style>"), Is.Not.EqualTo(Pdf(listPlain)), "li groove");
    }

    [Test]
    public void PageAutoOutlinePaintsAroundThePageArea()
    {
        const string body = "<p>Page box text</p>";
        var plain = Pdf(body);
        Assert.That(Pdf("<style>@page{outline-style:auto}</style>" + body), Is.Not.EqualTo(plain));
        Assert.That(Pdf("<style>@page{outline-style:auto}@page{outline-style:inherit}</style>" + body), Is.EqualTo(plain));
        Assert.That(Pdf("<style>@page{outline-style:none}</style>" + body), Is.EqualTo(plain));
    }

    [TestCase("<style>@page{outline-style:solid}</style><p>x</p>", "FPDF1202")]
    [TestCase("<style>@page :first{outline-style:auto}</style><p>x</p>", "FPDF1204")]
    public void UnsupportedPageOutlinesFailExplicitly(string html, string code)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(html));
        Assert.That(error!.Code, Is.EqualTo(code));
    }
}
