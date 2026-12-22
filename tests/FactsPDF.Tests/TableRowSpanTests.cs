using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Cells with rowspan: grid placement, row heights, collapsed borders and page breaks. The expected
/// geometry was measured in Chrome's layout and print output.</summary>
[TestFixture]
public sealed class TableRowSpanTests
{
    // Content box 200pt x 100pt; every line is 10pt high.
    private static readonly PdfOptions Page = new() { PageWidth = 220, PageHeight = 120, Margin = 10 };

    private const string Style = "<style>body{margin:0}table{width:200pt;border-spacing:0;font-size:8pt;line-height:10pt}" +
        "td{padding:0;border:0;background-color:#dce9f4}</style>";

    private static List<LayoutPage> Layout(string rows, string css = "")
        => TableLayoutTests.Layout(Style + "<style>" + css + "</style><table><colgroup><col style='width:100pt'><col style='width:100pt'></colgroup>"
            + (rows.StartsWith("<t", StringComparison.Ordinal) && !rows.StartsWith("<tr", StringComparison.Ordinal) ? rows : "<tbody>" + rows + "</tbody>") + "</table>", Page);

    private static string Lines(string name, int count) => string.Join("<br>", Enumerable.Range(0, count).Select(i => name + i));
    private static string Rows(int count, int from = 0) => string.Concat(Enumerable.Range(from, count).Select(i => $"<tr><td>R{i}</td></tr>"));

    // A cell's box as (left, top, width, height) inside the content box.
    private static (double, double, double, double)[] Boxes(LayoutPage page)
        => page.PaintBoxes.Select(b => (Math.Round(b.X - 10, 3), Math.Round(b.Top - 10, 3), Math.Round(b.Width, 3), Math.Round(b.Height, 3))).ToArray();

    // The line of 10pt a text stands in, counted from the top of the page's content box; .5 is half a line lower. Compare two of them: the first line is not exactly 0.
    private static double Line(LayoutPage page, string text)
    {
        var first = 110 - (10 + 8 * .8) + 0d;
        var run = page.Runs.Single(r => r.Text == text);
        return Math.Round((first - run.Baseline) / 10 * 2, MidpointRounding.AwayFromZero) / 2;
    }

    private static string[] Texts(LayoutPage page) => page.Runs.Select(r => r.Text).ToArray();

    [Test]
    public void LaterCellsTakeTheFreeColumnsAndTheCellCoversItsRows()
    {
        var page = Layout("<tr><td rowspan='2'>P</td><td>A</td></tr><tr><td>B</td></tr><tr><td>C</td><td>D</td></tr>").Single();
        Assert.That(Boxes(page), Is.EqualTo(new[]
        {
            (0d, 0d, 100d, 20d), (100d, 0d, 100d, 10d), (100d, 10d, 100d, 10d), (0d, 20d, 100d, 10d), (100d, 20d, 100d, 10d)
        }));
        Assert.That(Line(page, "P") - Line(page, "A"), Is.EqualTo(.5), "The user-agent middle centres the cell over both rows.");
    }

    [TestCase("0", 30)][TestCase("9", 30)][TestCase(" +2 rows", 20)][TestCase("-1", 10)][TestCase("x", 10)][TestCase("", 10)]
    public void TheValueFollowsHtmlAndEndsWithTheRowGroup(string value, double height)
    {
        // Later rows are padded with empty cells where the cell does not reach.
        var page = Layout($"<tbody><tr><td rowspan='{value}'>P</td><td>A</td></tr><tr><td>B</td></tr><tr><td>C</td></tr></tbody><tbody><tr><td>x</td><td>y</td></tr></tbody>").Single();
        Assert.That(Boxes(page)[0], Is.EqualTo((0d, 0d, 100d, height)));
        Assert.That(page.Runs.Single(r => r.Text == "x").X, Is.EqualTo(10).Within(.001));
    }

    // Rows of 10pt and 20pt under a cell of 60pt: 30pt to share.
    [TestCase("", "", 20)]
    [TestCase("height:10pt", "", 10)]
    [TestCase("", "height:20pt", 40)]
    [TestCase("height:10pt", "height:20pt", 20)]
    public void RowsShareTheMissingHeightAsInChrome(string first, string second, double firstHeight)
    {
        var page = Layout($"<tr style='{first}'><td rowspan='2'>{Lines("P", 6)}</td><td>A</td></tr><tr style='{second}'><td>B<br>C</td></tr>").Single();
        Assert.That(Boxes(page).Select(b => b.Item4), Is.EqualTo(new[] { 60, firstHeight, 60 - firstHeight }));
    }

    [Test]
    public void ARowWhereAnotherSpanningCellStartsTakesTheMissingHeight()
    {
        var page = Layout($"<tr><td rowspan='3'>{Lines("P", 6)}</td><td>A</td></tr><tr><td rowspan='2'>B</td></tr><tr></tr>").Single();
        Assert.That(Boxes(page).Select(b => b.Item4), Is.EqualTo(new[] { 60d, 10d, 50d }));
    }

