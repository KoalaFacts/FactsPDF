using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// A table's horizontal margins place its box in the containing block as Chrome places it: a fixed margin
/// narrows the room the table lays out in, and an auto margin takes the room its used width leaves (all
/// of it on one side, or half on each). The page is 400pt wide without margins.
/// </summary>
[TestFixture]
public sealed class TableHorizontalMarginTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 400, PageHeight = 300, Margin = 0, Tagged = false };
    private const string Css = "<style>body{margin:0}table{border-spacing:0}td{padding:0;border:1pt solid #000}</style>";
    private const string Rows = "<tr><td>Total</td></tr>";

    // The left edge and width of the first cell's border box.
    private static (double X, double Width) Cell(string html, PdfOptions? options = null)
    {
        options ??= Page;
        var page = TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + html, options, CancellationToken.None), options, CancellationToken.None)[0];
        var box = page.PaintBoxes.First(b => b.Style.BorderLeft.EffectiveWidth > 0);
        return (box.X, box.Width);
    }

    private static string Table(string style, string rows = Rows) => $"<table style='{style}'>{rows}</table>";

    [TestCase("width:100pt;margin-left:auto", 300)]
    [TestCase("width:100pt;margin-left:auto;margin-right:auto", 150)]
    [TestCase("width:100pt;margin:0 auto", 150)]
    [TestCase("width:100pt;margin-right:auto", 0)]
    [TestCase("width:100pt;margin-left:auto;margin-right:30pt", 270)]
    [TestCase("width:100pt;margin-left:30pt;margin-right:auto", 30)]
    [TestCase("width:100pt;margin-left:40pt", 40)]
    [TestCase("width:100pt;margin-left:10%", 40)]
    [TestCase("width:25%;margin-left:auto", 300)]
    [TestCase("width:100%;margin:0 auto", 0)]
    [TestCase("width:100pt;margin-left:auto;border-collapse:collapse", 300)]
    [TestCase("width:50%;margin-left:10%;margin-right:auto", 40)]
    [TestCase("width:50%;margin-left:auto;margin-right:10%", 160)]
    public void TheTableStartsWhereItsMarginsPutIt(string style, double x)
        => Assert.That(Cell(Table(style)).X, Is.EqualTo(x).Within(0.001), style);

    [Test]
    public void AnAutoMarginUsesTheShrunkWidthOfAnAutoWidthTable()
    {
        var plain = Cell(Table("margin:0"));
        var right = Cell(Table("margin-left:auto"));
        var centred = Cell(Table("margin:0 auto"));
        Assert.That(plain.Width, Is.LessThan(200));
        Assert.That(right.Width, Is.EqualTo(plain.Width).Within(0.001));
        Assert.That(right.X, Is.EqualTo(400 - plain.Width).Within(0.001));
        Assert.That(centred.X, Is.EqualTo((400 - plain.Width) / 2).Within(0.001));
    }

    [Test]
    public void FixedMarginsNarrowTheRoomAFullWidthTableFills()
    {
        // width:auto with a wide cell: the table fills what the margins leave, as a block does.
        var wide = "<tr><td>" + string.Join(' ', Enumerable.Repeat("Quarterly revenue", 12)) + "</td></tr>";
        var cell = Cell(Table("margin-left:40pt;margin-right:25pt", wide));
        Assert.That(cell.X, Is.EqualTo(40).Within(0.001));
        Assert.That(cell.Width, Is.EqualTo(400 - 40 - 25).Within(0.001));
    }

    [Test]
    public void TheMarginsResolveInThePanelThatHoldsTheTable()
    {
        var cell = Cell("<div style='width:200pt;padding:0 10pt;margin-left:50pt'>" + Table("width:80pt;margin-left:auto") + "</div>");
        Assert.That(cell.X, Is.EqualTo(50 + 10 + 200 - 80).Within(0.001));
    }

    // The panel is 200pt wide from 50pt on, and the page has 150pt more on its right. The one cell is as wide as the table.
    [TestCase("width:50%;margin-left:20pt", 70, 100)]
    [TestCase("width:calc(40% + 30pt);margin-left:60%", 170, 110)] // 30pt past the panel
    [TestCase("width:100%;margin:0 10pt", 60, 200)]
    [TestCase("width:110%;margin:0 auto", 50, 220)]
    [TestCase("width:110%;margin-left:5pt;table-layout:fixed", 55, 220)]
    [TestCase("width:300pt;margin-left:50pt", 100, 300)] // up to the edge of the page
    [TestCase("min-width:60%;margin-left:20pt", 70, 120)]
    public void PercentagesResolveInThePanelAndASetWidthMayOverflowIt(string style, double x, double width)
        => Assert.That(Cell("<div style='width:200pt;margin-left:50pt'>" + Table(style) + "</div>"), Is.EqualTo((x, width)));

    [Test]
    public void AMaximumWidthPercentageIgnoresTheMargins()
    {
        var rows = "<tr><td>" + string.Join(' ', Enumerable.Repeat("Quarterly revenue", 12)) + "</td></tr>";
        Assert.That(Cell(Table("max-width:50%;margin-right:20pt", rows)), Is.EqualTo((0d, 200d)));
    }

    [Test]
    public void ANestedTableIsPlacedInItsCell()
    {
        var html = "<table style='width:400pt'><colgroup><col style='width:100pt'><col style='width:300pt'></colgroup><tr><td style='border:0'>A</td><td style='border:0'>"
            + "<table style='width:60pt;margin-left:auto'><tr><td style='border:2pt solid #000'>B</td></tr></table></td></tr></table>";
        var options = Page;
        var page = TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + html, options, CancellationToken.None), options, CancellationToken.None)[0];
        // The nested table is 60pt wide at the right edge of the second column; its text starts inside the
        // border, which Chrome snaps from 2pt to 2 device pixels (1.5pt).
        Assert.That(page.Runs.Single(r => r.Text == "B").X, Is.EqualTo(400 - 60 + 1.5).Within(0.001));
    }

    [Test]
    public void ALaterZeroMarginReplacesAnAutoMargin()
    {
        Assert.That(Cell("<style>table{margin:0 auto}table{margin-left:0}</style>" + Table("width:100pt")).X, Is.EqualTo(0).Within(0.001));
        Assert.That(Cell("<style>table{margin-left:0}table{margin:0 auto}</style>" + Table("width:100pt")).X, Is.EqualTo(150).Within(0.001));
    }

    // Still refused: an inline-table is an inline-level box, a flex or grid container places its items itself,
    // and a table may not run past the page area.
    [TestCase("<table style='width:90%;margin-left:20%'><tr><td>T</td></tr></table>", "FPDF1302")]
    [TestCase("<table style='display:inline-table;margin-left:20pt'><tr><td>T</td></tr></table>", "FPDF1201")]
    [TestCase("<div style='display:flex'><table style='margin-left:auto'><tr><td>T</td></tr></table></div>", "FPDF1201")]
    [TestCase("<table style='margin-left:-5pt'><tr><td>T</td></tr></table>", "FPDF1202")]
    [TestCase("<table style='margin-left:300pt;margin-right:100pt'><tr><td>T</td></tr></table>", "FPDF1302")]
    public void UnsupportedTableMarginsFail(string html, string code)
        => Assert.That(Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Css + html, new MemoryStream(), Page))!.Code, Is.EqualTo(code), html);
}
