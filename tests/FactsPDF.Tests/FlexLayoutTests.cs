using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Single-line, row-direction flex containers. The built-in Courier font advances 7.2pt per glyph
/// at 12pt with a 14.4pt line, so every expected coordinate is exact: the page content box is
/// 260pt wide from x=20, and a first line's baseline sits 10.8pt below its top.
/// </summary>
[TestFixture]
public sealed class FlexLayoutTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 500, Margin = 20 };
    private const double FirstBaseline = 500 - 20 - 10.8;

    // Neutralise the Chrome user-agent defaults (body margin, paragraph and list spacing) so the
    // exact flex coordinates below stay measured against the page content box.
    private const string Reset = "<style>html,body{margin:0}p{margin:0 0 8pt}ul,ol{margin:0;padding:0}</style>";

    private static string Neutral(string html)
    {
        if (!html.StartsWith("<html", StringComparison.Ordinal))
        {
            return Reset + html;
        }

        var end = html.IndexOf('>') + 1;
        return html[..end] + Reset + html[end..];
    }

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        html = Neutral(html);
        var settings = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(html, settings, default), settings, default);
    }

    private static PlacedText Run(List<LayoutPage> pages, string text, int page = 0)
        => pages[page].Runs.Single(run => run.Text == text);

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Neutral(html), output, options ?? Page);
        return output.ToArray();
    }

    private static FactsPdfException Fails(string html, string code, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        output.Write("keep"u8);
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Neutral(html), output, options ?? Page));
        Assert.That(error!.Code, Is.EqualTo(code), error.Message);
        Assert.That(Encoding.ASCII.GetString(output.ToArray()), Is.EqualTo("keep"));
        return error;
    }

    [Test]
    public void SpaceBetweenPutsTheFirstAndLastItemsAtTheContainerEdges()
    {
        var pages = Layout("<div style='display:flex;justify-content:space-between'><div>AA</div><div>BBB</div></div>");
        Assert.That(Run(pages, "AA").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "BBB").X, Is.EqualTo(280 - 21.6).Within(LayoutUnit.Points));
        Assert.That(Run(pages, "AA").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
        Assert.That(Run(pages, "BBB").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
    }

    // Items AA (14.4pt) and B (7.2pt) leave 238.4pt of free space.
    [TestCase("flex-start", 20, 34.4)]
    [TestCase("normal", 20, 34.4)]
    [TestCase("flex-end", 258.4, 272.8)]
    [TestCase("end", 258.4, 272.8)]
    [TestCase("center", 139.2, 153.6)]
    [TestCase("space-between", 20, 272.8)]
    [TestCase("space-around", 79.6, 213.2)]
    [TestCase("space-evenly", 99.466666666666, 193.333333333333)]
    public void JustifyContentDistributesTheFreeSpace(string value, double first, double second)
    {
        var pages = Layout($"<div style='display:flex;justify-content:{value}'><div>AA</div><div>B</div></div>");
        Assert.That(Run(pages, "AA").X, Is.EqualTo(first).Within(LayoutUnit.Points));
        Assert.That(Run(pages, "B").X, Is.EqualTo(second).Within(LayoutUnit.Points));
    }

    [Test]
    public void FlexGrowTakesTheFreeSpaceAfterTheColumnGap()
    {
        var page = Layout("<div style='display:flex;column-gap:10pt'><div style='flex-grow:1;background:#eeeeee'>A</div>" +
            "<div>BB</div></div>")[0];
        var box = page.PaintBoxes.Single();
        Assert.That(box.X, Is.EqualTo(20).Within(LayoutUnit.Points));
        Assert.That(box.Width, Is.EqualTo(260 - 10 - 14.4).Within(LayoutUnit.Points));
        Assert.That(page.Runs.Single(run => run.Text == "BB").X, Is.EqualTo(280 - 14.4).Within(LayoutUnit.Points));
    }

    [Test]
    public void FlexShorthandNumbersUseAZeroBasisAndShareTheWidthByFactor()
    {
        var page = Layout("<div style='display:flex'><div style='flex:1;background:#eeeeee'>A</div>" +
            "<div style='flex:3;background:#dddddd'>B</div></div>")[0];
        var widths = page.PaintBoxes.OrderBy(box => box.X).Select(box => box.Width).ToArray();
        Assert.That(widths[0], Is.EqualTo(65).Within(1e-9));
        Assert.That(widths[1], Is.EqualTo(195).Within(1e-9));
    }

    [Test]
    public void GapShorthandSetsTheColumnGap()
    {
        var pages = Layout("<div style='display:flex;gap:4pt 12pt'><div>A</div><div>B</div></div>");
        Assert.That(Run(pages, "B").X, Is.EqualTo(20 + 7.2 + 12).Within(LayoutUnit.Points));
    }

    [Test]
    public void ShrinkingIsProportionalToTheFlexBaseSize()
    {
        // Max-content widths 280.8pt and 136.8pt overflow 260pt by 157.6pt; each shrinks by
        // 157.6 * base / 417.6, so the first item ends at 280.8 - 105.97241379...
        var a = string.Join(' ', Enumerable.Repeat("A", 20));
        var b = string.Join(' ', Enumerable.Repeat("B", 10));
        var page = Layout($"<div style='display:flex'><div>{a}</div><div>{b}</div></div>")[0];
        var second = page.Runs.Where(run => run.Text.StartsWith('B')).Min(run => run.X);
        Assert.That(second, Is.EqualTo(20 + 280.8 - 157.6 * 280.8 / 417.6).Within(LayoutUnit.Points));
    }

    [Test]
    public void AnItemNeverShrinksBelowItsMinContentWidth()
    {
        var b = string.Join(' ', Enumerable.Repeat("B", 20));
        var page = Layout($"<div style='display:flex'><div>{new string('A', 20)}</div><div>{b}</div></div>")[0];
        Assert.That(page.Runs.Where(run => run.Text.StartsWith('B')).Min(run => run.X), Is.EqualTo(20 + 144).Within(1e-6));
    }

    [Test]
    public void InlineChildrenAndTextRunsAreSeparateFlexItems()
    {
        var spans = Layout("<div style='display:flex;justify-content:space-between'><span>AB</span> <span>CD</span></div>");
        Assert.That(Run(spans, "AB").X, Is.EqualTo(20).Within(LayoutUnit.Points));
        Assert.That(Run(spans, "CD").X, Is.EqualTo(280 - 14.4).Within(LayoutUnit.Points));
        var text = Layout("<div style='display:flex;justify-content:space-between'>Label<span>VAL</span></div>");
        Assert.That(Run(text, "Label").X, Is.EqualTo(20).Within(LayoutUnit.Points));
        Assert.That(Run(text, "VAL").X, Is.EqualTo(280 - 21.6).Within(LayoutUnit.Points));
    }

    [Test]
    public void ASpanItemIsTheBlockItemItBecomes()
    {
        // A flex or grid container blockifies its span children, so their width, padding, borders and
        // block content lay out as a div's do.
        static string Row(string tag) => $"<div style='display:flex'><{tag} style='width:90pt;padding:3pt;border:1pt solid #000'>K<div>L</div></{tag}><{tag}>V</{tag}></div>"
            + $"<div style='display:grid;grid-template-columns:60pt 1fr'><{tag} style='padding:2pt'>G</{tag}><{tag}>H</{tag}></div>";
        var spans = Layout(Row("span"));
        var divs = Layout(Row("div"));
        foreach (var text in new[] { "K", "L", "V", "G", "H" })
        {
            Assert.That(Run(spans, text).X, Is.EqualTo(Run(divs, text).X).Within(1e-9), text);
            Assert.That(Run(spans, text).Baseline, Is.EqualTo(Run(divs, text).Baseline).Within(1e-9), text);
        }
        // The second item starts after the first one's width, padding and borders.
        Assert.That(Run(spans, "V").X, Is.GreaterThan(20 + 90 + 6));
    }

    [Test]
    public void AFlexListItemIsALabelValueRowWithoutAMarker()
    {
        var page = Layout("<ul style='list-style:none'><li style='display:flex;justify-content:space-between'>" +
            "<span>A</span><span>B</span></li></ul>")[0];
        Assert.That(page.Discs, Is.Empty);
        Assert.That(page.Runs.Single(run => run.Text == "B").X, Is.EqualTo(280 - 7.2).Within(LayoutUnit.Points));
    }

    [Test]
    public void AFlexListItemIsNotCountedByItsList()
    {
        var texts = Layout("<ol><li>A</li><li style='display:flex'>B</li><li>C</li></ol>")[0].Runs.Select(run => run.Text).ToList();
        Assert.That(texts, Does.Contain("1."));
        Assert.That(texts, Does.Contain("2."));
        Assert.That(texts, Does.Not.Contain("3."));
    }

    // A two-line item (28.8pt) and a one-line item (14.4pt).
    [TestCase("flex-start", 0)]
    [TestCase("start", 0)]
    [TestCase("center", 7.2)]
    [TestCase("flex-end", 14.4)]
    [TestCase("baseline", 0)]
    [TestCase("first baseline", 0)]
    [TestCase("last baseline", 14.4)]
    [TestCase("stretch", 0)]
    [TestCase("self-end", 14.4)]
    [TestCase("safe center", 7.2)]
    [TestCase("unsafe flex-end", 14.4)]
    [TestCase("anchor-center", 7.2)]
    public void AlignItemsPlacesShorterItemsInTheLine(string value, double drop)
    {
        var pages = Layout($"<div style='display:flex;align-items:{value}'><div>A<br>A</div><div>B</div></div>");
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - drop).Within(1e-9));
    }

    [Test]
    public void AlignSelfOverridesAlignItems()
    {
        var pages = Layout("<div style='display:flex;align-items:flex-start'><div>A<br>A</div>" +
            "<div style='align-self:flex-end'>B</div></div>");
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
    }

    [Test]
    public void StretchedItemsPaintTheFullLineHeight()
    {
        var box = Layout("<div style='display:flex'><div>A<br>A</div><div style='background:#eeeeee'>B</div></div>")[0]
            .PaintBoxes.Single();
        Assert.That(box.Top, Is.EqualTo(20).Within(1e-9));
        Assert.That(box.Height, Is.EqualTo(28.8).Within(1e-9));
        Assert.That(box.X, Is.EqualTo(27.2).Within(LayoutUnit.Points));
    }

    [Test]
    public void BaselineAlignmentLinesUpFirstBaselinesOfDifferentFontSizes()
    {
        var pages = Layout("<div style='display:flex;align-items:baseline'><div style='font-size:24pt'>A</div><div>B</div>" +
            "</div><p>C</p>");
        // 24pt Courier: 28.8pt line, baseline 21.6pt below the top; the line is 21.6 + 7.2 tall.
        Assert.That(Run(pages, "A").Baseline, Is.EqualTo(500 - 20 - 21.6).Within(1e-9));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(500 - 20 - 21.6).Within(1e-9));
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(500 - 20 - 28.8 - 10.8).Within(1e-9));
    }

    [Test]
    public void OrderMovesAnItemAfterItsSiblings()
    {
        var pages = Layout("<div style='display:flex'><div style='order:2'>A</div><div>B</div></div>");
        Assert.That(Run(pages, "B").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, "A").X, Is.EqualTo(27.2).Within(LayoutUnit.Points));
    }

    [Test]
    public void AutoMarginsTakeTheFreeSpaceBeforeJustifyContent()
    {
        var pages = Layout("<div style='display:flex;justify-content:center'><div style='margin-left:auto'>A</div></div>");
        Assert.That(Run(pages, "A").X, Is.EqualTo(280 - 7.2).Within(LayoutUnit.Points));
    }

    [Test]
    public void PercentageWidthsResolveAgainstTheContainer()
    {
        var pages = Layout("<div style='display:flex'><div style='width:25%'>A</div><div style='flex-grow:1'>B</div></div>");
        Assert.That(Run(pages, "B").X, Is.EqualTo(20 + 65).Within(1e-9));
    }

    [Test]
    public void MaxWidthClampsAnItemAndItsTextWrapsInside()
    {
        var pages = Layout("<div style='display:flex;justify-content:space-between'><div style='min-width:100pt'>A</div>" +
            "<div style='max-width:30pt'>BB CC</div></div>");
        Assert.That(Run(pages, "BB").X, Is.EqualTo(250).Within(1e-9));
        Assert.That(Run(pages, "CC").X, Is.EqualTo(250).Within(1e-9));
        Assert.That(Run(pages, "CC").Baseline, Is.EqualTo(FirstBaseline - 14.4).Within(1e-9));
    }

    [Test]
    public void ContentAfterTheRowStartsBelowItsTallestItem()
    {
        var pages = Layout("<div style='display:flex'><div>A<br>A<br>A</div><div>B</div></div><p>C</p>");
        Assert.That(Run(pages, "C").Baseline, Is.EqualTo(FirstBaseline - 43.2).Within(1e-9));
    }

    [Test]
    public void AFixedHeightContainerStretchesItsItems()
    {
        var page = Layout("<div style='display:flex;height:50pt;align-items:center'><div>A</div>" +
            "<div style='align-self:stretch;background:#eeeeee'>B</div></div>")[0];
        Assert.That(page.PaintBoxes.Single().Height, Is.EqualTo(50).Within(1e-9));
        Assert.That(page.Runs.Single(run => run.Text == "A").Baseline, Is.EqualTo(FirstBaseline - (50 - 14.4) / 2).Within(1e-9));
    }

    [Test]
    public void ImagesAreStretchedToTheLineUnlessAligned()
    {
        var options = Page with
        {
            PageWidth = 400,
            Images = new Dictionary<string, PdfImage> { ["chart"] = PdfImage.FromBytes(JpegResourceTests.Bytes("rgb-420")) }
        };
        const string text = "<div>A<br>A<br>A<br>A<br>A</div>";
        var stretched = Layout($"<div style='display:flex'><img src='chart' style='width:60pt'>{text}</div>", options)[0].Images.Single();
        Assert.That(stretched.X, Is.EqualTo(20).Within(1e-9));
        Assert.That(stretched.Width, Is.EqualTo(60).Within(1e-9));
        Assert.That(stretched.Height, Is.EqualTo(72).Within(1e-9));
        var aligned = Layout($"<div style='display:flex;align-items:flex-start'><img src='chart' style='width:60pt'>{text}</div>",
            options)[0].Images.Single();
        Assert.That(aligned.Height, Is.EqualTo(30).Within(1e-9));
    }

    [Test]
    public void AnImageItemTakesItsMargins()
    {
        var options = Page with
        {
            PageWidth = 400,
            Images = new Dictionary<string, PdfImage> { ["chart"] = PdfImage.FromBytes(JpegResourceTests.Bytes("rgb-420")) }
        };
        string Row(string margin) => $"<div style='display:flex;align-items:flex-start'><img src='chart' style='width:60pt;{margin}'><div>A</div></div><div>B</div>";
        var plain = Layout(Row(""), options)[0];
        var moved = Layout(Row("margin:4pt 10pt 6pt 5pt"), options)[0];
        Assert.That(moved.Images.Single().X, Is.EqualTo(plain.Images.Single().X + 5).Within(1e-9));
        Assert.That(moved.Images.Single().Top, Is.EqualTo(plain.Images.Single().Top + 4).Within(1e-9));
        Assert.That(Run([moved], "A").X, Is.EqualTo(Run([plain], "A").X + 15).Within(1e-9));
        // The line is as tall as the image with its vertical margins, so the next block moves down by both.
        Assert.That(Run([plain], "B").Baseline - Run([moved], "B").Baseline, Is.EqualTo(10).Within(1e-9));
        var pushed = Layout(Row("margin-left:auto"), options)[0];
        Assert.That(pushed.Images.Single().X, Is.EqualTo(400 - 20 - 7.2 - 60).Within(LayoutUnit.Points));
    }

    [Test]
    public void AnSvgItemWithoutASizeFillsTheRowBesideItsMargins()
    {
        // WPT css-flexbox/svg-root-as-flex-item-003: a 150px row, a 50px margin, a 100px square.
        var svg = Layout("<div style='display:flex;width:112.5pt'><svg viewBox='0 0 200 200' style='margin-right:37.5pt;flex:1 0 auto'>"
            + "<rect width='100%' height='100%' fill='green'/></svg></div>")[0].Images.Single();
        Assert.That(svg.Width, Is.EqualTo(75).Within(1e-9));
        Assert.That(svg.Height, Is.EqualTo(75).Within(1e-9));
    }

    [Test]
    public void ARowOfShortItemsMovesWholeToTheNextPage()
    {
        var pages = Layout("<div style='height:440pt'></div><div style='display:flex'><div>A<br>A</div><div>B</div></div>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs, Is.Empty);
        Assert.That(Run(pages, "B", page: 1).Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
    }

    [Test]
    public void ARowABrowserWouldSplitIsSplitBetweenPages()
    {
        // 20pt are left: the four-line item keeps two orphans, so all of it moves to page 2,
        // while the one-line item stays at the bottom of page 1 (as Chrome splits each item).
        var pages = Layout("<div style='height:440pt'></div><div style='display:flex'><div>A<br>A<br>A<br>A</div><div>B</div></div>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(Run(pages, "B").Baseline, Is.EqualTo(FirstBaseline - 440).Within(1e-9));
        Assert.That(pages[0].Runs.Count(run => run.Text == "A"), Is.Zero);
        Assert.That(pages[1].Runs.Count(run => run.Text == "A"), Is.EqualTo(4));
        Assert.That(pages[1].Runs.First(run => run.Text == "A").Baseline, Is.EqualTo(FirstBaseline).Within(1e-9));
    }

    // A fixed-height box never fragments (as in block flow), so a row holding one taller than the
    // page still fails where Chrome would slice the box.
    [Test]
    public void ARowWithAFixedHeightItemTallerThanThePageFails()
        => Fails("<div style='display:flex'><div style='height:470pt'>A</div></div>", "FPDF1302");

    [Test]
    public void ItemsThatCannotShrinkToFitOverflowTheContainer()
    {
        // Each item keeps its 144pt min-content width; the second overflows the 260pt line.
        var pages = Layout($"<div style='display:flex'><div>{new string('A', 20)}</div><div>{new string('B', 20)}</div></div>");
        Assert.That(Run(pages, new string('A', 20)).X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(pages, new string('B', 20)).X, Is.EqualTo(164).Within(1e-9));
    }

    [Test]
    public void HtmlFlexIsANoOpWhenTheBodyFillsThePage()
    {
        const string body = "<body><p>This paragraph is longer than one full line of the page.</p></body>";
        Assert.That(Pdf("<html style='display:flex;justify-content:center;width:100%'>" + body + "</html>"),
            Is.EqualTo(Pdf("<html>" + body + "</html>")));
    }

    [Test]
    public void HtmlFlexCentringANarrowBodyFails()
        => Fails("<html style='display:flex;justify-content:center'><body><p>Short</p></body></html>", "FPDF1201");

    [TestCase("<div style='display:flex;flex-direction:column'><table><tr><td>A</td></tr></table></div>", "FPDF1201")]
    [TestCase("<div style='display:flex;flex-flow:column wrap;height:100pt'><div>A</div></div>", "FPDF1201")]
    [TestCase("<div style='display:flex;flex-wrap:wrap-reverse;align-items:last baseline'><div>A</div></div>", "FPDF1201")]
    [TestCase("<div style='display:flex;flex-wrap:wrap;align-content:baseline'><div>A</div></div>", "FPDF1202")]
    [TestCase("<div style='display:flex;flex-direction:sideways'><div>A</div></div>", "FPDF1202")]
    [TestCase("<p style='display:flex'>A</p>", "FPDF1201")]
    [TestCase("<div style='display:flex;justify-content:safe space-between'><div>A</div></div>", "FPDF1202")]
    [TestCase("<div style='display:flex;align-items:safe baseline'><div>A</div></div>", "FPDF1202")]
    [TestCase("<div style='display:flex'><div style='flex:1 auto 2'>A</div></div>", "FPDF1202")]
    [TestCase("<div style='display:flex'><div style='flex-grow:-1'>A</div></div>", "FPDF1202")]
    [TestCase("<div style='display:flex'><div style='order:1.5'>A</div></div>", "FPDF1202")]
    [TestCase("<style>.unused{flex-wrap:reverse}</style><p>A</p>", "FPDF1202")]
    public void UnsupportedFlexInputFailsWithoutOutput(string html, string code) => Fails(html, code);

    [TestCase("flex:none", 0, 0)]
    [TestCase("flex:auto", 1, 1)]
    [TestCase("flex:2", 2, 1)]
    [TestCase("flex:2 3", 2, 3)]
    [TestCase("flex:0 0 40pt", 0, 0)]
    [TestCase("flex:40pt", 1, 1)]
    public void FlexShorthandComputesItsFactors(string declaration, double grow, double shrink)
    {
        var root = HtmlDocumentReader.ReadTree(Reset + $"<div style='display:flex'><div style='{declaration}'>A</div></div>", Page, default);
        var item = (BlockNode)((BlockNode)root.Children[0]).Children[0];
        Assert.That(item.BoxStyle.Flex.Grow, Is.EqualTo(grow));
        Assert.That(item.BoxStyle.Flex.Shrink, Is.EqualTo(shrink));
    }

    [Test]
    public void FlexPropertiesOnBlocksOutsideFlexContainersChangeNothing()
        => Assert.That(Pdf("<div style='justify-content:center;align-items:center;gap:8pt;flex:1;order:2'><p>A</p></div>"),
            Is.EqualTo(Pdf("<div><p>A</p></div>")));

    [Test]
    public void EveryFlexItemChargesTheDisplayCommandBudget()
        => Fails("<div style='display:flex'><div>A</div><div>B</div></div>", "FPDF1401", Page with { MaxDisplayCommands = 1 });

    [Test]
    public void OverflowHiddenInsideReorderedFlexItemsPreservesClipRegions()
    {
        var page = Layout("<div style='display:flex'>"
            + "<div style='overflow:hidden;width:50pt;height:14pt;order:2'><div style='background:#eee'>A</div></div>"
            + "<div style='overflow:hidden;width:50pt;height:14pt;order:1'><div style='background:#ddd'>B</div></div></div>")[0];
        Assert.That(page.Clips, Has.Count.EqualTo(2));
        var boxA = page.PaintBoxes.Single(b => b.X == 70);
        var boxB = page.PaintBoxes.Single(b => b.X == 20);
        Assert.That(page.Clips[boxA.Clip - 1].X, Is.EqualTo(70).Within(1e-9));
        Assert.That(page.Runs[page.Clips[boxA.Clip - 1].RunStart].Text, Is.EqualTo("A"));
        Assert.That(page.Clips[boxB.Clip - 1].X, Is.EqualTo(20).Within(1e-9));
        Assert.That(page.Runs[page.Clips[boxB.Clip - 1].RunStart].Text, Is.EqualTo("B"));
    }
}
