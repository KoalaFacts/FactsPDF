using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// A line wider than its box under text-align:right or center. CSS Text 3 section 6.1 aligns a line
/// only within the room it has, so content that does not fit starts at the start edge and overflows
/// the end edge; it never moves out past the start edge (compared with Chrome on a paragraph, a div,
/// a table cell and flex items).
/// </summary>
[TestFixture]
public sealed class AlignedOverflowTests
{
    private const string Css = "<style>html,body{margin:0;padding:0}body{font-size:10pt;line-height:20pt}" +
        "p,div,table{margin:0;padding:0}table{border-spacing:0}td{padding:0}</style>";

    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20, Tagged = false };

    private static double X(string body, string text = "AAAAAAAA")
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + body, Page, default), Page, default)
            .SelectMany(page => page.Runs).First(run => run.Text == text).X;

    [TestCase("right")]
    [TestCase("center")]
    [TestCase("end")]
    public void AnOverflowingLineStartsAtTheStartEdge(string align)
    {
        Assert.That(X($"<p style='width:10pt;text-align:{align}'>AAAAAAAA</p>"), Is.EqualTo(20).Within(1e-9));
        Assert.That(X($"<div style='width:10pt;text-align:{align}'>AAAAAAAA</div>"), Is.EqualTo(20).Within(1e-9));
        Assert.That(X($"<div style='display:flex'><div style='width:10pt;text-align:{align}'>AAAAAAAA</div></div>"), Is.EqualTo(20).Within(1e-9));
    }

    [TestCase("right")]
    [TestCase("center")]
    public void AnOverflowingLineOfATableCellStartsAtTheCellsStartEdge(string align)
    {
        const string table = "<table style='table-layout:fixed;width:40pt'><tr><td style='width:30pt'>B</td>";
        Assert.That(X($"{table}<td style='text-align:{align}'>AAAAAAAA</td></tr></table>"), Is.EqualTo(50).Within(1e-9));
    }

    [Test]
    public void ALineThatFitsIsStillAligned()
    {
        var left = X("<p style='width:100pt'>AAAAAAAA</p>");
        var right = X("<p style='width:100pt;text-align:right'>AAAAAAAA</p>");
        var center = X("<p style='width:100pt;text-align:center'>AAAAAAAA</p>");
        Assert.That(left, Is.EqualTo(20).Within(1e-9));
        Assert.That(right, Is.GreaterThan(left));
        Assert.That(center - left, Is.EqualTo((right - left) / 2).Within(1e-9));
    }
}
