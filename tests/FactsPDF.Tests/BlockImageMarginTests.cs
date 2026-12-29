using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// An img with display:block is a block box: its margins place it like a block of its own width.
/// Auto side margins share the room left (the centred logo), and vertical margins collapse with
/// the margins beside them.
/// </summary>
[TestFixture]
public sealed class BlockImageMarginTests
{
    private const string Pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private static byte[] Pdf(string body, bool strict = true) => FactsPDF.Pdf.Write().WithStrict(strict).WithPage(p => p.Size(400, 300).Margin(20))
        .ToBytes($"<!doctype html><html><body style='margin:0'>{body}</body></html>");

    private static string Image(string style) => $"<img alt='' style='display:block;width:60pt;height:20pt;{style}' src='{Pixel}'>";

    // The page area is 360pt wide and the image 60pt, so 300pt are free.
    [TestCase("margin:0 auto", "margin-left:150pt")]
    [TestCase("margin-left:auto", "margin-left:300pt")]
    [TestCase("margin-left:auto;margin-right:100pt", "margin-left:200pt")]
    [TestCase("margin-left:30pt;margin-right:auto", "margin-left:30pt")]
    [TestCase("margin-left:10%", "margin-left:36pt")]
    public void SideMarginsPlaceTheImage(string margins, string same) =>
        Assert.That(Pdf($"<div>{Image(margins)}</div>"), Is.EqualTo(Pdf($"<div style='{same}'>{Image("")}</div>")));

    [Test]
    public void AutoMarginsMoveTheImage() =>
        Assert.That(Pdf($"<div>{Image("margin:0 auto")}</div>"), Is.Not.EqualTo(Pdf($"<div>{Image("")}</div>")));

    [Test]
    public void VerticalMarginsCollapseWithTheMarginsBesideThem()
    {
        const string before = "<p style='margin:0 0 12pt'>Before</p>", after = "<p style='margin:8pt 0 0'>After</p>";
        // 30pt wins over the paragraph's 12pt above; 20pt wins over the paragraph's 8pt below.
        Assert.That(Pdf($"<div>{before}{Image("margin:30pt 0 20pt")}{after}</div>"),
            Is.EqualTo(Pdf($"<div><p style='margin:0 0 30pt'>Before</p>{Image("")}<p style='margin:20pt 0 0'>After</p></div>")));
        Assert.That(Pdf($"<div>{before}{Image("margin:5pt 0")}{after}</div>"), Is.EqualTo(Pdf($"<div>{before}{Image("")}{after}</div>")));
    }

    [Test]
    public void AnInlineImageStillTakesNoSideMargin()
    {
        var html = $"<p>A <img alt='' style='width:20pt;height:20pt;margin-left:5pt' src='{Pixel}'> B</p>";
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html))!.Code, Is.EqualTo("FPDF1201"));
        Assert.That(Assert.Throws<FactsPdfException>(() => Pdf(html, strict: false))!.Code, Is.EqualTo("FPDF1201"));
    }
}
