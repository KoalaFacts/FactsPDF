using System.Globalization;
using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Multi-column layout as Chrome prints it (the C16 reference pack, mc-* cases). The built-in
/// Courier font advances 7.2pt per glyph at 12pt with a 14.4pt line whose baseline sits 10.8pt
/// below its top; the page content box is 260pt wide from x = 20, and the normal column gap is
/// 1em (12pt), so two columns are 124pt wide and the second starts at x = 156.
/// </summary>
[TestFixture]
public sealed class MultiColumnLayoutTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 500, Margin = 20 };
    private static readonly PdfOptions Short = new() { PageWidth = 300, PageHeight = 200, Margin = 20 };
    private const double FirstBaseline = 500 - 20 - 10.8;
    private const string Neutral = "<style>body{margin:0}p{margin:0}</style>";

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Neutral + html, options ?? Page, default), options ?? Page, default);

    private static PlacedText Run(List<LayoutPage> pages, string text, int page = 0)
        => pages[page].Runs.Single(run => run.Text == text);

    private static string Lines(int count, int start = 1)
    {
        var html = new StringBuilder();
        for (var i = start; i < start + count; i++) html.Append(CultureInfo.InvariantCulture, $"<div>L{i}</div>");
        return html.ToString();
    }

    private static void Fails(string html, string code)
    {
        using var output = new MemoryStream();
        output.Write("keep"u8);
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Neutral + html, output, Page));
        Assert.That(error!.Code, Is.EqualTo(code), error.Message);
        Assert.That(Encoding.ASCII.GetString(output.ToArray()), Is.EqualTo("keep"));
    }

    [Test]
    public void TwoBalancedColumns()
    {
        // mc-count-2: ten lines balance five and five; what follows starts below the 72pt columns.
        var pages = Layout("<div style='column-count:2'>" + Lines(10) + "</div><p>After</p>");
        Assert.That(Run(pages, "L5").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "L5").Baseline, Is.EqualTo(FirstBaseline - 57.6).Within(1e-9));
        Assert.That(Run(pages, "L6").X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(pages, "L6").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
        Assert.That(Run(pages, "After").Baseline, Is.EqualTo(FirstBaseline - 72).Within(0.005));
    }

    [Test]
    public void AnOddLineCountPutsTheExtraLineFirst()
    {
        // mc-count-2-odd: nine lines balance five and four.
        var pages = Layout("<div style='column-count:2'>" + Lines(9) + "</div>");
        Assert.That(Run(pages, "L6").X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(pages, "L5").X, Is.EqualTo(20).Within(1e-9));
    }

    [Test]
    public void ColumnWidthSetsTheCountAndStretchesTheColumns()
    {
        // mc-width: floor((260 + 12) / (70 + 12)) = 3 columns of 272 / 3 - 12 = 78.667pt.
        var pages = Layout("<div style='column-width:70pt'>" + Lines(9) + "</div>");
        Assert.That(Run(pages, "L4").X, Is.EqualTo(20 + 272 / 3.0).Within(1e-9));
        Assert.That(Run(pages, "L7").X, Is.EqualTo(20 + 2 * 272 / 3.0).Within(1e-9));
    }

    [Test]
    public void ColumnCountCapsTheCountColumnWidthAllows()
        // mc-count-width: column-count:4 and column-width:70pt give min(4, 3) columns.
        => Assert.That(Run(Layout("<div style='column-count:4;column-width:70pt'>" + Lines(9) + "</div>"), "L4").X,
            Is.EqualTo(20 + 272 / 3.0).Within(1e-9));

    [Test]
    public void ColumnGapAndTheColumnsShorthand()
    {
        var pages = Layout("<div style='columns:2;column-gap:20pt'>" + Lines(4) + "</div>");
        Assert.That(Run(pages, "L3").X, Is.EqualTo(20 + 120 + 20).Within(1e-9));
    }

    [Test]
    public void RulesAreDrawnInTheGapsAWholeNumberOfPixelsWide()
    {
        // mc-rule-solid: a 2pt rule is drawn 1.5pt (2px) wide, centred in each 12pt gap, as tall
        // as the columns.
        var pages = Layout("<div style='column-count:3;column-rule:2pt solid #ff0000'>" + Lines(9) + "</div>");
        var rules = pages[0].PaintBoxes.Where(box => Math.Abs(box.Width - 1.5) < 1e-9).OrderBy(box => box.X).ToList();
        Assert.That(rules, Has.Count.EqualTo(2));
        var column = (260 - 24) / 3.0;
        Assert.That(rules[0].X, Is.EqualTo(20 + column + 6 - 0.75).Within(1e-9));
        Assert.That(rules[1].X, Is.EqualTo(20 + 2 * column + 12 + 6 - 0.75).Within(1e-9));
        Assert.That(rules[0].Height, Is.EqualTo(43.2).Within(0.005));
        Assert.That(rules[0].Style.BorderLeft.Color, Is.Not.Null);
    }

    [Test]
    public void ARuleIsDrawnOnlyBeforeAColumnWithContent()
        // mc-rule-empty-columns: two lines in three columns fill two of them, so one rule.
        => Assert.That(Layout("<div style='column-count:3;column-rule:3pt solid #ff0000'>" + Lines(2) + "</div>")[0].PaintBoxes,
            Has.Count.EqualTo(1));

    [Test]
    public void ASpannerSplitsTheColumnsIntoTwoBalancedRows()
    {
        // mc-span-all: 2 + 2 lines, the spanner across the full width, then 2 + 2 lines.
        var pages = Layout("<div style='column-count:2'>" + Lines(4) + "<div style='column-span:all'>Span</div>" + Lines(4, 5) + "</div>");
        Assert.That(Run(pages, "L3").X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(pages, "Span").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "Span").Baseline, Is.EqualTo(FirstBaseline - 28.8).Within(0.005));
        Assert.That(Run(pages, "L5").Baseline, Is.EqualTo(FirstBaseline - 43.2).Within(0.005));
        Assert.That(Run(pages, "L7").X, Is.EqualTo(156).Within(1e-9));
    }

    [Test]
    public void ColumnFillAutoWithoutHeightFillsSequentially()
    {
        var pages = Layout("<div style='column-count:2;column-fill:auto'>" + Lines(4) + "</div>");
        foreach (var line in new[] { "L1", "L2", "L3", "L4" })
            Assert.That(Run(pages, line).X, Is.EqualTo(20).Within(1e-9), line);
        Assert.That(Run(pages, "L1").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
        Assert.That(Run(pages, "L4").Baseline, Is.EqualTo(FirstBaseline - 3 * 14.4).Within(0.01));
        var balanced = Layout("<div style='column-count:2;column-fill:balance'>" + Lines(4) + "</div>");
        Assert.That(Run(balanced, "L3").X, Is.EqualTo(156).Within(1e-9));

        var withSpanner = Layout("<div style='column-count:2;column-fill:auto'>" + Lines(4)
            + "<div style='column-span:all'>S</div><div>After1</div><div>After2</div></div>");
        Assert.That(Run(withSpanner, "L3").X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(withSpanner, "After2").X, Is.EqualTo(20).Within(1e-9));

        var trailingMargin = Layout("<div style='column-count:2;column-fill:auto'><p style='margin-bottom:20pt'>One</p></div><p>After</p>");
        Assert.That(Run(trailingMargin, "After").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(0.01));
    }

    [Test]
    public void BalancedNarrowColumnsEnforceParagraphOrphansAndWidows()
    {
        var pages = Layout("<div style='column-count:2;width:44pt'><p style='margin:0'>One two three four</p></div>");
        Assert.That(Run(pages, "One").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "two").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "three").X, Is.EqualTo(48).Within(1e-9));
        Assert.That(Run(pages, "four").X, Is.EqualTo(48).Within(1e-9));
    }

    [Test]
    public void ColumnFillAutoFillsEachColumnToTheHeight()
    {
        // mc-fill-auto-height: four 14.4pt lines fit 60pt, the rest go to the second column.
        var pages = Layout("<div style='column-count:2;column-fill:auto;height:60pt'>" + Lines(6) + "</div>");
        Assert.That(Run(pages, "L4").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "L5").X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(pages, "L5").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
    }

    [Test]
    public void ColumnsFillTheFirstPageAndBalanceTheLast()
    {
        // mc-page-split: eleven lines per column fill the 160pt page; the last eight balance 4 + 4.
        var pages = Layout("<div style='column-count:2'>" + Lines(30) + "</div><p>After</p>", Short);
        Assert.That(pages, Has.Count.EqualTo(2));
        const double top = 200 - 20 - 10.8;
        Assert.That(Run(pages, "L12").X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(pages, "L12").Baseline, Is.EqualTo(top).Within(1e-9));
        Assert.That(Run(pages, "L23", page: 1).X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "L23", page: 1).Baseline, Is.EqualTo(top).Within(1e-9));
        Assert.That(Run(pages, "L27", page: 1).X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(pages, "After", page: 1).Baseline, Is.EqualTo(top - 57.6).Within(0.005));
    }

    [Test]
    public void ColumnsStartingPartWayDownAPageUseTheSpaceLeft()
    {
        // mc-page-split-mid: 60pt are left under the 100pt block: four lines per column.
        var pages = Layout("<div style='height:100pt'></div><div style='column-count:2'>" + Lines(20) + "</div>", Short);
        Assert.That(Run(pages, "L5").X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(pages, "L9", page: 1).X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "L15", page: 1).X, Is.EqualTo(156).Within(1e-9));
    }

    // A paragraph lays its own lines out in columns, with its margins outside them.
    [TestCase("p")]
    [TestCase("pre")]
    public void AParagraphBalancesItsLinesBetweenItsMargins(string tag)
    {
        var pages = Layout($"<div>Before</div><{tag} style='margin:10pt 0 5%;font-size:12pt;column-count:2'>L1<br>L2<br>L3<br>L4<br>L5<br>L6</{tag}><div>After</div>");
        Assert.That(Run(pages, "L1").Baseline, Is.EqualTo(FirstBaseline - 14.4 - 10).Within(0.005));
        Assert.That(Run(pages, "L3").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "L4").X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(pages, "L4").Baseline, Is.EqualTo(Run(pages, "L1").Baseline).Within(1e-9));
        Assert.That(Run(pages, "After").Baseline, Is.EqualTo(FirstBaseline - 14.4 - 10 - 3 * 14.4 - 260 * 0.05).Within(0.005));
    }

    [Test]
    public void AParagraphInColumnsCollapsesItsMarginsWithItsNeighbours()
    {
        var pages = Layout("<p style='margin:0 0 20pt'>Before</p><p style='margin:30pt 0 10pt;column-count:2'>L1<br>L2<br>L3<br>L4</p><p style='margin:15pt 0'>After</p>");
        Assert.That(Run(pages, "L1").Baseline, Is.EqualTo(FirstBaseline - 14.4 - 30).Within(0.005));
        Assert.That(Run(pages, "After").Baseline, Is.EqualTo(FirstBaseline - 14.4 - 30 - 2 * 14.4 - 15).Within(0.005));
    }

    [Test]
    public void ColumnPropertiesOnAFlexContainerDoNothing()
        => Assert.That(Run(Layout("<div style='display:flex;column-count:2'><div>A</div><div>B</div></div>"), "B").X,
            Is.EqualTo(27.2).Within(LayoutUnit.Points));

    [TestCase("<div style='column-count:2;height:30pt'><div>A</div><div>B</div><div>C</div><div>D</div><div>E</div><div>F</div></div>", "FPDF1201")]
    [TestCase("<div style='column-count:2'><div><div style='column-span:all'>A</div></div></div>", "FPDF1201")]
    [TestCase("<h2 style='column-count:2'>A</h2>", "FPDF1201")]
    [TestCase("<p style='column-count:2;break-before:page'>A</p>", "FPDF1201")]
    [TestCase("<table><tr><td><p style='column-count:2'>A</p></td></tr></table>", "FPDF1201")]
    [TestCase("<div style='display:flex'><div style='column-count:2'>A</div></div>", "FPDF1201")]
    [TestCase("<div style='column-span:2'>A</div>", "FPDF1202")]
    [TestCase("<div style='column-fill:balance-all'>A</div>", "FPDF1202")]
    [TestCase("<div style='column-count:2;column-rule:2pt groove red'>A</div>", "FPDF1202")]
    [TestCase("<div style='column-count:0'>A</div>", "FPDF1202")]
    [TestCase("<div style='columns:2 / 10pt'>A</div>", "FPDF1202")]
    public void UnsupportedMultiColumnInputFails(string html, string code) => Fails(html, code);

    // Balancing is a bounded number of trial layouts, so a long balanced text over many pages
    // finishes quickly; the layout observes the test's cancellation token, which CancelAfter trips.
    [Test]
    [CancelAfter(30_000)]
    public void ALongBalancedTextFinishesQuickly()
    {
        var token = TestContext.CurrentContext.CancellationToken;
        var html = Neutral + "<div style='column-count:3;column-fill:balance'>" + Lines(1500) + "</div>";
        var pages = TextLayout.Layout(HtmlDocumentReader.ReadTree(html, Short, token), Short, token);
        Assert.That(pages.Sum(page => page.Runs.Count), Is.EqualTo(1500));
    }

    [Test]
    public void AMultiColumnContainerInsideAnotherFails()
        => Fails("<div style='column-count:2'><div style='column-count:2'>" + Lines(4) + "</div></div>", "FPDF1201");

    [Test]
    public void AForcedPageBreakInsideColumnsFails()
        => Fails("<div style='column-count:2'>" + Lines(2) + "<div style='break-before:page'>B</div></div>", "FPDF1201");

    [TestCase("break-before:column")]
    [TestCase("break-after:avoid-column")]
    [TestCase("break-inside:avoid-column")]
    [TestCase("break-inside:avoid-page")]
    public void ColumnBreakAndAvoidPageInsideColumnsFails(string declaration)
        => Fails($"<div style='column-count:2'><p style='{declaration}'>B</p></div>", "FPDF1201");

    [Test]
    public void ContentBeyondTheDisplayCommandLimitFailsBeforeBalancing()
    {
        using var output = new MemoryStream();
        var options = Page with { MaxDisplayCommands = 50 };
        var error = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert(Neutral + "<div style='column-count:2'>" + Lines(200) + "</div>", output, options));
        Assert.That(error!.Code, Is.EqualTo("FPDF1401"));
        Assert.That(output.Length, Is.Zero);
    }

    [Test]
    public void MaxPagesCountsPhysicalPagesInsteadOfColumns()
    {
        var html = "<div style='column-count:2'>" + Lines(30) + "</div>";
        var pages = Layout(html, Short with { MaxPages = 2 });
        Assert.That(pages, Has.Count.EqualTo(2));
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert(Neutral + html, output, Short with { MaxPages = 1 }));
        Assert.That(error!.Code, Is.EqualTo("FPDF1303"));
    }

    [Test]
    public void OverflowHiddenInsideColumnsPreservesClipRegions()
    {
        var pages = Layout("<div style='column-count:2'><div style='overflow:hidden;width:100pt;height:20pt'><div style='background:#eee'>A<br>B</div></div><div>C<br>D</div></div>");
        Assert.That(pages[0].Clips, Has.Count.EqualTo(1));
        var clip = pages[0].Clips[0];
        Assert.That(clip.RunEnd - clip.RunStart, Is.EqualTo(2));
        Assert.That(pages[0].PaintBoxes[0].Clip, Is.EqualTo(1));
        Assert.That(clip.X, Is.EqualTo(20).Within(1e-9));
        Assert.That(clip.Width, Is.EqualTo(100).Within(1e-9));

        var split = Layout("<div style='height:140pt'></div><div style='column-count:2'>"
            + "<div style='overflow:hidden;height:14pt'><div style='background:#eee'>A</div></div>"
            + Lines(14, start: 2) + "</div>", Short);
        Assert.That(split, Has.Count.EqualTo(2));
        Assert.That(split[0].Clips, Has.Count.EqualTo(1));
        Assert.That(split[0].Clips[0].Top, Is.EqualTo(160).Within(1e-9));
        Assert.That(split[0].PaintBoxes[0].Clip, Is.EqualTo(1));
    }

    [Test]
    public void AvoidBreakAfterInsideColumnsKeepsHeadingWithNextBlock()
    {
        var pages = Layout("<div style='column-count:2;height:30pt;column-fill:auto'>"
            + "<p>Intro</p><p style='break-after:avoid'>H</p><p>Body</p></div>");
        Assert.That(Run(pages, "Intro").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "H").X, Is.EqualTo(156).Within(1e-9));
        Assert.That(Run(pages, "Body").X, Is.EqualTo(156).Within(1e-9));
    }
}
