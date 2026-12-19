using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// In-document links (href="#name"), as Chrome prints them: the link annotation jumps to a named
/// destination (/Dest /name) that the catalog's /Dests places at the top-left corner of the target's
/// border box ([page /XYZ left top 0]). The target is the first element whose id is the name; a name no
/// element has writes no annotation, without an error. Targets
/// Inline boxes are placed at their first border box too; targets FactsPDF cannot place (table-part,
/// flex or grid items, box-less elements) fail FPDF1103.
/// </summary>
[TestFixture]
public sealed class FragmentLinkTests
{
    // 300pt high pages with 20pt margins; the body has no margin, so a first block starts at (20, 20).
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 260, PageHeight = 300, Margin = 20,
        Images = new Dictionary<string, PdfImage> { ["logo"] = PdfImage.FromBytes(PngFixture.Image([0, 80, 100], type: 0)) } };

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert("<body style='margin:0'>" + html + "</body>", output, options ?? Page);
        return output.ToArray();
    }

    private static string Text(string html, PdfOptions? options = null) => Encoding.Latin1.GetString(Pdf(html, options));

    private static FactsPdfException Fails(string html)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert("<body style='margin:0'>" + html + "</body>", output, Page))!;
        Assert.That(output.Length, Is.Zero);
        return error;
    }

    [Test]
    public void ALinkToABlockJumpsToTheCornerOfItsBorderBox()
    {
        // The margins move the border box to (30, 35): 265pt from the bottom of the 300pt page.
        var text = Text("<div id='total' style='margin:15pt 0 0 10pt;border:1pt solid #000'>Total</div><p><a href='#total'>See the total</a></p>");
        Assert.Multiple(() =>
        {
            Assert.That(Regex.Count(text, "/Subtype /Link"), Is.EqualTo(1));
            Assert.That(text, Does.Contain("/Border [0 0 0] /Dest /total"));
            Assert.That(text, Does.Match(@"/Dests << /total \[\d+ 0 R /XYZ 30 265 0\] >>"));
            Assert.That(text, Does.Not.Contain("/URI"));
        });
    }

    [Test]
    public void AForwardLinkReachesATargetOnALaterPage()
    {
        var text = Text("<p><a href='#appendix'>Appendix</a></p><div id='appendix' style='break-before:page'>Appendix</div>");
        var kids = Regex.Match(text, @"/Kids \[(\d+) 0 R (\d+) 0 R\]");
        Assert.That(kids.Success, Is.True);
        Assert.That(text, Does.Contain("/Dests << /appendix [" + kids.Groups[2].Value + " 0 R /XYZ 20 280 0] >>"));
    }

    [Test]
    public void LinksToOneTargetShareOneDestination()
    {
        var text = Text("<div id='s'>Summary</div><p><a href='#s'>one</a> and <a href='#s'>two</a></p>");
        Assert.Multiple(() =>
        {
            Assert.That(Regex.Count(text, "/Dest /s"), Is.EqualTo(2));
            Assert.That(Regex.Count(text, "/XYZ"), Is.EqualTo(1));
        });
    }

    // Chrome writes no annotation for a name no element has (FindAnchor finds nothing); the text is still
    // drawn as a link, and the PDF equals blue underlined text.
    [TestCase("#missing")]
    [TestCase("#")]
    [TestCase("#Total")]
    public void ANameNoElementHasWritesNoAnnotation(string href)
    {
        var pdf = Pdf($"<div id='total'>T</div><p>See <a href=\"{href}\">the text</a> now</p>");
        var text = Encoding.Latin1.GetString(pdf);
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Not.Contain("/Annots"));
            Assert.That(text, Does.Not.Contain("/Dests"));
            Assert.That(pdf, Is.EqualTo(Pdf("<div id='total'>T</div><p>See <span style=\"color:#0000ee;text-decoration:underline\">the text</span> now</p>")));
        });
    }

    // Over-correction: ids that no link names change nothing.
    [Test]
    public void IdsWithoutLinksChangeNothing()
        => Assert.That(Pdf("<div id='a'>A</div><p id='b'>B <span id='c'>C</span></p>"), Is.EqualTo(Pdf("<div>A</div><p>B <span>C</span></p>")));

    [Test]
    public void AnImageInsideAnInDocumentLinkIsClickable()
    {
        var text = Text("<div id='top'>Top</div><p><a href='#top'><img src='logo' alt='Back to top'></a></p>");
        Assert.That(Regex.Count(text, "/Dest /top"), Is.EqualTo(1));
    }

    // PDF name syntax: delimiters in a destination name are written as #xx.
    [Test]
    public void DelimitersInADestinationNameAreEscaped()
    {
        var text = Text("<div id='a/b(1)'>T</div><p><a href='#a/b(1)'>go</a></p>");
        Assert.That(text, Does.Contain("/Dest /a#2Fb#281#29 "));
        Assert.That(text, Does.Contain("/Dests << /a#2Fb#281#29 ["));
    }

    [TestCase("<div id='n' style='display:none'>Hidden</div><p><a href='#n'>go</a></p>")]
    [TestCase("<table><tr><td id='n'>Cell</td></tr></table><p><a href='#n'>go</a></p>")]
    [TestCase("<div style='display:flex'><div id='n'>Item</div></div><p><a href='#n'>go</a></p>")]
    public void ATargetWithoutABlockBoxInNormalFlowFails(string html)
        => Assert.That(Fails(html).Code, Is.EqualTo("FPDF1103"));

    [Test]
    public void ALinkToAnInlineBoxJumpsToItsFirstBorderBox()
    {
        var text = Text("<p><span id='n'>Here</span></p><p><a href='#n'>go</a></p>");
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("/Dest /n"));
            Assert.That(text, Does.Match(@"/Dests << /n \[\d+ 0 R /XYZ 20 266.8 0\] >>"));
        });
    }

    [Test]
    public void NonStrictModeWarnsAndWritesNoAnnotationForAnUnplaceableTarget()
    {
        PdfWarnings? warnings = null;
        var text = Text("<table><tr><td id='n'>Cell</td></tr></table><p><a href='#n'>go</a></p>",
            Page with { Strict = false, WarningHandler = w => warnings = w });
        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Not.Contain("/Annots"));
            Assert.That(warnings!.Items.Select(w => w.Code), Is.EqualTo(new[] { "FPDF1103" }));
        });
    }

    [TestCase("#a%20b")]
    [TestCase("#a b")]
    [TestCase("#café")]
    [TestCase("#a#b")]
    public void FragmentsThatAreNotExactAsciiNamesFail(string href)
        => Assert.That(Fails($"<div id='x'>T</div><p><a href=\"{href}\">go</a></p>").Code, Is.EqualTo("FPDF1103"));
}
