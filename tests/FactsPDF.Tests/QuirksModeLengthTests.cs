using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Which bare numbers a document without a doctype reads as CSS pixels in browser-recovery mode.</summary>
[TestFixture]
public sealed class QuirksModeLengthTests
{
    private static readonly PdfOptions Recovery = new() { Strict = false };

    private static byte[] Pdf(string html)
    {
        using var stream = new MemoryStream();
        PdfConverter.Convert(html, stream, Recovery);
        return stream.ToArray();
    }

    private static string Page(string style) =>
        $"<html><body><div style='background:#eee;{style}'>AB</div></body></html>";

    [TestCase("opacity:1")]
    [TestCase("opacity:.5")]
    [TestCase("z-index:2")]
    public void PlainNumbersKeepTheirMeaningWithoutADoctype(string declaration) =>
        Assert.That(Pdf(Page(declaration)), Is.EqualTo(Pdf("<!doctype html>" + Page(declaration))));

    [TestCase("width:120", "width:120px")]
    [TestCase("padding-left:12", "padding-left:12px")]
    [TestCase("height:40", "height:40px")]
    public void BareBoxLengthsArePixelsWithoutADoctype(string bare, string pixels) =>
        Assert.That(Pdf(Page(bare)), Is.EqualTo(Pdf(Page(pixels))));

    [Test]
    public void AutoVerticalMarginIsZeroInBlockFlowButRefusedOnFlexItems()
    {
        Assert.That(Pdf(Page("margin-top:auto")), Is.EqualTo(Pdf(Page("margin-top:0"))));
        var error = Assert.Throws<FactsPdfException>(() =>
            Pdf("<!doctype html><div style='display:flex'><div style='margin-top:auto'>AB</div></div>"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
    }

    private static string Table(string bodyStyle, string cellStyle = "") =>
        $"<html><body style='{bodyStyle}'><table><tr><td style='{cellStyle}'>AB</td><td>CD</td></tr></table></body></html>";

    [Test]
    public void ATableStartsItsTextStyleOverWithoutADoctype()
    {
        const string outside = "font-size:10pt;line-height:3;text-align:center";
        Assert.That(Pdf(Table(outside)), Is.EqualTo(Pdf(Table(""))));
        Assert.That(Pdf("<!doctype html>" + Table(outside)), Is.Not.EqualTo(Pdf("<!doctype html>" + Table(""))));
        // A rule on the cell still applies, and so does the colour from outside.
        Assert.That(Pdf(Table(outside, "font-size:10pt")), Is.Not.EqualTo(Pdf(Table(outside))));
        Assert.That(Pdf(Table("color:red")), Is.Not.EqualTo(Pdf(Table(""))));
    }

    [Test]
    public void ACellHeightIsItsBorderBoxWithoutADoctype()
    {
        const string cell = "height:40px;padding:5px;border:2px solid";
        Assert.That(Pdf(Table("", cell)), Is.EqualTo(Pdf(Table("", cell + ";box-sizing:border-box"))));
        Assert.That(Pdf("<!doctype html>" + Table("", cell)),
            Is.Not.EqualTo(Pdf("<!doctype html>" + Table("", cell + ";box-sizing:border-box"))));
    }

    [Test]
    public void AbsoluteListItemIsRefusedInsteadOfStayingInFlow()
    {
        var error = Assert.Throws<FactsPdfException>(() =>
            Pdf("<!doctype html><ul><li style='position:absolute'>AB</li><li>CD</li></ul>"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
    }
}
