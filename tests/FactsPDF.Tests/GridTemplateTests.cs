using System.Globalization;
using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Grid track lists, placement, implicit tracks, container heights and row pagination, as Chrome
/// prints them (the C16 reference pack, gd-* cases). The built-in Courier font advances 7.2pt per
/// glyph at 12pt with a 14.4pt line whose baseline sits 10.8pt below its top; the page content box
/// is 260pt wide from x = 20.
/// </summary>
[TestFixture]
public sealed class GridTemplateTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 500, Margin = 20 };
    private const double FirstBaseline = 500 - 20 - 10.8;
    private const string Neutral = "<style>body{margin:0}p{margin:0}</style>";

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Neutral + html, options ?? Page, default), options ?? Page, default);

    private static PlacedText Run(List<LayoutPage> pages, string text, int page = 0)
        => pages[page].Runs.Single(run => run.Text == text);

    private static string Items(params string[] labels) => string.Concat(labels.Select(label => $"<div>{label}</div>"));

    [Test]
    public void RepeatWithACountExpandsItsTracks()
    {
        // gd-repeat-fixed: repeat(3,60pt) with a 10pt gap.
        var pages = Layout("<div style='display:grid;grid-template-columns:repeat(3,60pt);column-gap:10pt'>" + Items("A", "B", "C", "D") + "</div>");
        Assert.That(Run(pages, "B").X, Is.EqualTo(90).Within(1e-9));
        Assert.That(Run(pages, "C").X, Is.EqualTo(160).Within(1e-9));
        Assert.That(Run(pages, "D").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "D").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
    }

    [Test]
    public void AutoFillRepeatsAsManyFixedTracksAsFit()
    {
        // gd-auto-fill-fixed: two 100pt tracks and a 10pt gap fit 260pt, three do not.
        var pages = Layout("<div style='display:grid;grid-template-columns:repeat(auto-fill,100pt);column-gap:10pt'>" + Items("A", "B", "C") + "</div>");
        Assert.That(Run(pages, "B").X, Is.EqualTo(130).Within(1e-9));
        Assert.That(Run(pages, "C").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
    }

    // gd-auto-fill / gd-auto-fit: four minmax(60pt,1fr) tracks fit; auto-fit collapses the two empty ones.
    [TestCase("auto-fill", 85)]
    [TestCase("auto-fit", 150)]
    public void AutoFitCollapsesEmptyRepeatedTracks(string repeat, double second)
        => Assert.That(Run(Layout($"<div style='display:grid;grid-template-columns:repeat({repeat},minmax(60pt,1fr))'>" + Items("A", "B") + "</div>"), "B").X,
            Is.EqualTo(second).Within(1e-9));

    [Test]
    public void AFlexibleTrackKeepsItsMinmaxMinimum()
        // gd-minmax-floor: 1fr would be 86.7pt, below the 100pt minimum, so the 2fr track takes the rest.
        => Assert.That(Run(Layout("<div style='display:grid;grid-template-columns:minmax(100pt,1fr) 2fr'>" + Items("A", "B") + "</div>"), "B").X,
            Is.EqualTo(120).Within(1e-9));

    [TestCase("AB", 34.4)]
    [TestCase("AAAA AAAA AAAA", 70)]
    public void FitContentClampsAtItsArgument(string text, double second)
        => Assert.That(Run(Layout($"<div style='display:grid;grid-template-columns:fit-content(50pt) 1fr'><div>{text}</div><div>B</div></div>"), "B").X,
            Is.EqualTo(second).Within(LayoutUnit.Points));

    [Test]
    public void MinContentAndMaxContentTracks()
    {
        // gd-min-max-content: the first track is as wide as AA (14.4), the second as "B B" (21.6).
        var pages = Layout("<div style='display:grid;grid-template-columns:min-content max-content 1fr'>" + Items("AA AA", "B B", "C") + "</div>");
        Assert.That(Run(pages, "B B").X, Is.EqualTo(34.4).Within(LayoutUnit.Points));
        Assert.That(Run(pages, "C").X, Is.EqualTo(56).Within(LayoutUnit.Points));
        Assert.That(pages[0].Runs.Count(run => run.Text == "AA"), Is.EqualTo(2));
    }

    [Test]
    public void ExplicitRowsAndAnImplicitAutoRow()
    {
        // gd-rows-fixed.
        var pages = Layout("<div style='display:grid;grid-template-rows:30pt 50pt'>" + Items("A", "B", "C") + "</div>");
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 30).Within(1e-9));
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - 80).Within(1e-9));
    }

    [Test]
    public void GridAutoRowsCyclesItsSizes()
    {
        // gd-auto-rows-multiple.
        var pages = Layout("<div style='display:grid;grid-auto-rows:20pt 40pt'>" + Items("A", "B", "C") + "</div>");
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 20).Within(1e-9));
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - 60).Within(1e-9));
    }

    [Test]
    public void FlexibleRowsOfAnAutomaticHeightKeepTheirRatio()
    {
        // gd-rows-fr-auto-height: one fr is the 14.4pt row, so the 2fr row is 28.8pt.
        var pages = Layout("<div style='display:grid;grid-template-rows:1fr 2fr'>" + Items("A", "B") + "</div><p>After</p>");
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
        Assert.That(Run(pages, "After").Baseline, Is.EqualTo(FirstBaseline - 43.2).Within(1e-9));
    }

    [TestCase("height:150pt", 75)]
    [TestCase("min-height:150pt", 75)]
    public void AutoRowsStretchToTheContainerHeight(string size, double row)
    {
        // gd-height-stretch, gd-min-height.
        var pages = Layout($"<div style='display:grid;grid-template-columns:1fr 1fr;{size}'>" + Items("A", "B", "C", "D") + "</div>");
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - row).Within(1e-9));
    }

    [Test]
    public void AlignContentCentresTheRows()
        // gd-align-content-center: two 30pt rows in 150pt start 45pt down.
        => Assert.That(Run(Layout("<div style='display:grid;grid-auto-rows:30pt;height:150pt;align-content:center'>" + Items("A", "B") + "</div>"), "A").Baseline,
            Is.EqualTo(FirstBaseline - 45).Within(1e-9));

    [Test]
    public void LinePlacementAndSparseAutoPlacement()
    {
        // gd-line-placement: A spans columns 2-3 of row 1, B is fixed at row 2 column 1, and the
        // sparse cursor puts C after A's column, on row 2.
        var pages = Layout("<div style='display:grid;grid-template-columns:repeat(3,60pt)'>"
            + "<div style='grid-column:2/4'>A</div><div style='grid-row:2;grid-column:1'>B</div>" + Items("C", "D", "E") + "</div>");
        Assert.That(Run(pages, "A").X, Is.EqualTo(80).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
        Assert.That(Run(pages, "C").X, Is.EqualTo(80).Within(1e-9));
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
        Assert.That(Run(pages, "D").X, Is.EqualTo(140).Within(1e-9));
        Assert.That(Run(pages, "E").Baseline, Is.EqualTo(FirstBaseline - 28.8).Within(1e-9));
    }

    // gd-flow-sparse-holes and gd-flow-dense: dense fills the hole the span-3 item leaves.
    [TestCase("row", 20, 14.4 * 2)]
    [TestCase("row dense", 80, 0)]
    public void DenseAutoPlacementFillsHoles(string flow, double x, double drop)
    {
        var pages = Layout($"<div style='display:grid;grid-template-columns:repeat(3,60pt);grid-auto-flow:{flow}'>"
            + "<div>A</div><div style='grid-column:span 3'>W</div><div>C</div></div>");
        Assert.That(Run(pages, "C").X, Is.EqualTo(x).Within(1e-9));
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - drop).Within(1e-9));
    }

    [Test]
    public void NegativeLinesSpanTheExplicitGrid()
    {
        var pages = Layout("<div style='display:grid;grid-template-columns:repeat(3,60pt)'><div style='grid-column:1/-1;justify-self:end'>H</div>"
            + "<div style='grid-column:-2/-1'>L</div></div>");
        Assert.That(Run(pages, "H").X, Is.EqualTo(20 + 180 - 7.2).Within(LayoutUnit.Points));
        Assert.That(Run(pages, "L").X, Is.EqualTo(140).Within(LayoutUnit.Points));
    }

    [Test]
    public void NamedLinesAndTheirStartEndPairs()
    {
        // gd-named-lines.
        var pages = Layout("<div style='display:grid;grid-template-columns:[full-start] 50pt [main-start] 1fr [main-end] 50pt [full-end]'>"
            + "<div style='grid-column:main-start/main-end'>M</div><div style='grid-column:full;justify-self:end'>F</div>"
            + "<div style='grid-column:main'>N</div></div>");
        Assert.That(Run(pages, "M").X, Is.EqualTo(70).Within(1e-9));
        Assert.That(Run(pages, "F").X, Is.EqualTo(280 - 7.2).Within(LayoutUnit.Points));
        Assert.That(Run(pages, "N").X, Is.EqualTo(70).Within(1e-9));
    }

    [Test]
    public void TemplateAreasPlaceNamedItems()
    {
        // gd-areas.
        var pages = Layout("<div style=\"display:grid;grid-template-columns:100pt 1fr;grid-template-areas:'head head' 'side main' 'foot foot'\">"
            + "<div style='grid-area:foot'>F</div><div style='grid-area:main'>M</div><div style='grid-area:head'>H</div><div style='grid-area:side'>S</div></div>");
        Assert.That(Run(pages, "H").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
        Assert.That(Run(pages, "S").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
        Assert.That(Run(pages, "M").X, Is.EqualTo(120).Within(1e-9));
        Assert.That(Run(pages, "F").Baseline, Is.EqualTo(FirstBaseline - 28.8).Within(1e-9));
    }

    [Test]
    public void GridTemplateShorthandWithAreas()
    {
        // gd-template-shorthand.
        var pages = Layout("<div style=\"display:grid;grid-template:'a b' 40pt 'c d' 30pt / 100pt 1fr\">"
            + "<div style='grid-area:d'>D</div><div style='grid-area:a'>A</div></div>");
        Assert.That(Run(pages, "A").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "D").X, Is.EqualTo(120).Within(1e-9));
        Assert.That(Run(pages, "D").Baseline, Is.EqualTo(FirstBaseline - 40).Within(1e-9));
    }

    [Test]
    public void GridShorthandWithColumnAutoFlow()
    {
        // gd-grid-shorthand-columns: two 30pt rows, columns of 80pt filled top to bottom.
        var pages = Layout("<div style='display:grid;grid:30pt 30pt / auto-flow 80pt'>" + Items("A", "B", "C") + "</div>");
        Assert.That(Run(pages, "B").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 30).Within(1e-9));
        Assert.That(Run(pages, "C").X, Is.EqualTo(100).Within(1e-9));
    }

    [Test]
    public void AnItemOutsideTheExplicitGridCreatesImplicitColumns()
    {
        // gd-implicit-negative: line -4 of two explicit columns lies before the grid.
        var pages = Layout("<div style='display:grid;grid-template-columns:80pt 80pt'><div style='grid-column:-4'>X</div>" + Items("B", "C") + "</div>");
        Assert.That(Run(pages, "X").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "B").X, Is.EqualTo(20 + 100).Within(1e-9));
        Assert.That(Run(pages, "C").X, Is.EqualTo(20 + 180).Within(1e-9));
    }

    [Test]
    public void AnItemSpanningTwoAutoRowsSharesItsHeight()
    {
        // gd-row-span: four lines (57.6pt) over two auto rows of one-line items: 28.8pt each.
        var pages = Layout("<div style='display:grid;grid-template-columns:100pt 100pt'>"
            + "<div style='grid-row:span 2'>A<br>A<br>A<br>A</div>" + Items("B", "C") + "</div>");
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - 28.8).Within(1e-9));
    }

    [Test]
    public void AGridWithExplicitRowsAndNoItemsKeepsItsHeight()
        // gd-empty: two 30pt rows and 5pt padding.
        => Assert.That(Run(Layout("<div style='display:grid;grid-template-rows:30pt 30pt;padding:5pt'></div><p>After</p>"), "After").Baseline,
            Is.EqualTo(FirstBaseline - 70).Within(1e-9));

    [Test]
    public void FixedTracksWiderThanTheContainerOverflowIt()
    {
        // Six 50pt columns in a 260pt box: the sixth starts at x = 270, past the content box.
        var pages = Layout("<div style='display:grid;grid-template-columns:repeat(6,50pt)'>" + Items("A", "B", "C", "D", "E", "F") + "</div>");
        Assert.That(Run(pages, "F").X, Is.EqualTo(270).Within(1e-9));
    }

    [Test]
    public void ARowThatDoesNotFitIsSplitBetweenPages()
    {
        // gd-page-row-split: the stretched short item's box reaches each slice's end.
        var options = new PdfOptions { PageWidth = 300, PageHeight = 200, Margin = 20 };
        var lines = string.Join("<br>", Enumerable.Repeat("A", 8));
        var pages = Layout($"<div style='height:100pt'></div><div style='display:grid;grid-template-columns:1fr 1fr'><div>{lines}</div>"
            + "<div style='background:#dddddd'>S</div></div>", options);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Count(run => run.Text == "A"), Is.EqualTo(4));
        Assert.That(pages[0].PaintBoxes.Single().Height, Is.EqualTo(60).Within(1e-9));
        Assert.That(pages[1].PaintBoxes.Single().Height, Is.EqualTo(57.6).Within(1e-9));
    }

    private static void Fails(string html, string code, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        output.Write("keep"u8);
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Neutral + html, output, options ?? Page));
        Assert.That(error!.Code, Is.EqualTo(code), error.Message);
        Assert.That(Encoding.ASCII.GetString(output.ToArray()), Is.EqualTo("keep"));
    }

    // Hostile placement and repetition values fail with an FPDF code before anything is allocated
    // per track or cell.
    [TestCase("<div style='display:grid'><div style='grid-column:span 10000000'>A</div></div>", "FPDF1202")]
    [TestCase("<div style='display:grid'><div style='grid-row:span 10000000'>A</div></div>", "FPDF1202")]
    [TestCase("<div style='display:grid'><div style='grid-row:-2147483648'>A</div></div>", "FPDF1202")]
    [TestCase("<div style='display:grid'><div style='grid-column:span 5000'>A</div></div>", "FPDF1302")]
    [TestCase("<div style='display:grid;grid-auto-flow:column'><div style='grid-row:span 5000'>A</div></div>", "FPDF1302")]
    public void HostilePlacementValuesFail(string html, string code) => Fails(html, code);

    [Test]
    public void AnAutoFillRepetitionThatWouldExceedTheTrackLimitFails()
        // 1960pt of 1px (0.75pt) tracks is more than 1000 tracks.
        => Fails("<div style='display:grid;grid-template-columns:repeat(auto-fill,1px)'><div>A</div></div>", "FPDF1302",
            new PdfOptions { PageWidth = 2000, PageHeight = 500, Margin = 20 });

    [Test]
    public void AZeroSizeAutoFillRepetitionRepeatsOnce()
    {
        // §7.2.3.2: a repetition that takes no space repeats once, so B goes to the second row.
        var pages = Layout("<div style='display:grid;grid-template-columns:repeat(auto-fill,0px)'>" + Items("A", "B") + "</div>",
            new PdfOptions { PageWidth = 2000, PageHeight = 500, Margin = 20 });
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
    }

    // Auto-placement of many items with assorted spans stays linear enough to finish quickly: the
    // layout observes the test's cancellation token, which CancelAfter trips.
    [TestCase("row dense")]
    [TestCase("row")]
    [CancelAfter(20_000)]
    public void ManyAutoPlacedItemsWithSpansFinishQuickly(string flow)
    {
        var html = new StringBuilder($"<div style='display:grid;grid-template-columns:repeat(12,10pt);grid-auto-flow:{flow}'>");
        for (var i = 0; i < 2000; i++)
        {
            // Every third item is fixed to a column, which makes the sparse cursor collide often.
            var column = i % 3 == 0 ? $"grid-column:{i % 12 + 1} / span {i % 4 + 1}" : $"grid-column:span {i % 5 + 1}";
            html.Append(CultureInfo.InvariantCulture, $"<div style='{column};grid-row:span {i % 3 + 1}'></div>");
        }
        html.Append("</div>");
        var token = TestContext.CurrentContext.CancellationToken;
        var pages = TextLayout.Layout(HtmlDocumentReader.ReadTree(Neutral + html, Page, token), Page, token);
        Assert.That(pages, Is.Not.Empty);
    }

    [Test]
    public void MoreRowsThanTheGridLimitFail()
    {
        // Eleven auto-placed items each spanning 1000 rows need 11000 rows; the limit is 10000.
        var html = new StringBuilder("<div style='display:grid'>");
        for (var i = 0; i < 11; i++) html.Append("<div style='grid-row:span 1000'></div>");
        Fails(html.Append("</div>").ToString(), "FPDF1302");
    }
}
