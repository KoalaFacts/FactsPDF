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

    [TestCase("margin-top:-5pt")]
    [TestCase("margin-bottom:-5pt")]
    public void NegativeVerticalMarginsStillFail(string margin) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf($"<div style='padding:15pt'><div style='{margin}'>A</div></div>"))!.Code, Is.EqualTo("FPDF1202"));
}
