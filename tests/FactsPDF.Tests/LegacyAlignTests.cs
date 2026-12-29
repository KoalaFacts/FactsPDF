using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The align attribute and the center element place the blocks and tables inside them, not only text (Chrome's
/// text-align:-webkit-left, -webkit-center and -webkit-right). The page area is 200pt wide and starts at 20pt.
/// </summary>
[TestFixture]
public sealed class LegacyAlignTests
{
    private const string Sheet = "<style>body{margin:0}div div,.b{width:50pt;height:10pt;background:#abc}table{border-spacing:0;background:#abc}td,th{padding:0;width:50pt;height:10pt}</style>";
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 240, PageHeight = 300, Margin = 20 };

    private static double[] Boxes(string body) =>
        [.. TableLayoutTests.Layout(Sheet + body, Page).Single().PaintBoxes.Select(box => Math.Round(box.X, 3))];

    [TestCase("<center><p class=b></p></center>", 95)]
    [TestCase("<div align=center><div></div></div>", 95)]
    [TestCase("<div align=MIDDLE><div></div></div>", 95)]
    [TestCase("<div align=right><div></div></div>", 170)]
    [TestCase("<div align=left><div></div></div>", 20)]
    [TestCase("<div align=justify><div></div></div>", 20)]
    [TestCase("<div style='text-align:center'><div></div></div>", 20, TestName = "the CSS center aligns text only")]
    [TestCase("<div style='text-align:-webkit-center'><div></div></div>", 95)]
    [TestCase("<div align=right style='text-align:left'><div></div></div>", 20, TestName = "an author text-align wins")]
    [TestCase("<center><table><tr><td></table></center>", 95)]
    [TestCase("<center><p class=b style='margin-left:30pt'></p></center>", 110, TestName = "margins count as part of the box")]
    [TestCase("<center><p class=b style='margin-left:auto'></p></center>", 170, TestName = "an auto margin wins")]
    [TestCase("<center><p class=b style='width:300pt'></p></center>", 20, TestName = "a box without room stays at the left")]
    [TestCase("<div align=center dir=rtl><div></div></div>", 95)]
    [TestCase("<table align=center><tr><td></table>", 95)]
    public void ABlockIsPlacedByTheAlignmentAroundIt(string body, double x) => Assert.That(Boxes(body), Is.EqualTo(new[] { x }));

    [Test]
    public void AllDescendantsArePlacedUntilTextAlignChanges() =>
        Assert.That(Boxes("<center><section style='width:100pt;background:#eee'><p class=b></p><section style='text-align:left'><p class=b></p></section></section></center>").Order(),
            Is.EqualTo(new[] { 70d, 70d, 95d }));

    // Chrome gives a table the initial text-align in place of these keywords, so its cells start at the left again.
    [Test]
    public void ATableDoesNotPassTheAlignmentOn()
    {
        var runs = TableLayoutTests.Layout(Sheet + "<center><table><tr><td>A<th style='font-weight:400'>A</table></center>", Page).Single().Runs;
        Assert.That(runs[0].X, Is.EqualTo(70).Within(1e-6), "the cell");
        Assert.That(runs[1].X, Is.GreaterThan(130), "a header cell centres its own text");
    }

    [TestCase("<table><tr align=right><td>A</table>")]
    [TestCase("<table><tbody align=right><tr><td>A</table>")]
    [TestCase("<table><tr><td align=right>A</table>")]
    public void ARowOrRowGroupAlignsItsCells(string table)
    {
        var run = TableLayoutTests.Layout(Sheet + table, Page).Single().Runs.Single();
        Assert.That(run.X + run.Width, Is.EqualTo(70).Within(1e-6));
    }

    [TestCase("left", 20)]
    [TestCase("right", 170)]
    [TestCase("center", 95)]
    public void ARuleIsPlacedByItsAlignAttribute(string align, double x) =>
        Assert.That(Boxes($"<hr align={align} style='width:50pt;border:0;height:2pt;background:#abc'>"), Is.EqualTo(new[] { x }));

    [TestCase("left")]
    [TestCase("right")]
    public void AFloatingTableIsRefused(string align) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Boxes($"<table align={align}><tr><td></table>"))!.Code, Is.EqualTo("FPDF1103"));
}
