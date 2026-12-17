using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Outlines paint on every box kind now, including inline, list, table and page boxes. Resets such
/// as a{outline:none}, img{outline:0} or li{outline-style:none} paint nothing and leave the PDF
/// bytes equal to the page without them.
/// </summary>
[TestFixture]
public sealed class OutlineNoneResetTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private const string Body =
        "<h1 style='font-weight:normal'>Invoice</h1><p>Total <span>due</span> <span>now</span></p>" +
        "<ul><li>One</li></ul>" +
        "<table style='width:120pt'><colgroup><col style='width:120pt'></colgroup><tbody><tr><td>Cell</td></tr></tbody></table>" +
        "<div><p>Panel text</p></div>";

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        return output.ToArray();
    }

    [TestCase("outline:none")]
    [TestCase("outline:0")]
    [TestCase("outline:0 none")]
    [TestCase("outline:none !important")]
    [TestCase("OUTLINE:NONE")]
    [TestCase("outline-style:none")]
    [TestCase("outline-style:initial")]
    [TestCase("outline-style:unset")]
    [TestCase("outline-width:0")]
    [TestCase("outline:initial")]
    [TestCase("outline:unset")]
    public void ResetOnEveryNonPanelElementRendersLikeThePageWithoutIt(string declaration)
    {
        var rule = $"<style>h1,p,span,ul,li,table,tbody,tr,td{{{declaration}}}</style>";
        Assert.That(Pdf(rule + Body), Is.EqualTo(Pdf(Body)));
    }

    [TestCase("<p style='outline:none'>A</p>")]
    [TestCase("<p>A <span style='outline:0'>B</span></p>")]
    [TestCase("<table style='width:120pt'><colgroup><col style='width:120pt'></colgroup><tbody><tr><td style='outline:none'>A</td></tr></tbody></table>")]
    public void InlineResetRendersLikeThePageWithoutIt(string html)
    {
        var plain = html.Replace(" style='outline:none'", "", StringComparison.Ordinal)
            .Replace(" style='outline:0'", "", StringComparison.Ordinal);
        Assert.That(Pdf(html), Is.EqualTo(Pdf(plain)));
    }

    [Test]
    public void PanelOutlinesStillPaint()
    {
        const string panel = "<div style='outline:2pt solid #234;padding:6pt'><p>Panel</p></div>";
        Assert.That(Pdf(panel), Is.Not.EqualTo(Pdf("<div style='padding:6pt'><p>Panel</p></div>")));
        Assert.That(Pdf("<style>p{outline:none}</style>" + panel), Is.EqualTo(Pdf(panel)));
    }

    [Test]
    public void OutlinesOutsidePanelsNowPaintInsteadOfFailing()
    {
        Assert.That(Pdf("<ul><li style='outline:1pt solid red'>A</li></ul>"),
            Is.Not.EqualTo(Pdf("<ul><li>A</li></ul>")));
        Assert.That(Pdf("<p>A <span style='border:1pt solid #444;background:#e8eef8;outline:thin dotted'>B</span></p>"),
            Is.Not.EqualTo(Pdf("<p>A <span style='border:1pt solid #444;background:#e8eef8'>B</span></p>")));
        Assert.That(Pdf("<style>td{outline:solid}</style><table style='width:120pt'><colgroup><col style='width:120pt'></colgroup><tbody><tr><td>A</td></tr></tbody></table>").Length,
            Is.GreaterThan(0));
        Assert.That(Pdf("<style>li{outline:none} li{outline-style:solid}</style><ul><li>A</li></ul>"),
            Is.Not.EqualTo(Pdf("<ul><li>A</li></ul>")));
        Assert.That(Pdf("<ul><li style='outline-style:inherit'>A</li></ul>").Length, Is.GreaterThan(0));
    }

    [TestCase("<p style='outline:none none'>A</p>")]
    [TestCase("<p style='outline:red blue'>A</p>")]
    [TestCase("<p style='outline-style:hidden'>A</p>")]
    [TestCase("<p style='outline:url(x)'>A</p>")]
    public void MalformedOutlineStillFailsValidation(string html)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf(html));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
    }
}
