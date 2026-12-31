using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The block tree of a table cell lays out what a block tree lays out elsewhere: flex and grid containers, boxes
/// with a height, and paragraphs with margins of their own. 22 such cells were compared with Chrome.
/// </summary>
[TestFixture]
public sealed class TableCellBlockTreeTests
{
    private const string Css = "<style>html,body{margin:0;padding:0}body{font-size:10pt;line-height:20pt}" +
        "p,div{margin:0;padding:0}table{border-collapse:collapse;width:200pt}td{padding:0}</style>";

    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20, Tagged = false };

    private static List<PlacedText> Runs(string cell)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + "<table><tr><td>" + cell + "</td></tr></table>", Page, default), Page, default)
            .SelectMany(page => page.Runs).ToList();

    private static PlacedText Run(List<PlacedText> runs, string text) => runs.First(run => run.Text.Trim() == text);

    private static double Below(List<PlacedText> runs, string upper, string lower)
        => Run(runs, upper).Baseline - Run(runs, lower).Baseline;

    private static string Places(string cell) => string.Join('|', Runs(cell)
        .Select(run => FormattableString.Invariant($"{run.Text}@{run.X:F2},{run.Baseline:F2}")));

    [Test]
    public void AFlexContainerInACellPlacesItsItemsSideBySide()
    {
        var runs = Runs("<div style='display:flex'><div style='width:40pt'>A</div><div style='flex:1'>B<br>B2</div></div>after");
        Assert.That(Run(runs, "B").X - Run(runs, "A").X, Is.EqualTo(40).Within(1e-9));
        Assert.That(Below(runs, "A", "B"), Is.Zero.Within(1e-9));
        Assert.That(Below(runs, "A", "after"), Is.EqualTo(40).Within(1e-9));
    }

    [Test]
    public void AGridContainerInACellPlacesItsItemsInTracks()
    {
        var runs = Runs("<div style='display:grid;grid-template-columns:1fr 1fr'><div>A</div><div>B</div><div>C</div></div>");
        Assert.That(Run(runs, "B").X - Run(runs, "A").X, Is.EqualTo(100).Within(1e-9));
        Assert.That(Below(runs, "A", "C"), Is.EqualTo(20).Within(1e-9));
    }

    [Test]
    public void AnInlineFlexContainerInACellStandsOnTheLine()
    {
        var runs = Runs("<span style='display:inline-flex'><span style='width:30pt'>A</span><span>B</span></span> after");
        Assert.That(Run(runs, "B").X - Run(runs, "A").X, Is.EqualTo(30).Within(1e-9));
        Assert.That(Below(runs, "A", "after"), Is.Zero.Within(1e-9));
    }

    [TestCase("height:50pt", 50)]
    [TestCase("min-height:50pt", 50)]
    [TestCase("min-height:5pt", 20)]
    public void ABoxInACellTakesAHeight(string height, double next)
        => Assert.That(Below(Runs("<div style='" + height + "'>A</div>after"), "A", "after"), Is.EqualTo(next).Within(1e-9));

    // A paragraph in a block of the cell has a box of its own, so its em margins are margins like any other.
    [Test]
    public void AParagraphInABlockOfACellTakesMarginsInEm()
        => Assert.That(Places("<div><p style='margin:0 0 2em'>A</p><p style='margin:1.5em 0 0'>B</p></div>after"),
            Is.EqualTo(Places("<div><p style='margin:0 0 20pt'>A</p><p style='margin:15pt 0 0'>B</p></div>after")));

    [TestCase("<table><tr><td style='display:flex'>A</td></tr></table>", "FPDF1201")]
    [TestCase("<table><tr style='display:flex'><td>A</td></tr></table>", "FPDF1201")]
    [TestCase("<table><tr><td><p style='margin-bottom:1em'>A</p></td></tr></table>", "FPDF1201")]
    [TestCase("<table><tr><td><div style='height:50%'>A</div></td></tr></table>", "FPDF1201")]
    [TestCase("<table><tr><td><p style='height:30pt'>A</p></td></tr></table>", "FPDF1201")]
    public void WhatACellStillCannotLayOutIsRefused(string html, string code)
        => Assert.That(Assert.Throws<FactsPdfException>(() => TextLayout.Layout(HtmlDocumentReader.ReadTree(html, Page, default), Page, default))!.Code,
            Is.EqualTo(code));
}
