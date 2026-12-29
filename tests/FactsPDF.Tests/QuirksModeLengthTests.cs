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

    private static string Body(string content) => $"<html><body>{content}<div>END</div></body></html>";

    private static string Cell(string content) => Body($"<div>AB</div><table><tr><td>{content}</td></tr></table>");

    // Chrome drops the user-agent margin above a paragraph, heading, list or quote that opens the body or a
    // cell, through plain blocks, and the one below a paragraph that ends a cell.
    [TestCase("<p>AB</p><p>CD</p>", "<p style='margin-top:0'>AB</p><p>CD</p>")]
    [TestCase("<h2 style='font-weight:normal'>AB</h2><p>CD</p>", "<h2 style='font-weight:normal;margin-top:0'>AB</h2><p>CD</p>")]
    [TestCase("<ul><li>AB</li></ul>", "<ul style='margin-top:0'><li>AB</li></ul>")]
    [TestCase("<blockquote>AB</blockquote>", "<blockquote style='margin-top:0'>AB</blockquote>")]
    [TestCase("<div><div><p>AB</p></div></div><p>CD</p>", "<div><div><p style='margin-top:0'>AB</p></div></div><p>CD</p>")]
    public void ADefaultMarginThatOpensTheBodyIsDroppedWithoutADoctype(string html, string same)
    {
        Assert.That(Pdf(Body(html)), Is.EqualTo(Pdf(Body(same))));
        Assert.That(Pdf("<!doctype html>" + Body(html)), Is.Not.EqualTo(Pdf("<!doctype html>" + Body(same))));
    }

    // What comes before the doctype does not hide it, and a document written as XML has no quirks mode.
    [TestCase("<!-- licence -->\n<!doctype html>")]
    [TestCase("<!-- a --><!-- b -->  <!DOCTYPE html>")]
    [TestCase("<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<!DOCTYPE html PUBLIC \"-//W3C//DTD XHTML 1.1//EN\" \"http://www.w3.org/TR/xhtml11/DTD/xhtml11.dtd\">")]
    [TestCase("<?xml version=\"1.0\"?>")]
    public void ADoctypeAfterCommentsOrAnXmlDocumentIsNotQuirksMode(string prefix) =>
        Assert.That(Pdf(prefix + Body("<p>AB</p>")), Is.EqualTo(Pdf("<!doctype html>" + Body("<p>AB</p>"))));

    [Test]
    public void TheXhtmlNamespaceOnTheRootIsNotQuirksModeAndACommentAloneIs()
    {
        const string page = "<head></head><body><p>AB</p></body></html>";
        Assert.That(Pdf("<html xmlns=\"http://www.w3.org/1999/xhtml\">" + page), Is.EqualTo(Pdf("<!doctype html><html>" + page)));
        Assert.That(Pdf("<!-- no doctype --><html>" + page), Is.EqualTo(Pdf("<html>" + page)));
        Assert.That(Pdf("<html>" + page), Is.Not.EqualTo(Pdf("<!doctype html><html>" + page)));
    }

    [TestCase("<p>AB</p>", "<p style='margin:0'>AB</p>")]
    [TestCase("<p>AB</p><p>CD</p>", "<p style='margin-top:0'>AB</p><p style='margin-bottom:0'>CD</p>")]
    [TestCase("<div><p>AB</p></div>", "<div><p style='margin:0'>AB</p></div>")]
    [TestCase("<h2 style='font-weight:normal'>AB</h2><p>CD</p>", "<h2 style='font-weight:normal;margin-top:0'>AB</h2><p style='margin-bottom:0'>CD</p>")]
    [TestCase("<ul><li>AB</li></ul>", "<ul style='margin-top:0'><li>AB</li></ul>")]
    [TestCase("AB<p>CD</p>", "AB<p style='margin-bottom:0'>CD</p>")]
    [TestCase("<p>AB</p>CD", "<p style='margin-top:0'>AB</p>CD")]
    public void DefaultMarginsAtTheEdgesOfACellAreDroppedWithoutADoctype(string html, string same) =>
        Assert.That(Pdf(Cell(html)), Is.EqualTo(Pdf(Cell(same))));

    // What stays: a margin the author set, a margin behind padding, and a margin after other content.
    [TestCase("<p style='margin:12pt 0'>AB</p>", "<p style='margin:0 0 12pt'>AB</p>")]
    [TestCase("<div style='padding:1px'><p>AB</p></div>", "<div style='padding:1px'><p style='margin-top:0'>AB</p></div>")]
    [TestCase("AB<p>CD</p>", "AB<p style='margin-top:0'>CD</p>")]
    public void OtherMarginsStayWithoutADoctype(string html, string different)
    {
        Assert.That(Pdf(Body(html)), Is.Not.EqualTo(Pdf(Body(different))));
        Assert.That(Pdf(Cell(html)), Is.Not.EqualTo(Pdf(Cell(different))));
    }

    [Test]
    public void AbsoluteListItemIsRefusedInsteadOfStayingInFlow()
    {
        var error = Assert.Throws<FactsPdfException>(() =>
            Pdf("<!doctype html><ul><li style='position:absolute'>AB</li><li>CD</li></ul>"));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
    }
}
