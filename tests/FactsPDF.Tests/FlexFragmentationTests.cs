using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Flex rows split between pages and flex lines that overflow their container, as Chrome prints
/// them (the C16 reference pack: fx-row-split-page, fx-justify-*-overflow, fx-shrink-overflow,
/// fx-align-center-overflow). The built-in Courier font advances 7.2pt per glyph at 12pt with a
/// 14.4pt line whose baseline sits 10.8pt below its top.
/// </summary>
[TestFixture]
public sealed class FlexFragmentationTests
{
    private static readonly PdfOptions Tall = new() { PageWidth = 300, PageHeight = 500, Margin = 20 };
    // A content box 260pt wide and 160pt high.
    private static readonly PdfOptions Short = new() { PageWidth = 300, PageHeight = 200, Margin = 20 };
    private const string Reset = "<style>html,body{margin:0}p{margin:0}</style>";

    private static List<LayoutPage> Layout(string html, PdfOptions options)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, options, default), options, default);

    private static void Fails(string html, string code, PdfOptions options)
    {
        using var output = new MemoryStream();
        output.Write("keep"u8);
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Reset + html, output, options));
        Assert.That(error!.Code, Is.EqualTo(code), error.Message);
        Assert.That(Encoding.ASCII.GetString(output.ToArray()), Is.EqualTo("keep"));
    }

    private static string Lines(string text, int count) => string.Join("<br>", Enumerable.Repeat(text, count));

    [Test]
    public void ASplitRowFillsThePageAndStretchedBoxesReachEachSliceEnd()
    {
        // 60pt are left below the 100pt block: four of A's eight lines fit, the rest continue at
        // the top of page 2. The one-line-short B item is stretched, so its box fills the 60pt
        // slice and continues to the end of the row on page 2 (Chrome: fx-row-split-page).
        var pages = Layout("<div style='height:100pt'></div><div style='display:flex'>"
            + $"<div style='width:100pt;background:#eeeeee'>{Lines("A", 8)}</div>"
            + $"<div style='background:#dddddd'>{Lines("B", 2)}</div></div>", Short);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Count(run => run.Text == "A"), Is.EqualTo(4));
        Assert.That(pages[1].Runs.Count(run => run.Text == "A"), Is.EqualTo(4));
        Assert.That(pages[1].Runs.First(run => run.Text == "A").Baseline, Is.EqualTo(200 - 20 - 10.8).Within(1e-9));
        Assert.That(pages[0].Runs.Count(run => run.Text == "B"), Is.EqualTo(2));

        var first = pages[0].PaintBoxes.OrderBy(box => box.X).ToList();
        Assert.That(first, Has.Count.EqualTo(2));
        foreach (var box in first)
        {
            Assert.That(box.Top, Is.EqualTo(120).Within(1e-9));
            Assert.That(box.Height, Is.EqualTo(60).Within(1e-9));
            Assert.That(box.IsLastFragment, Is.False);
        }
        Assert.That(first[1].X, Is.EqualTo(120).Within(1e-9));
        var second = pages[1].PaintBoxes.OrderBy(box => box.X).ToList();
        Assert.That(second, Has.Count.EqualTo(2));
        foreach (var box in second)
        {
            Assert.That(box.Top, Is.EqualTo(20).Within(1e-9));
            Assert.That(box.Height, Is.EqualTo(57.6).Within(1e-9));
            Assert.That(box.IsFirstFragment, Is.False);
        }
    }

    [Test]
    public void AStartAlignedItemIsNotExtendedInASplitRow()
    {
        var pages = Layout("<div style='height:100pt'></div><div style='display:flex;align-items:flex-start'>"
            + $"<div style='width:100pt'>{Lines("A", 8)}</div><div style='background:#dddddd'>{Lines("B", 2)}</div></div>", Short);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].PaintBoxes.Single().Height, Is.EqualTo(28.8).Within(1e-9));
        Assert.That(pages[1].PaintBoxes, Is.Empty);
    }

    [Test]
    public void ARowOfShortItemsStillMovesWhole()
    {
        // fx-row-move-page: two-line items are moved to the next page, not split.
        var pages = Layout("<div style='height:140pt'></div><div style='display:flex'><div>A</div><div>B<br>B</div></div>", Short);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs, Is.Empty);
        Assert.That(pages[1].Runs.Single(run => run.Text == "A").Baseline, Is.EqualTo(200 - 20 - 10.8).Within(1e-9));
    }

    [Test]
    public void AnItemTallerThanAPageIsSplitAcrossPages()
    {
        // fx-row-tall-item: 40 lines (576pt) of a 160pt page split over four pages; the stretched
        // side item's box spans every slice.
        var pages = Layout($"<div style='display:flex'><div style='width:100pt'>{Lines("A", 40)}</div>"
            + "<div style='background:#dddddd'>Side</div></div>", Short);
        Assert.That(pages, Has.Count.EqualTo(4));
        Assert.That(pages.Sum(page => page.Runs.Count(run => run.Text == "A")), Is.EqualTo(40));
        Assert.That(pages[0].Runs.Count(run => run.Text == "A"), Is.EqualTo(11));
        for (var i = 0; i < 3; i++)
            Assert.That(pages[i].PaintBoxes.Single().Height, Is.EqualTo(160).Within(1e-9));
        Assert.That(pages[3].PaintBoxes.Single().Height, Is.EqualTo(7 * 14.4).Within(1e-9));
    }

    [Test]
    public void ARowWithATableItemThatDoesNotFitFails()
        => Fails("<div style='height:120pt'></div><div style='display:flex'><table><tr><td>T</td></tr></table>"
            + $"<div>{Lines("A", 6)}</div></div>", "FPDF1302", Short);

    // 60pt are left on page 1. A keeps its distance from the top of the unbroken row, as Chrome prints it, and
    // what of that distance does not fit there continues on page 2.
    [TestCase("center", 6, 0, 120 + 36, TestName = "a centred item that still fits on the first page")]
    [TestCase("center", 12, 1, 20 + 19.2, TestName = "a centred item below the page end")]
    [TestCase("flex-end", 8, 1, 20 + 40.8, TestName = "an end-aligned item below the page end")]
    public void AnItemMovedDownInASplitRowKeepsItsPlaceAcrossThePageEnd(string align, int lines, int page, double top)
    {
        var pages = Layout($"<div style='height:100pt'></div><div style='display:flex;align-items:{align}'>"
            + $"<div>A</div><div>{Lines("B", lines)}</div></div>", Short);
        Assert.That(pages.Select(p => p.Runs.Count(run => run.Text == "B")), Is.EqualTo(new[] { 4, lines - 4 }));
        Assert.That(pages[page].Runs.Single(run => run.Text == "A").Baseline, Is.EqualTo(200 - top - 10.8).Within(1e-9));
    }

    // The 57.6pt row fits the 60pt left; with 5pt of padding below it, its own or an outer box's, it does not.
    [TestCase("", "", 0)]
    [TestCase("padding-bottom:5pt", "", 1)]
    [TestCase("", "padding-bottom:5pt", 1)]
    public void ARowMovesWholeWhenTheEdgesBelowItDoNotFit(string row, string outer, int page)
    {
        var pages = Layout($"<div style='height:100pt'></div><div style='{outer}'><div style='display:flex;{row}'>"
            + $"<div>{Lines("A", 4)}</div></div></div>", Short);
        Assert.That(pages[page].Runs.Count(run => run.Text == "A"), Is.EqualTo(4));
    }

    // fx-justify-center-overflow, fx-justify-safe-center-overflow, fx-justify-end-overflow: a
    // 160pt item in a 100pt line at x = 120.
    [TestCase("center", 90)]
    [TestCase("safe center", 120)]
    [TestCase("unsafe center", 90)]
    [TestCase("flex-end", 60)]
    [TestCase("safe flex-end", 120)]
    [TestCase("flex-start", 120)]
    public void AnOverflowingLineIsPlacedByJustifyContent(string justify, double x)
    {
        var pages = Layout($"<div style='display:flex;width:100pt;margin-left:100pt;justify-content:{justify}'>"
            + "<div style='width:160pt;flex-shrink:0'>W</div></div>", Tall);
        Assert.That(pages[0].Runs.Single(run => run.Text == "W").X, Is.EqualTo(x).Within(1e-9));
    }

    [Test]
    public void SpaceBetweenFallsBackToFlexStartWhenTheLineOverflows()
    {
        var pages = Layout("<div style='display:flex;width:100pt;justify-content:space-between'>"
            + "<div style='width:80pt;flex-shrink:0'>A</div><div style='width:80pt;flex-shrink:0'>B</div></div>", Tall);
        Assert.That(pages[0].Runs.Single(run => run.Text == "B").X, Is.EqualTo(100).Within(1e-9));
    }

    [Test]
    public void SpaceAroundOnAnOverflowingLineFails()
        => Fails("<div style='display:flex;width:100pt;justify-content:space-around'>"
            + "<div style='width:80pt;flex-shrink:0'>A</div><div style='width:80pt;flex-shrink:0'>B</div></div>", "FPDF1302", Tall);

    [Test]
    public void AnItemTallerThanAFixedHeightContainerOverflowsIt()
    {
        // fx-align-center-overflow: the 60pt item is centred on the 20pt line, 20pt above it, and
        // the next block starts below the container, not below the item.
        var pages = Layout("<div style='display:flex;height:20pt;margin-top:40pt;align-items:center'>"
            + "<div style='height:60pt;background:#dddddd'>Tall</div></div><p>After</p>", Tall);
        Assert.That(pages[0].PaintBoxes.Single().Top, Is.EqualTo(40).Within(1e-9));
        Assert.That(pages[0].Runs.Single(run => run.Text == "After").Baseline, Is.EqualTo(500 - 80 - 10.8).Within(1e-9));
    }

    [Test]
    public void OverflowHiddenInsideSplitFlexRowPreservesClipRegions()
    {
        var pages = Layout("<div style='height:100pt'></div><div style='display:flex'>"
            + $"<div style='width:100pt'>{Lines("A", 8)}</div>"
            + "<div style='overflow:hidden;width:80pt;height:20pt'><div style='background:#dddddd'>B<br>C</div></div></div>", Short);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Clips, Has.Count.EqualTo(1));
        Assert.That(pages[0].Clips[0].Top, Is.EqualTo(120).Within(1e-9));
        Assert.That(pages[0].PaintBoxes.Single().Clip, Is.EqualTo(1));
    }
}