    [Test]
    public void EmptyRowsLeaveTheHeightToTheLast()
    {
        var page = Layout("<tr><td rowspan='2'>P<br>Q</td><td rowspan='2'>A</td></tr><tr></tr><tr><td>C</td><td>D</td></tr>").Single();
        Assert.That(Boxes(page).Select(b => (b.Item2, b.Item4)), Is.EqualTo(new[] { (0d, 20d), (0d, 20d), (20d, 10d), (20d, 10d) }));
    }

    [TestCase("<tr><td>A</td><td rowspan='2'>B</td></tr><tr><td colspan='2'>C</td></tr>")]
    [TestCase("<tr><td rowspan='2'>A</td><td>B</td></tr><tr><td>C</td><td>D</td></tr>")]
    public void ACellWithoutFreeColumnsFails(string rows)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Layout(rows))!.Code, Is.EqualTo("FPDF1101"));

    [Test]
    public void NoCollapsedLineCrossesTheCell()
    {
        var page = Layout("<tr style='border-bottom:4pt solid #f00'><td rowspan='2'>P</td><td>A</td></tr><tr><td>B</td></tr>",
            "table{border-collapse:collapse}").Single();
        var red = page.PaintBoxes.Where(b => b.Height > 3 && b.Height < 5).ToArray();
        Assert.That(red, Is.Not.Empty);
        Assert.That(red.Min(b => b.X), Is.GreaterThan(100), "The row's border shows only beside the spanning cell.");
    }

    [Test]
    public void ACutCellFillsThePageAndContinuesAtItsTop()
    {
        var pages = Layout($"<tr><td rowspan='14' style='vertical-align:bottom'>{Lines("P", 12)}</td><td>R0</td></tr>{Rows(13, 1)}");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Boxes(pages[0])[0], Is.EqualTo((0d, 0d, 100d, 100d)));
        Assert.That(Boxes(pages[1])[0], Is.EqualTo((0d, 0d, 100d, 40d)));
        Assert.That(Texts(pages[0]).Count(t => t[0] == 'P'), Is.EqualTo(10));
        Assert.That(Texts(pages[1]).Where(t => t[0] == 'P'), Is.EqualTo(new[] { "P10", "P11" }));
        Assert.That(Line(pages[0], "P0"), Is.EqualTo(Line(pages[0], "R0")));
        Assert.That(Line(pages[1], "P10"), Is.EqualTo(Line(pages[1], "R10")));
    }

    [Test]
    public void AnUncutCellKeepsItsAlignmentInALongTable()
    {
        var pages = Layout(string.Concat(Enumerable.Range(0, 8).Select(i => $"<tr><td rowspan='2'>P{i}</td><td>A{i}</td></tr><tr><td>B{i}</td></tr>")));
        Assert.That(pages, Has.Count.EqualTo(2));
        foreach (var (page, index) in new[] { (pages[0], 1), (pages[1], 6) })
            Assert.That(Line(page, "P" + index) - Line(page, "A" + index), Is.EqualTo(.5));
    }

    [TestCase("", 9)][TestCase("break-inside:avoid", 8)]
    public void AvoidMovesTheBreakAboveTheCell(string css, int rowsOnFirstPage)
    {
        // Rows R0-R7 fill 80pt; the cell with three rows starts in the ninth and only two of them fit.
        var single = string.Concat(Enumerable.Range(0, 8).Select(i => $"<tr><td>S{i}</td><td>R{i}</td></tr>"));
        var pages = Layout(single + $"<tr><td rowspan='3' style='{css}'>P</td><td>A</td></tr><tr><td>B</td></tr><tr><td>C</td></tr>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Texts(pages[0]).Contains("P"), Is.EqualTo(rowsOnFirstPage > 8));
        Assert.That(Texts(pages[1]).Contains("C"), Is.True);
    }

    [Test]
    public void ARepeatedHeaderKeepsItsSpanningCellWhole()
    {
        var pages = Layout("<thead><tr><td rowspan='2'>H</td><td>K</td></tr><tr><td>J</td></tr></thead><tbody>" +
            $"<tr><td rowspan='12'>P</td><td>R0</td></tr>{Rows(11, 1)}</tbody>");
        Assert.That(pages, Has.Count.EqualTo(2));
        foreach (var page in pages)
        {
            Assert.That(Boxes(page)[0], Is.EqualTo((0d, 0d, 100d, 20d)));
            Assert.That(Line(page, "H") - Line(page, "K"), Is.EqualTo(.5));
        }
        Assert.That(Boxes(pages[1]), Does.Contain((0d, 20d, 100d, 40d)));
    }

    [Test]
    public void SpacingInsideTheCellStaysAfterTheBreak()
    {
        var pages = Layout($"<tr><td rowspan='10'>P</td><td>R0</td></tr>{Rows(9, 1)}", "table{border-spacing:0 6pt}");
        Assert.That(pages, Has.Count.EqualTo(2));
        // The cell goes on from the top edge; the row beside it keeps the spacing above it.
        Assert.That(Boxes(pages[1]).Take(2).Select(b => b.Item2), Is.EqualTo(new[] { 0d, 6d }));
    }

    [Test]
    public void AForcedBreakInsideTheCellLeavesItsBoxAndDropsTheSpacing()
    {
        var pages = Layout("<tr><td rowspan='3'>P</td><td>R0</td></tr><tr style='break-before:page'><td>R1</td></tr><tr><td>R2</td></tr>",
            "table{border-spacing:0 6pt}");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Boxes(pages[0]).Select(b => (b.Item2, b.Item4)), Is.EqualTo(new[] { (6d, 42d), (6d, 10d) }));
        Assert.That(pages[0].Runs.Single(r => r.Text == "R0").Baseline - pages[0].Runs.Single(r => r.Text == "P").Baseline,
            Is.EqualTo(16).Within(.001), "The cell stays centred.");
        Assert.That(Boxes(pages[1]).Select(b => (b.Item2, b.Item4)), Is.EqualTo(new[] { (0d, 10d), (16d, 10d) }));
    }

    [TestCase("")][TestCase("border-collapse:collapse")]
    public void TheRestOfACutCellMakesItsLastRowTallerInsteadOfOverprinting(string css)
    {
        // Lines of 30pt: three fit on the page and 10pt stay empty, which the last row makes up for.
        var pages = Layout($"<tr><td rowspan='6' style='line-height:30pt'>{Lines("P", 5)}</td><td>R0</td></tr>{Rows(5, 1)}<tr><td>x</td><td>y</td></tr>",
            "table{" + css + "}");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Texts(pages[1]), Does.Contain("P3").And.Contain("P4"));
        Assert.That(Boxes(pages[1])[0], Is.EqualTo((0d, 0d, 100d, 60d)));
        Assert.That(Boxes(pages[1]).Where(b => b.Item2 < 60).Max(b => b.Item2 + b.Item4), Is.EqualTo(60));
        Assert.That(Boxes(pages[1]), Does.Contain((0d, 60d, 100d, 10d)));
    }

    // Text of the cell beside the free space, the start of a row Chrome would split there, and neither.
    [TestCase(8, "R1<br>R2<br>R3", 90)]
    [TestCase(1, "R1<br>R2<br>R3<br>R4", 90)]
    [TestCase(1, "R1<br>R2", 80, 7)]
    public void ARepeatedFooterStaysClearOfACutCell(int lines, string next, double footerTop, int rowsAbove = 6)
    {
        var above = string.Concat(Enumerable.Range(0, rowsAbove).Select(i => $"<tr><td>S{i}</td><td>T{i}</td></tr>"));
        var pages = Layout("<tbody>" + above + $"<tr><td rowspan='3' style='vertical-align:top'>{Lines("P", lines)}</td><td>R0</td></tr><tr><td>{next}</td></tr>{Rows(1, 9)}</tbody>"
            + "<tfoot><tr><td>F</td><td>G</td></tr></tfoot>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Boxes(pages[0]), Does.Contain((0d, footerTop, 100d, 10d)));
        Assert.That(Texts(pages[1]), Does.Contain("F"));
    }

    [Test]
    public void ARepeatedFooterStaysClearOfACentredCellAtAForcedBreak()
    {
        // The cell's line is centred in 50pt, where the footer would follow the two rows of 20pt.
        var pages = Layout($"<tbody><tr><td rowspan='5'>P</td><td>R0</td></tr><tr><td>R1</td></tr><tr style='break-before:page'><td>R2</td></tr>{Rows(2, 3)}</tbody>"
            + "<tfoot><tr><td>F</td><td>G</td></tr></tfoot>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Boxes(pages[0]), Does.Contain((0d, 90d, 100d, 10d)));
    }

    [Test]
    public void AForcedBreakInAShortTableWithABorderKeepsEveryCellBox()
    {
        var pages = Layout("<tr><td>A</td><td>B</td></tr><tr style='break-before:page'><td>C</td><td>D</td></tr>", "table{border:2pt solid #f00}");
        Assert.That(pages.Select(p => p.PaintBoxes.Count), Is.EqualTo(new[] { 3, 3 }), "The table's box and two cells.");
    }

    [Test]
    public void AListMovesToTheNextPageWithItsRows()
    {
        var single = string.Concat(Enumerable.Range(0, 8).Select(i => $"<tr><td>S{i}</td><td>R{i}</td></tr>"));
        var pages = Layout(single + "<tr><td rowspan='3'><ul style='margin:0'><li>a</li><li>b</li><li>c</li></ul></td><td>A</td></tr><tr><td>B</td></tr><tr><td>C</td></tr>");
        Assert.That(Texts(pages[1]), Is.EquivalentTo(new[] { "a", "b", "c", "A", "B", "C" }));
        Assert.That(pages[0].Discs, Is.Empty);
        Assert.That(pages[1].Discs, Has.Count.EqualTo(3));
    }

    [Test]
    public void AListLongerThanAPageFails()
        => Assert.That(Assert.Throws<FactsPdfException>(() => Layout("<tr><td rowspan='12'><ul>" + string.Concat(Enumerable.Repeat("<li>a</li>", 12))
            + $"</ul></td><td>A</td></tr>{Rows(11)}"))!.Code, Is.EqualTo("FPDF1302"));
}
