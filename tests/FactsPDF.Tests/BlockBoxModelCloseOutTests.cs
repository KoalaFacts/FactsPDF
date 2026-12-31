using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Block box sizing and overflow as Chrome 158 prints them (Chrome reference pack c11, DejaVu Sans; the rules
/// pinned here are font independent, so they are measured with the built-in Courier, 7.2pt per character at
/// 12pt): the sizing keywords, percentage heights, max-height on every block host, table cell and row
/// heights, the table-part declarations Chrome ignores, rounded overflow clips and overflow-clip-margin.
/// </summary>
[TestFixture]
public sealed class BlockBoxModelCloseOutTests
{
    private const string Reset = "<style>html,body{margin:0}p,div,pre,ul,ol,h1,h2{margin:0}h1,h2{font-weight:normal}</style>";
    // Content area 260pt x 360pt.
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };
    private const double Char = 7.2;

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        var o = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, o, default), o, default);
    }

    // The painted boxes of the first page in the order they opened (outer boxes first).
    private static List<PaintedBox> Boxes(string html, PdfOptions? options = null) =>
        [.. Layout(html, options)[0].PaintBoxes.OrderBy(box => box.Order)];

    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Reset + html, output, options ?? Page);
        return output.ToArray();
    }

    private static string Content(string html) => Encoding.Latin1.GetString(Pdf(html));

    private static void Fails(string html, string code)
    {
        using var destination = new MemoryStream();
        destination.Write("PREVIOUS"u8);
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Reset + html, destination, Page));
        Assert.That(error!.Code, Is.EqualTo(code), error.Message);
        Assert.That(destination.ToArray(), Is.EqualTo("PREVIOUS"u8.ToArray()));
    }

    private static string Lines(int count) => string.Join("<br>", Enumerable.Range(1, count).Select(i => "line " + i));

    // ---- Sizing keywords (value.width.intrinsic; pack w-*)

    [TestCase("min-content", 10 * Char)]   // the widest word, gammadelta
    [TestCase("max-content", 21 * Char)]   // the whole text on one line
    [TestCase("-webkit-min-content", 10 * Char)]
    [TestCase("-webkit-max-content", 21 * Char)]
    public void IntrinsicKeywordsSizeTheBoxFromItsContent(string keyword, double width)
    {
        var box = Boxes($"<div style='width:{keyword};background:#fdd'>alpha beta gammadelta</div>")[0];
        Assert.That(box.Width, Is.EqualTo(width).Within(LayoutUnit.Points));
        Assert.That(box.X, Is.EqualTo(20).Within(LayoutUnit.Points));
    }

    [Test]
    public void FitContentIsMaxContentClampedToTheAvailableWidth()
    {
        Assert.That(Boxes("<div style='width:fit-content;background:#fdd'>alpha beta</div>")[0].Width,
            Is.EqualTo(10 * Char).Within(0.001), "pack w-fit-content-short: short text takes its max-content width");
        var text = string.Join(' ', Enumerable.Repeat("alpha beta gamma", 8));
        Assert.That(Boxes($"<div style='width:fit-content;background:#fdd'>{text}</div>")[0].Width,
            Is.EqualTo(260).Within(0.001), "pack w-fit-content-long: long text fills the containing block");
    }

    [TestCase("stretch")]
    [TestCase("-webkit-fill-available")]
    public void StretchFillsTheContainingBlockLessItsMargins(string keyword)
    {
        // Pack w-stretch: border box 300.75pt at x 30pt on a 360pt content box (Chrome snaps the 2pt border).
        var box = Boxes($"<div style='width:{keyword};margin:0 30pt;padding:0 10pt;border:2pt solid #f00;background:#fdd'>s</div>")[0];
        Assert.That(box.X, Is.EqualTo(50).Within(0.001));
        Assert.That(box.Width, Is.EqualTo(200).Within(0.001));
    }

    [Test]
    public void AKeywordNamesTheContentBoxWhateverBoxSizingSays()
    {
        // Pack w-intrinsic-edges: both border boxes are the widest word plus 26pt.
        var boxes = Boxes("<div style='width:min-content;padding:0 10pt;border:3pt solid #f00;background:#fdd'>alpha gammadelta</div>" +
            "<div style='width:min-content;padding:0 10pt;border:3pt solid #00f;box-sizing:border-box;background:#ddf'>alpha gammadelta</div>");
        Assert.That(boxes[0].Width, Is.EqualTo(10 * Char + 26).Within(0.001));
        Assert.That(boxes[1].Width, Is.EqualTo(10 * Char + 26).Within(0.001));
    }

    [Test]
    public void MinAndMaxWidthKeywordsConstrainTheWidth()
    {
        // Pack w-minmax-keywords: min-width:max-content beats a narrower width; max-width:min-content caps a wider one.
        var boxes = Boxes("<div style='width:50pt;min-width:max-content;background:#fdd'>alpha beta gamma</div>" +
            "<div style='width:200pt;max-width:min-content;background:#ddf'>alpha beta gamma</div>");
        Assert.That(boxes[0].Width, Is.EqualTo(16 * Char).Within(LayoutUnit.Points));
        Assert.That(boxes[1].Width, Is.EqualTo(5 * Char).Within(LayoutUnit.Points));
    }

    [Test]
    public void FitContentWithAutoMarginsCentresTheShrunkBox()
    {
        var box = Boxes("<div style='width:fit-content;margin:0 auto;background:#fdd'>centred shrink</div>")[0];
        Assert.That(box.Width, Is.EqualTo(14 * Char).Within(LayoutUnit.Points));
        Assert.That(box.X, Is.EqualTo(20 + (260 - 14 * Char) / 2).Within(LayoutUnit.Points));
    }

    [Test]
    public void NestedBlocksContributeTheirMarginBoxes()
    {
        // Pack w-intrinsic-nested: outer = nested text + 12pt padding + 3pt border + 18pt margins.
        var boxes = Boxes("<div style='width:max-content;background:#fdd'><div style='padding:0 6pt;border:1.5pt solid #00f;" +
            "margin:0 9pt;background:#ddf'>nested line text</div><p>short</p></div>");
        Assert.That(boxes[0].Width, Is.EqualTo(16 * Char + 33).Within(LayoutUnit.Points));
        Assert.That(boxes[1].X, Is.EqualTo(29).Within(LayoutUnit.Points));
    }

    [Test]
    public void AListSizedByItsContentKeepsItsMarkerPadding()
    {
        // Pack w-intrinsic-list: the ul's 40px padding plus its widest item.
        var box = Boxes("<ul style='width:max-content;background:#fdd'><li>first item</li><li>second longer item</li></ul>")[0];
        Assert.That(box.Width, Is.EqualTo(30 + 18 * Char).Within(LayoutUnit.Points));
    }

    [TestCase("<div style='display:flex'><div style='width:min-content'>A</div></div>")]
    [TestCase("<svg width='10' height='10' style='width:max-content'></svg>")]
    [TestCase("<table style='width:fit-content'><tr><td>A</td></tr></table>")]
    [TestCase("<table><tr><td style='width:min-content'>A</td></tr></table>")]
    public void KeywordsOutsideBlockBoxesFailExplicitly(string html) => Fails(html, "FPDF1202");

    [TestCase(40)]
    [TestCase(100)]
    public void DeeplyNestedContentSizedBoxesStayLinear(int depth)
    {
        // Each box is measured once per layout pass (FlexLayout.Intrinsic.Cache); measuring a box's
        // content twice per level would take 2^depth steps and never finish.
        var keywords = new[] { "min-content", "fit-content", "max-content" };
        var html = string.Concat(Enumerable.Range(0, depth).Select(i => $"<div style='width:{keywords[i % 3]};padding-left:1pt'>"))
            + "alpha beta" + string.Concat(Enumerable.Repeat("</div>", depth));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var o = Page with { MaxDepth = 256 };
        var pages = TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, o, limit.Token), o, limit.Token);
        Assert.That(pages.SelectMany(page => page.Runs).Select(run => run.Text.Trim()), Is.EqualTo(new[] { "alpha", "beta" }),
            "the innermost box is min-content wide only at every third level, so the words wrap");
    }

    // ---- Percentage heights (css.height, css.min-height, css.max-height; pack h-pct-*)

    [Test]
    public void APercentageOfADefiniteHeightResolves()
    {
        Assert.That(Boxes("<div style='height:200pt'><div style='height:50%;background:#ddf'>c</div></div>")[0].Height,
            Is.EqualTo(100).Within(0.001), "h-pct-definite");
        Assert.That(Boxes("<div style='height:200pt'><div style='height:calc(50% - 10pt);background:#ddf'>c</div></div>")[0].Height,
            Is.EqualTo(90).Within(0.001), "h-pct-calc");
        Assert.That(Boxes("<div style='height:200pt'><div style='height:50%'><div style='height:50%;background:#ddf'>g</div></div></div>")[0].Height,
            Is.EqualTo(50).Within(0.001), "h-pct-nested");
        Assert.That(Boxes("<div style='height:200pt;padding:20pt;box-sizing:border-box'><div style='height:50%;background:#ddf'>c</div></div>")[0].Height,
            Is.EqualTo(80).Within(0.001), "h-pct-parent-borderbox: the basis is the parent's content box");
        Assert.That(Boxes("<div style='height:200pt'><div style='min-height:50%;background:#ddf'>c</div></div>")[0].Height,
            Is.EqualTo(100).Within(0.001), "h-pct-min");
    }

    [Test]
    public void APercentageOfAnIndefiniteHeightActsAsAuto()
    {
        var natural = Boxes("<div style='background:#ddf'>c</div>")[0].Height;
        Assert.That(Boxes("<div>parent<div style='height:50%;background:#ddf'>c</div></div>")[0].Height,
            Is.EqualTo(natural).Within(0.001), "h-pct-auto-parent");
        Assert.That(Boxes("<div style='min-height:200pt'><div style='height:50%;background:#ddf'>c</div></div>")[0].Height,
            Is.EqualTo(natural).Within(0.001), "h-pct-minheight-parent: min-height does not make a height definite");
        Assert.That(Boxes("<div style='height:200pt'><div><div style='height:50%;background:#ddf'>c</div></div></div>")[0].Height,
            Is.EqualTo(natural).Within(0.001), "h-pct-auto-middle");
        Assert.That(Boxes("<style>body{height:100%}</style><div style='height:50%;background:#ddf'>c</div>")[0].Height,
            Is.EqualTo(natural).Within(0.001), "h-pct-body-only: html's height is auto");
        Assert.That(Boxes("<style>html{height:100%}</style><div style='height:50%;background:#ddf'>c</div>")[0].Height,
            Is.EqualTo(natural).Within(0.001), "h-pct-html-only: body's height is auto");
    }

    // Compared with Chrome on 12 pages: a width on html that is the page area's own changes nothing.
    [TestCase("html{width:100%}")]
    [TestCase("html{width:210mm}")]
    [TestCase("@media print{html,body{width:210mm;height:297mm}}")]
    [TestCase("html{width:794px}")]
    public void AWidthOnHtmlThatIsThePageAreasChangesNothing(string css)
    {
        var a4 = new PdfOptions { PageWidth = 210 * 72 / 25.4, PageHeight = 297 * 72 / 25.4, Margin = 0 };
        const string body = "<div style='border:2px solid #333'>box</div><p style='text-align:right'>right</p>";
        var plain = Layout(body, a4)[0];
        var sized = Layout("<style>" + css + "</style>" + body, a4)[0];
        Assert.That(sized.Runs.Select(run => (run.X, run.Baseline)), Is.EqualTo(plain.Runs.Select(run => (run.X, run.Baseline))));
        Assert.That(sized.PaintBoxes.Select(box => (box.X, box.Width)), Is.EqualTo(plain.PaintBoxes.Select(box => (box.X, box.Width))));
    }

    [TestCase("html{width:793px}")]
    [TestCase("html{width:150mm}")]
    [TestCase("html{width:250mm}")]
    [TestCase("html{width:50%}")]
    public void AnyOtherWidthOnHtmlIsRefused(string css)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Pdf("<style>" + css + "</style><p>x</p>",
            new PdfOptions { PageWidth = 210 * 72 / 25.4, PageHeight = 297 * 72 / 25.4, Margin = 0 }))!.Code, Is.EqualTo("FPDF1201"));

    [Test]
    public void HtmlAndBodyAtFullHeightMakeThePageAreaTheBasis()
    {
        // Pack h-pct-root: 50% of the page area (Chrome's print initial containing block).
        Assert.That(Boxes("<style>html,body{height:100%}</style><div style='height:50%;background:#ddf'>half</div>")[0].Height,
            Is.EqualTo(180).Within(0.001));
    }

    [Test]
    public void AMaximumPercentageCapsTheBoxAndTheSiblingFollowsTheCap()
    {
        // Pack h-pct-max: the box ends at 50pt, its text overflows and the sibling starts at the cap.
        var boxes = Boxes($"<div style='height:200pt'><div style='max-height:25%;background:#ddf'>{Lines(10)}</div>" +
            "<div style='background:#cfc'>sibling</div></div>");
        Assert.That(boxes[0].Height, Is.EqualTo(50).Within(0.001));
        Assert.That(boxes[1].Top, Is.EqualTo(boxes[0].Top + 50).Within(0.001));
    }

    [TestCase("<div style='display:flex'><div style='height:50%'>A</div></div>")]
    [TestCase("<div style='height:100pt'><div style='display:flex;height:50%'><div>A</div></div></div>")]
    [TestCase("<table><tr><td><div style='height:50%'>A</div></td></tr></table>")]
    [TestCase("<div style='display:flex'><div style='max-height:20pt'>A</div></div>")]
    public void PercentagesWhoseBasisIsNotModelledFailExplicitly(string html) => Fails(html, "FPDF1201");

    [TestCase("<svg width='10' height='10' style='height:50%'></svg>")]
    [TestCase("<table><tr><td style='height:50%'>A</td></tr></table>")]
    public void PercentageImageAndCellHeightsStillFail(string html) => Fails(html, "FPDF1202");

    // ---- max-height and height on every block host (pack h-max-*, h-on-*)

    [Test]
    public void MaxHeightCapsAPanelAndWhatFollowsStartsBelowTheCap()
    {
        var boxes = Boxes($"<div style='max-height:40pt;background:#fdd'>{Lines(6)}</div><div style='background:#cfc'>after</div>");
        Assert.That(boxes[0].Height, Is.EqualTo(40).Within(0.001), "h-max-visible");
        Assert.That(boxes[1].Top, Is.EqualTo(boxes[0].Top + 40).Within(0.001));
        var natural = Boxes($"<div style='background:#fdd'>{Lines(2)}</div>")[0].Height;
        Assert.That(Boxes($"<div style='max-height:200pt;background:#fdd'>{Lines(2)}</div>")[0].Height,
            Is.EqualTo(natural).Within(0.001), "h-max-larger: a cap above the content changes nothing");
        Assert.That(Boxes("<div style='min-height:60pt;max-height:30pt;background:#fdd'>x</div>")[0].Height,
            Is.EqualTo(60).Within(0.001), "h-min-max-conflict: min-height wins");
        Assert.That(Boxes($"<div style='max-height:40pt;padding:10pt;border:2pt solid #f00;box-sizing:border-box;background:#fdd'>{Lines(6)}</div>")[0].Height,
            Is.EqualTo(40).Within(0.001), "bs-max-height: border-box counts padding and border inside the cap");
    }

    [Test]
    public void ACappedHiddenBoxClipsAndNeverAddsAPage()
    {
        var pages = Layout($"<div style='max-height:40pt;overflow:hidden;background:#fdd'>{Lines(60)}</div><div>after</div>");
        Assert.That(pages, Has.Count.EqualTo(1), "h-max-hidden: cut-off lines create no page");
        Assert.That(pages[0].Clips.Single().Height, Is.EqualTo(40).Within(0.001));
    }

    [Test]
    public void HeightsApplyToParagraphsListsListItemsAndBody()
    {
        // Pack h-on-p, h-on-list, h-on-dl, h-on-body.
        var p = Boxes("<p style='height:30pt;background:#fdd'>para</p><h1 style='max-height:20pt;background:#ddf'>Heading big</h1>");
        Assert.That(p[0].Height, Is.EqualTo(30).Within(0.001));
        Assert.That(p[1].Height, Is.EqualTo(20).Within(0.001));
        var list = Boxes("<ul style='height:80pt;background:#fdd'><li style='min-height:30pt;background:#ddf'>one</li>" +
            "<li style='max-height:10pt;background:#cfc'>two<br>lines</li></ul>");
        Assert.That(list.Select(box => box.Height), Is.EqualTo(new[] { 80d, 30d, 10d }).Within(0.001));
        var body = Boxes("<style>body{height:100pt;border:2pt solid #f00}</style>body text")[0];
        Assert.That(body.Height, Is.EqualTo(103).Within(0.001));
        Assert.That(Boxes("<div style='min-height:auto;background:#fdd'>a</div>")[0].Height,
            Is.EqualTo(Boxes("<div style='background:#fdd'>a</div>")[0].Height).Within(0.001), "h-min-auto");
    }

    [Test]
    public void ACappedBoxWhoseContentRunsOntoAnotherPageFailsExplicitly()
        => Fails($"<div style='max-height:300pt'>{Lines(60)}</div><div>after</div>", "FPDF1302");

    [Test]
    public void HeightOnInlineTextChangesNothing()
        => Assert.That(Pdf("<p>a <span style='height:50pt;min-height:50pt;max-height:1pt'>span</span> b</p>"),
            Is.EqualTo(Pdf("<p>a <span>span</span> b</p>")));

    // ---- Table cells and rows (pack h-td, h-tr, h-td-minmax, h-tr-minmax, tw-tr-width, ovf-tr-tbody)

    [Test]
    public void ACellHeightIsAMinimumRowHeightPlusItsPadding()
    {
        // Pack h-td: the row is 40pt plus the cells' 1px top and bottom padding.
        var pages = Layout("<table style='border-spacing:0'><tr><td style='height:40pt;background:#ddf'>A</td><td>B</td></tr></table><div>after</div>");
        var cell = pages[0].PaintBoxes.Single(box => box.Style.BackgroundColor.HasValue);
        Assert.That(cell.Height, Is.EqualTo(41.5).Within(0.001));
    }

    [Test]
    public void ARowHeightIsTheRowsMinimumHeight()
    {
        // Pack h-tr: the row's border box is 40pt.
        var pages = Layout("<table style='border-spacing:0'><tr style='height:40pt'><td style='background:#ddf'>A</td></tr></table>");
        var cell = pages[0].PaintBoxes.Single(box => box.Style.BackgroundColor.HasValue);
        Assert.That(cell.Height, Is.EqualTo(40).Within(0.001));
    }

    [TestCase("<td style='min-height:40pt;max-height:5pt'>A</td>")]
    [TestCase("<td>A</td>", "style='min-height:40pt'")]
    [TestCase("<td>A</td>", "style='max-height:5pt'")]
    [TestCase("<td>A</td>", "style='width:300pt;min-width:300pt;max-width:10pt'")]
    [TestCase("<td>A</td>", "style='overflow:hidden;overflow-clip-margin:4pt'")]
    public void DeclarationsChromeIgnoresOnTablePartsChangeNothing(string cell, string rowStyle = "")
    {
        var plain = Pdf("<table style='border-spacing:0'><tr><td>A</td></tr></table>");
        Assert.That(Pdf($"<table style='border-spacing:0'><tr {rowStyle}>{cell}</tr></table>"), Is.EqualTo(plain));
    }

    [Test]
    public void OverflowOnRowGroupsAndColumnsChangesNothing()
    {
        var plain = Pdf("<table style='border-spacing:0'><colgroup><col></colgroup><tbody><tr><td>A</td></tr></tbody></table>");
        Assert.That(Pdf("<table style='border-spacing:0'><colgroup style='overflow:hidden'><col style='overflow:clip'></colgroup>" +
            "<tbody style='overflow:hidden;width:10pt'><tr><td>A</td></tr></tbody></table>"), Is.EqualTo(plain));
    }

    // ---- Rounded clips and overflow-clip-margin (css.overflow; pack ovf-radius-*, ovf-clip-margin-*)

    private const string Overflowing = "<div style='background:#00f;width:300pt;height:120pt'>x</div>";

    [Test]
    public void ARoundedOverflowBoxClipsToItsInnerRadius()
    {
        // Pack ovf-radius-hidden: the clip path's corners are 15pt - 3pt = 12pt.
        foreach (var overflow in new[] { "hidden", "clip" })
        {
            var html = $"<div style='width:200pt;height:80pt;border:3pt solid #f00;border-radius:15pt;overflow:{overflow}'>{Overflowing}</div>";
            var clip = Layout(html)[0].Clips.Single();
            Assert.That(clip.Radii, Is.EqualTo(new CornerRadii(12, 12, 12, 12, 12, 12, 12, 12)));
            Assert.That((clip.X, clip.Top, clip.Width, clip.Height), Is.EqualTo((23d, 23d, 200d, 80d)));
            Assert.That(Content(html), Does.Contain(" c\n").And.Contain("h W n"));
        }
    }

    [Test]
    public void OneClippingAxisClipsToStraightEdgesDespiteTheRadius()
    {
        // Pack ovf-radius-clip-x: a plain rectangle unbounded vertically.
        var clip = Layout($"<div style='width:200pt;height:80pt;border:3pt solid #f00;border-radius:15pt;overflow-x:clip'>{Overflowing}</div>")[0]
            .Clips.Single();
        Assert.That(clip.Radii.Any, Is.False);
        Assert.That(clip.ClipY, Is.False);
    }

    // The box's padding box starts at (20, 20) and is 200pt x 60pt (plus any padding).
    [TestCase("overflow:clip;overflow-clip-margin:10pt", 10d, 10d, 220d, 80d)]
    [TestCase("overflow:clip;padding:10pt;overflow-clip-margin:content-box 5pt", 25d, 25d, 210d, 70d)]
    [TestCase("overflow:clip;border:4pt solid #f00;overflow-clip-margin:border-box", 20d, 20d, 207.5d, 67.5d)]
    [TestCase("overflow:hidden;overflow-clip-margin:10pt", 20d, 20d, 200d, 60d)]
    public void ClipMarginMovesAndOutsetsTheClipEdge(string style, double x, double top, double width, double height)
    {
        // Pack ovf-clip-margin, ovf-clip-margin-content, ovf-clip-margin-border, ovf-clip-margin-hidden
        // (Chrome then intersects the result with the page area, which these values leave out).
        var clip = Layout($"<div style='width:200pt;height:60pt;{style}'>{Overflowing}</div>")[0].Clips.Single();
        Assert.That((clip.X, clip.Top, clip.Width, clip.Height), Is.EqualTo((x, top, width, height)));
    }

    [Test]
    public void AClipMarginGrowsTheRoundedCorners()
    {
        // Pack ovf-clip-margin-radius: 10pt radius plus a 10pt margin.
        var clip = Layout($"<div style='width:200pt;height:60pt;border-radius:10pt;overflow:clip;overflow-clip-margin:10pt'>{Overflowing}</div>")[0]
            .Clips.Single();
        Assert.That(clip.Radii, Is.EqualTo(new CornerRadii(20, 20, 20, 20, 20, 20, 20, 20)));
    }

    [TestCase("overflow-clip-margin:-1pt")]
    [TestCase("overflow-clip-margin:10%")]
    [TestCase("overflow-clip-margin:margin-box")]
    [TestCase("overflow-clip-margin:4pt 5pt")]
    public void InvalidClipMarginsFail(string declaration) => Fails($"<div style='{declaration}'>x</div>", "FPDF1202");

    [Test]
    public void ScrollbarsStillFailExplicitly()
    {
        // Chrome prints scrollbars for overflow:scroll and for an overflowing auto axis (pack ovf-scroll*,
        // ovf-auto-*, ovf-hidden-visible), and their look differs by platform.
        Fails("<div style='overflow:scroll'>x</div>", "FPDF1201");
        Fails($"<div style='height:20pt;overflow-x:hidden'>{Lines(6)}</div>", "FPDF1201");
    }
}
