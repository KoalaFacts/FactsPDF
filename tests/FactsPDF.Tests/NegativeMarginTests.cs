using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// A negative horizontal margin moves that edge of a block box out of its containing block: the
/// row of a gutter grid sits in the padding of its container. The box is the box an equal change
/// of the container's padding gives. Where the margin is not read, or would move the box out of
/// the page area (Chrome cuts it there), the document still fails.
/// </summary>
[TestFixture]
public sealed class NegativeMarginTests
{
    private static byte[] Pdf(string body) => FactsPDF.Pdf.Write().WithPage(p => p.Size(400, 300).Margin(20))
        .ToBytes($"<!doctype html><html><body style='margin:0'>{body}</body></html>");

    [TestCase("margin-left:-15pt;margin-right:-15pt", "0")]
    [TestCase("margin:0 -15pt", "0")]
    [TestCase("margin-left:-15pt", "0 15pt 0 0")]
    [TestCase("margin-right:-10pt", "0 5pt 0 15pt")]
    [TestCase("margin-left:calc(-1 * 15pt);margin-right:calc(5pt - 20pt)", "0")]
    public void ABlockReachesIntoThePaddingOfItsContainer(string margins, string padding)
    {
        const string row = "<p>Net thirty days from the date of the invoice, payable by transfer.</p>";
        Assert.That(Pdf($"<div style='padding:0 15pt'><div style='{margins};background:#9cf'>{row}</div></div>"),
            Is.EqualTo(Pdf($"<div style='padding:{padding}'><div style='background:#9cf'>{row}</div></div>")));
    }

    [Test]
    public void AFlexRowReachesIntoThePaddingOfItsContainer()
    {
        const string columns = "<div style='width:50%'>Left</div><div style='width:50%'>Right</div>";
        Assert.That(Pdf($"<div style='padding:0 15pt'><div style='display:flex;margin:0 -15pt'>{columns}</div></div>"),
            Is.EqualTo(Pdf($"<div><div style='display:flex'>{columns}</div></div>")));
    }

    [TestCase("<div style='margin-left:-5pt'>A</div>", Description = "out of the page area")]
    [TestCase("<div style='padding:0 5pt'><div style='margin-right:-6pt'>A</div></div>", Description = "out of the page area")]
    [TestCase("<p style='margin-left:-5pt'>A</p>", Description = "text")]
    [TestCase("<div style='padding:0 15pt'><table style='margin-left:-5pt'><tr><td>A</td></tr></table></div>", Description = "a table")]
    [TestCase("<div style='padding:0 15pt'><div style='display:flex'><div style='margin-left:-5pt'>A</div></div></div>", Description = "a flex item")]
    [TestCase("<div style='padding:0 15pt'>A <span style='margin-left:-5pt'>B</span></div>", Description = "an inline box")]
    [TestCase("<div style='padding:0 15pt'>A <div style='display:inline-block;margin-left:-5pt'>B</div></div>", Description = "an inline-block box")]
    public void WhereTheMarginIsNotReadTheDocumentFails(string body) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(body))!.Code, Is.EqualTo("FPDF1201"));

    [TestCase("<div style='margin-top:-5%'>A</div>", "FPDF1202", Description = "a percentage")]
    [TestCase("<p style='margin-top:-5pt'>A</p>", "FPDF1202", Description = "a paragraph")]
    [TestCase("<ul style='margin-top:-5pt'><li>A</li></ul>", "FPDF1202", Description = "a list")]
    [TestCase("<table style='margin-top:-5pt'><tr><td>A</td></tr></table>", "FPDF1202", Description = "a table")]
    [TestCase("<div style='display:flex'><div style='margin-top:-5pt'>A</div></div>", "FPDF1202", Description = "a flex item")]
    [TestCase("<div style='float:left;margin-top:-5pt'>A</div>", "FPDF1302", Description = "a float")]
    public void WhereANegativeVerticalMarginIsNotLaidOutTheDocumentFails(string body, string code) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf($"<div style='padding:15pt'>{body}</div>"))!.Code, Is.EqualTo(code));

    // Adjoining margins collapse to the largest positive one plus the most negative one (CSS 2.1 section 8.3.1);
    // compared with Chrome on 18 pages.
    [TestCase("<div style='height:30pt'></div><div style='margin-top:-10pt'>A</div>", "<div style='height:20pt'></div><div>A</div>", TestName = "a negative top margin pulls the box up")]
    [TestCase("<div style='margin-bottom:-10pt'>A</div><div style='margin-top:30pt'>B</div>", "<div>A</div><div style='margin-top:20pt'>B</div>", TestName = "a negative margin is added to the positive one it adjoins")]
    [TestCase("<div style='height:40pt;margin-bottom:-6pt'>A</div><div style='margin-top:-14pt'>B</div><div>C</div>", "<div style='height:40pt'>A</div><div style='margin-top:-14pt'>B</div><div>C</div>", TestName = "of two negative margins the more negative one counts")]
    [TestCase("<div>A</div><hr style='margin:8pt 0 -4pt'><div>C</div>", "<div>A</div><hr style='margin:8pt 0 0'><div style='margin-top:-4pt'>C</div>", TestName = "a rule")]
    public void ANegativeVerticalMarginJoinsTheMarginsItAdjoins(string body, string same) =>
        Assert.That(Pdf($"<div style='padding:15pt'>{body}</div>"), Is.EqualTo(Pdf($"<div style='padding:15pt'>{same}</div>")));

    // Chrome paints block backgrounds under all text and overlapping inline boxes in tree order, which is not modelled.
    [TestCase("<div>A</div><div style='margin-top:-16pt'>B</div>", "pulls text")]
    [TestCase("<div>A</div><div style='margin-top:-10pt;background:#eee'>B</div>", "pulls a background")]
    [TestCase("<div style='height:30pt'>A</div><div style='margin-top:-10pt;display:flex'><div>B</div></div>", "")]
    public void WhatANegativeMarginPullsOverEarlierContentMustNotNeedAPaintOrder(string body, string message)
    {
        var error = Assert.Throws<FactsPdfException>(() => Pdf($"<div style='padding:15pt'>{body}</div>"))!;
        Assert.That(error.Message, Does.Contain(message));
    }

    [Test]
    public void ALastChildsNegativeMarginPassesThroughItsParent()
    {
        static double Last(string body) => TableLayoutTests.Layout($"<body style='margin:0'>{body}", new PdfOptions { Tagged = false }).Single().Runs.Single(run => run.Text == "C").Baseline;
        Assert.That(Last("<div>A</div><div><div style='margin-bottom:-8pt'>B</div></div><div>C</div>"),
            Is.EqualTo(Last("<div>A</div><div>B</div><div style='margin-top:-8pt'>C</div>")).Within(0.001));
    }

    [Test]
    public void ANegativeBottomMarginInsideAPaddedBoxShortensIt()
    {
        static double Height(string body) => TableLayoutTests.Layout($"<body style='margin:0'>{body}", new PdfOptions { Tagged = false }).Single().PaintBoxes.Single().Height;
        var pulled = Height("<div style='padding:6pt;background:#eee'><div style='margin-bottom:-4pt'>A</div></div>");
        var plain = Height("<div style='padding:6pt;background:#eee'><div>A</div></div>");
        Assert.That(plain - pulled, Is.EqualTo(4).Within(0.001));
    }
}
