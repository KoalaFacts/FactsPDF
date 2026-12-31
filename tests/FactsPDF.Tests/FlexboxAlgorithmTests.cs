using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Multi-line, column and reverse flex containers, align-content, the extra alignment keywords and
/// flex fragmentation. Same geometry as <see cref="FlexLayoutTests"/>: built-in Courier advances
/// 7.2pt per glyph at 12pt with a 14.4pt line, the page content box is 260pt wide from x=20 and
/// 460pt tall from y=20, and a first line's baseline sits 10.8pt below its top.
/// </summary>
[TestFixture]
public sealed class FlexboxAlgorithmTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 500, Margin = 20 };
    private const double FirstBaseline = 500 - 20 - 10.8;
    private const string Reset = "<style>html,body{margin:0}p{margin:0 0 8pt}ul,ol{margin:0;padding:0}</style>";
    private const string Half = "style='width:150pt'";

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        var settings = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, settings, default), settings, default);
    }

    private static PlacedText Run(List<LayoutPage> pages, string text, int page = 0)
        => pages[page].Runs.Single(run => run.Text == text);

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Reset + html, output, Page);
        return output.ToArray();
    }

    private static void Fails(string html, string code)
    {
        using var output = new MemoryStream();
        output.Write("keep"u8);
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Reset + html, output, Page));
        Assert.That(error!.Code, Is.EqualTo(code), error.Message);
        Assert.That(Encoding.ASCII.GetString(output.ToArray()), Is.EqualTo("keep"));
    }

    // AA and B in a row-reverse container leave 238.4pt free; the main start is the right edge,
    // while start and left are the writing-mode left edge.
    [TestCase("flex-start", 265.6, 258.4)]
    [TestCase("normal", 265.6, 258.4)]
    [TestCase("start", 27.2, 20)]
    [TestCase("left", 27.2, 20)]
    [TestCase("flex-end", 27.2, 20)]
    [TestCase("end", 265.6, 258.4)]
    [TestCase("right", 265.6, 258.4)]
    [TestCase("safe center", 146.4, 139.2)]
    public void RowReverseMeasuresJustifyContentFromTheRightEdge(string value, double first, double second)
    {
        var pages = Layout($"<div style='display:flex;flex-direction:row-reverse;justify-content:{value}'><div>AA</div><div>B</div></div>");
        Assert.That(Run(pages, "AA").X, Is.EqualTo(first).Within(LayoutUnit.Points));
        Assert.That(Run(pages, "B").X, Is.EqualTo(second).Within(LayoutUnit.Points));
    }

    [Test]
    public void WrapPutsAnItemThatNoLongerFitsOnTheNextLine()
    {
        var pages = Layout($"<div style='display:flex;flex-wrap:wrap'><div {Half}>A</div><div {Half}>B</div></div><p>C</p>");
        Assert.That(Run(pages, "B").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "A").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - 28.8).Within(1e-9));
    }

    // Chrome rounds a percentage down to 1/64 px before it breaks lines: at 301px, 16.666667% is
    // 3210 units and the row of a half and three sixths (19262 of 19264 units) stays whole, although
    // the percentages add up to more than 100%. 16.67% is 3211 units and the last item wraps.
    [TestCase("16.666667%", false)]
    [TestCase("16.67%", true)]
    public void PercentageItemsFitALineByChromesLayoutUnits(string sixth, bool wraps)
    {
        var item = $"style='flex:0 0 {sixth};max-width:{sixth}'";
        var pages = Layout("<div style='display:flex;flex-wrap:wrap;width:301px'><div style='flex:0 0 50%;max-width:50%'>A</div>" +
            $"<div {item}>B</div><div {item}>C</div><div {item}>D</div></div>");
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
        Assert.That(Run(pages, "D").Baseline, Is.EqualTo(wraps ? FirstBaseline - 14.4 : FirstBaseline).Within(1e-9));
    }

    [Test]
    public void NowrapShrinksTheSameItemsIntoOneLine()
    {
        // Over-correction guard: without wrap, 150pt + 150pt shrink by 20pt each into 260pt.
        var pages = Layout($"<div style='display:flex'><div {Half}>A</div><div {Half}>B</div></div>");
        Assert.That(Run(pages, "B").X, Is.EqualTo(150).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
    }

    // Two 125pt items fill 260pt exactly with a 10pt column gap; a wider gap wraps the second.
    [TestCase("10pt", 155, 0)]
    [TestCase("10.5pt", 20, 14.4)]
    public void TheColumnGapCountsWhenBreakingLines(string gap, double x, double drop)
    {
        var pages = Layout($"<div style='display:flex;flex-wrap:wrap;column-gap:{gap}'><div style='width:125pt'>A</div>" +
            "<div style='width:125pt'>B</div></div>");
        Assert.That(Run(pages, "B").X, Is.EqualTo(x).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - drop).Within(1e-9));
    }

    [Test]
    public void RowGapSeparatesFlexLines()
    {
        var pages = Layout($"<div style='display:flex;flex-wrap:wrap;row-gap:6pt'><div {Half}>A</div><div {Half}>B</div></div>");
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4 - 6).Within(1e-9));
    }

    [Test]
    public void WrapReverseStacksLinesFromTheBottom()
    {
        var pages = Layout($"<div style='display:flex;flex-wrap:wrap-reverse'><div {Half}>A</div><div {Half}>B</div></div>");
        Assert.That(Run(pages, "A").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
    }

    // Two 14.4pt lines in a 100pt container leave 71.2pt for align-content.
    [TestCase("flex-start", 0, 14.4)]
    [TestCase("start", 0, 14.4)]
    [TestCase("center", 35.6, 50)]
    [TestCase("flex-end", 71.2, 85.6)]
    [TestCase("end", 71.2, 85.6)]
    [TestCase("space-between", 0, 85.6)]
    [TestCase("space-around", 17.8, 67.8)]
    [TestCase("space-evenly", 23.733333333333, 61.866666666667)]
    [TestCase("stretch", 0, 50)]
    [TestCase("normal", 0, 50)]
    [TestCase("unsafe center", 35.6, 50)]
    public void AlignContentDistributesTheFreeCrossSpaceBetweenLines(string value, double first, double second)
    {
        var pages = Layout($"<div style='display:flex;flex-wrap:wrap;height:100pt;align-content:{value}'>" +
            $"<div {Half}>A</div><div {Half}>B</div></div>");
        Assert.That(Run(pages, "A").Baseline, Is.EqualTo(FirstBaseline - first).Within(1e-6));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - second).Within(1e-6));
    }

    [Test]
    public void StretchedLinesStretchTheirItems()
    {
        var box = Layout($"<div style='display:flex;flex-wrap:wrap;height:100pt'><div {Half}>A</div>" +
            "<div style='width:150pt;background:#eeeeee'>B</div></div>")[0].PaintBoxes.Single();
        Assert.That(box.Top, Is.EqualTo(70).Within(1e-9));
        Assert.That(box.Height, Is.EqualTo(50).Within(1e-9));
    }

    [Test]
    public void AlignContentMovesTheOnlyLineOfAMultiLineContainerButNotOfASingleLineOne()
    {
        var multi = Layout("<div style='display:flex;flex-wrap:wrap;height:100pt;align-content:center'><div>A</div></div>");
        Assert.That(Run(multi, "A").Baseline, Is.EqualTo(FirstBaseline - 42.8).Within(1e-9));
        var single = Layout("<div style='display:flex;height:100pt;align-content:center'><div>A</div></div>");
        Assert.That(Run(single, "A").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
    }

    [Test]
    public void ColumnStacksItemsAndStretchesThemToTheContainerWidth()
    {
        var pages = Layout("<div style='display:flex;flex-direction:column'><div>A</div><div style='background:#eeeeee'>B</div></div><p>C</p>");
        Assert.That(Run(pages, "A").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - 28.8).Within(1e-9));
        var box = pages[0].PaintBoxes.Single();
        Assert.That(box.X, Is.EqualTo(20).Within(1e-9));
        Assert.That(box.Width, Is.EqualTo(260).Within(1e-9));
    }

    // align-items works across the column: an unstretched item takes its fit-content width.
    [TestCase("center", 146.4)]
    [TestCase("flex-end", 272.8)]
    [TestCase("baseline", 20)]
    [TestCase("last baseline", 272.8)]
    public void ColumnAlignItemsPlacesItemsHorizontally(string value, double x)
        => Assert.That(Run(Layout($"<div style='display:flex;flex-direction:column;align-items:{value}'><div>B</div></div>"), "B").X,
            Is.EqualTo(x).Within(LayoutUnit.Points));

    [Test]
    public void SafeCenterKeepsAnOverflowingItemAtTheStart()
    {
        var unsafeCenter = Layout("<div style='display:flex;flex-direction:column;align-items:center'><div style='width:300pt'>A</div></div>");
        Assert.That(Run(unsafeCenter, "A").X, Is.EqualTo(0).Within(1e-9));
        var safeCenter = Layout("<div style='display:flex;flex-direction:column;align-items:safe center'><div style='width:300pt'>A</div></div>");
        Assert.That(Run(safeCenter, "A").X, Is.EqualTo(20).Within(1e-9));
    }

    [Test]
    public void ColumnItemMarginsDoNotCollapse()
    {
        // Over-correction guard: block flow would collapse the two 10pt margins into one.
        var pages = Layout("<div style='display:flex;flex-direction:column'><div style='margin-bottom:10pt'>A</div>" +
            "<div style='margin-top:10pt'>B</div></div>");
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4 - 20).Within(1e-9));
    }

    [Test]
    public void ColumnRowGapAlsoSurroundsAnEmptyItem()
    {
        var pages = Layout("<div style='display:flex;flex-direction:column;row-gap:10pt'><div>A</div><div></div><div>B</div></div>");
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4 - 20).Within(1e-9));
    }

    [Test]
    public void ColumnReverseStacksItemsFromTheBottom()
    {
        var pages = Layout("<div style='display:flex;flex-direction:column-reverse'><div>A</div><div>B</div></div>");
        Assert.That(Run(pages, "A").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
    }

    // Two 14.4pt items in a 100pt column leave 71.2pt for justify-content.
    [TestCase("column", "flex-end", 71.2, 85.6)]
    [TestCase("column", "space-between", 0, 85.6)]
    [TestCase("column", "left", 0, 14.4)]
    [TestCase("column-reverse", "flex-start", 85.6, 71.2)]
    [TestCase("column-reverse", "start", 14.4, 0)]
    [TestCase("column-reverse", "right", 14.4, 0)]
    public void ColumnJustifyContentUsesADefiniteHeight(string direction, string value, double first, double second)
    {
        var pages = Layout($"<div style='display:flex;flex-direction:{direction};height:100pt;justify-content:{value}'>" +
            "<div>A</div><div>B</div></div>");
        Assert.That(Run(pages, "A").Baseline, Is.EqualTo(FirstBaseline - first).Within(1e-6));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - second).Within(1e-6));
    }

    [Test]
    public void ColumnFlexGrowFillsAMinimumHeight()
    {
        var pages = Layout("<div style='display:flex;flex-direction:column;min-height:100pt'>" +
            "<div style='flex-grow:1;background:#eeeeee'>A</div><div>B</div></div>");
        Assert.That(pages[0].PaintBoxes.Single().Height, Is.EqualTo(85.6).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 85.6).Within(1e-9));
    }

    [Test]
    public void ColumnFlexGrowHasNothingToFillWithAnAutomaticHeight()
    {
        // Over-correction guard: the container is as tall as its items, so nothing grows, and a
        // flex:1 percentage basis of that automatic height counts as the content.
        var pages = Layout("<div style='display:flex;flex-direction:column'><div style='flex:1'>A</div><div>B</div></div>");
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
    }

    [Test]
    public void ColumnItemsShrinkToADefiniteHeight()
    {
        // 50pt + 50pt shrink by 20pt each into 60pt; their content (14.4pt) is the floor.
        var page = Layout("<div style='display:flex;flex-direction:column;height:60pt'>" +
            "<div style='height:50pt;background:#eeeeee'>A</div><div style='height:50pt;background:#dddddd'>B</div></div>")[0];
        var boxes = page.PaintBoxes.OrderBy(box => box.Top).ToArray();
        Assert.That(boxes[0].Height, Is.EqualTo(30).Within(1e-9));
        Assert.That(boxes[1].Top, Is.EqualTo(50).Within(1e-9));
        Assert.That(page.Runs.Single(run => run.Text == "B").Baseline, Is.EqualTo(FirstBaseline - 30).Within(1e-9));
    }

    [Test]
    public void AnOverflowHiddenItemCanShrinkBelowItsContent()
    {
        // A scroll container's automatic minimum width is zero, so the row fits instead of failing.
        var b = new string('B', 20);
        var pages = Layout($"<div style='display:flex'><div>{new string('A', 20)}</div><div style='overflow:hidden'>{b}</div></div>");
        Assert.That(Run(pages, b).X, Is.EqualTo(20 + 144).Within(1e-9));
    }

    [Test]
    public void OrderMovesPaintButKeepsTextInDocumentOrder()
    {
        var runs = Layout("<div style='display:flex'><div style='order:2'>A</div><div>B</div></div>")[0].Runs;
        Assert.That(runs.Select(run => run.Text).ToArray(), Is.EqualTo(new[] { "A", "B" }));
        Assert.That(runs[0].X, Is.EqualTo(27.2).Within(LayoutUnit.Points));
        Assert.That(runs[1].X, Is.EqualTo(20).Within(1e-9));
    }

    [Test]
    public void FlexLinesMoveToTheNextPageOneByOne()
    {
        var pages = Layout($"<div style='height:440pt'></div><div style='display:flex;flex-wrap:wrap'><div {Half}>A</div><div {Half}>B</div></div>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Run(pages, "A").Baseline, Is.EqualTo(FirstBaseline - 440).Within(1e-9));
        Assert.That(Run(pages, "B", page: 1).Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
    }

    [Test]
    public void ColumnItemsMoveToTheNextPageOneByOne()
    {
        var pages = Layout("<div style='height:440pt'></div><div style='display:flex;flex-direction:column'><div>A</div><div>B</div><div>C</div></div>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Run(pages, "A").Baseline, Is.EqualTo(FirstBaseline - 440).Within(1e-9));
        Assert.That(Run(pages, "B", page: 1).Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
        Assert.That(Run(pages, "C", page: 1).Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
    }

    // A browser would break these between lines or items in visual order, which differs from
    // document order (the reading order kept for Tagged PDF), so they fail instead of moving.
    [TestCase("flex-wrap:wrap-reverse", "<div style='width:150pt'>A</div><div style='width:150pt'>B</div>")]
    [TestCase("flex-direction:column-reverse", "<div>A</div><div>B</div><div>C</div>")]
    [TestCase("flex-wrap:wrap", "<div style='width:150pt;order:1'>A</div><div style='width:150pt'>B</div>")]
    public void ReorderedContainersThatABrowserWouldSplitFail(string flow, string items)
        => Fails($"<div style='height:440pt'></div><div style='display:flex;{flow}'>{items}</div>", "FPDF1302");

    [Test]
    public void FlexFlowSetsDirectionAndWrap()
    {
        var root = HtmlDocumentReader.ReadTree(Reset + "<div style='display:flex;flex-flow:wrap-reverse column;align-content:space-around'><div>A</div></div>", Page, default);
        var flex = ((BlockNode)root.Children[0]).BoxStyle.Flex;
        Assert.That(flex.Direction, Is.EqualTo(FlexFlowDirection.Column));
        Assert.That(flex.Wrap, Is.EqualTo(FlexWrapMode.WrapReverse));
        Assert.That(flex.AlignContent, Is.EqualTo(FlexLineAlign.SpaceAround));
    }

    [Test]
    public void AlignContentOutsideAContainerElementChangesNothing()
        => Assert.That(Pdf("<p>A <span style='align-content:center'>B</span></p><table><tr><td style='align-content:end'>C</td></tr></table>"),
            Is.EqualTo(Pdf("<p>A <span>B</span></p><table><tr><td>C</td></tr></table>")));
}
