using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Tables as templates really write them: a table directly in a row of another, rows without cells and
/// percentage padding. Every expected position is Chrome's (the fixture font's A and B are 6pt wide at 10pt).</summary>
[TestFixture]
public sealed class TableRowRecoveryTests
{
    private const string Reset = "<style>table{border-spacing:0;font-size:10pt;line-height:10pt}td,th{padding:0;background:#cde}</style>";

    private static LayoutPage Page(string html) => TableLayoutTests.Layout(Reset + html).Single();

    private static (string Text, double X, double Down)[] Texts(LayoutPage page)
        => [.. page.Runs.Select(run => (run.Text, Math.Round(run.X - page.Runs[0].X, 2), Math.Round(page.Runs[0].Baseline - run.Baseline, 2)))];

    private static double[] Heights(LayoutPage page)
        => [.. page.PaintBoxes.Select(box => Math.Round(box.Height, 2))];

    [TestCase("<table><tr><td>A</td></tr><tr><table><tr><td>B</td></tr></table></tr></table>", TestName = "In a row")]
    [TestCase("<table><tr><td>A</td><table><tr><td>B</td></tr></table></tr></table>", TestName = "After a cell of a row")]
    [TestCase("<table><tbody><tr><td>A</td></tr><table><tr><td>B</td></tr></table></tbody></table>", TestName = "In a row group")]
    [TestCase("<table><tbody><tr><td>A</td></tr></tbody><table><tr><td>B</td></tr></table></table>", TestName = "In a table")]
    public void ATableDirectlyInATableClosesItAndFollowsIt(string html)
        => Assert.That(Texts(Page(html)), Is.EqualTo(Texts(Page(
            "<table><tr><td>A</td></tr></table><table><tr><td>B</td></tr></table>"))));

    [Test]
    public void ATableClosedInsideACellLeavesTheCellOpen()
    {
        var page = Page("<table><tr><td><table><tr><td>A</td></tr><tr><table><tr><td>B</td></tr></table></td><td>AB</td></tr></table>");
        Assert.That(page.Runs.Select(run => run.Text), Is.EqualTo(new[] { "A", "B", "AB" }));
        Assert.That(page.Runs[2].X, Is.GreaterThan(page.Runs[1].X));
    }

    [TestCase("<tr></tr><tr><td>A</td></tr><tr><td>B</td></tr>", TestName = "First")]
    [TestCase("<tr><td>A</td></tr><tr style='background:red'></tr><tr></tr><tr><td>B</td></tr>", TestName = "Between, with a background")]
    [TestCase("<tr><td>A</td></tr><tr><td>B</td></tr><tr> </tr>", TestName = "Last")]
    [TestCase("<thead><tr></tr></thead><tr><td>A</td></tr><tr><td>B</td></tr>", TestName = "In a header")]
    public void ARowWithoutCellsTakesNoRoomWithoutBorderSpacing(string rows)
    {
        foreach (var style in new[] { "", "border-collapse:collapse" })
        {
            var page = Page($"<table style='{style}'>{rows}</table>");
            Assert.That(Texts(page), Is.EqualTo(new[] { ("A", 0d, 0d), ("B", 0d, 10d) }), style);
            Assert.That(Heights(page), Is.EqualTo(new[] { 10d, 10d }), style);
        }
    }

    [TestCase("", 16)]
    [TestCase("height:20pt;background:red", 36)]
    public void ARowWithoutCellsKeepsItsHeightAndTheSpacingAfterIt(string row, double down)
    {
        var page = Page($"<table style='border-spacing:3pt'><tr><td>A</td></tr><tr style='{row}'></tr><tr><td>B</td></tr></table>");
        Assert.That(Texts(page), Is.EqualTo(new[] { ("A", 0d, 0d), ("B", 0d, down) }));
        Assert.That(page.PaintBoxes, Has.Count.EqualTo(2), "The row paints nothing.");
    }

    [TestCase("<table style='border-collapse:collapse'><tr style='border:1pt solid'></tr><tr><td>A</td></tr></table>")]
    [TestCase("<table style='border-spacing:2pt'><thead><tr></tr></thead><tr><td>A</td></tr></table>")]
    [TestCase("<table style='height:50pt'><tr></tr></table>")]
    public void ARowWithoutCellsThatWouldPrintDifferentlyIsRefused(string html)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Page(html))!.Code, Is.EqualTo("FPDF1101"));

    // Between two rows the grid lines on both sides of the row coincide; at an edge of the table its line takes only
    // the table's border, so the half of the cell's border outside the grid is not counted.
    [TestCase("<tr></tr>", "<tr></tr>", 0, 0, 13, TestName = "Around the rows")]
    [TestCase("", "", 1.5, 1.5, 13, TestName = "None")]
    public void ARowWithoutCellsAtTheEdgeOfCollapsedBordersLeavesOnlyTheTablesBorder(string before, string after, double above, double below, double rows)
    {
        var page = Page($"<style>td{{border:3pt solid}}table{{border-collapse:collapse}}</style><p style='margin:0;font-size:10pt;line-height:10pt'>A</p><table>{before}<tr><td>A</td></tr><tr></tr><tr><td>B</td></tr>{after}</table><p style='margin:0;font-size:10pt;line-height:10pt'>B</p>");
        var texts = Texts(page);
        Assert.That(texts[2].Down - texts[1].Down, Is.EqualTo(rows).Within(0.001));
        Assert.That(texts[1].Down - texts[0].Down, Is.EqualTo(above + texts[3].Down - texts[2].Down - below).Within(0.001));
        Assert.That(page.PaintBoxes, Is.Not.Empty);
    }

    [Test]
    public void ARightToLeftLineWiderThanItsBlockStartsAtTheRight()
    {
        foreach (var align in new[] { "start", "center", "left" })
        {
            var page = Page($"<div dir='rtl' style='font-size:10pt;width:10pt;margin-left:50pt;text-align:{align};background:#cde'>AAAAA</div>");
            // Five 6pt letters in 10pt: 20pt of them lie to the left of the box.
            Assert.That(page.Runs.Min(run => run.X) - page.PaintBoxes[0].X, Is.EqualTo(-20).Within(LayoutUnit.Points), align);
        }
    }

    [TestCase("width:200pt")]
    [TestCase("width:200pt;table-layout:fixed")]
    public void PercentagePaddingIsAShareOfTheWholeTableAndDoesNotWidenItsColumn(string style)
    {
        var page = Page($"<table style='{style}'><tr><td style='padding:10%;width:50pt'>A</td><td>B</td></tr></table>");
        Assert.That(page.PaintBoxes.Select(box => box.Width), Is.EqualTo(new[] { 50d, 150d }).Within(LayoutUnit.Points));
        Assert.That(page.PaintBoxes[0].Height, Is.EqualTo(50).Within(LayoutUnit.Points), "20pt above and below the line");
        Assert.That(page.Runs[0].X - page.PaintBoxes[0].X, Is.EqualTo(20).Within(LayoutUnit.Points));
    }

    [Test]
    public void OnlyTheVerticalPercentagePaddingCountsTheSpacingAroundTheColumns()
    {
        var page = Page("<table style='width:200pt;border-spacing:10pt'><tr><td style='padding:10%'>A</td><td>B</td></tr></table>");
        Assert.That(page.Runs[0].X - page.PaintBoxes[0].X, Is.EqualTo(18).Within(0.1), "20pt would count the outer spacing too");
        Assert.That(page.PaintBoxes[0].Height, Is.EqualTo(50).Within(LayoutUnit.Points));
    }

    [Test]
    public void PercentagePaddingWithExplicitColumnsIsAShareOfTheTableToo()
    {
        var page = Page("<table><colgroup><col style='width:60pt'><col style='width:140pt'></colgroup><tr><td style='padding-left:10%'>A</td><td>B</td></tr></table>");
        Assert.That(page.Runs[0].X - page.PaintBoxes[0].X, Is.EqualTo(20).Within(LayoutUnit.Points));
    }
}
