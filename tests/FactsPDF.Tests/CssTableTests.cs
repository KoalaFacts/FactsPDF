using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// display:table, table-row and table-cell on report panels (CssTable), compared with Chrome sample by sample
/// (28 pages). A table made of panels is the table the same markup with table, tr and td makes once the
/// user-agent rules of those elements are taken away, so most cases compare the two byte for byte.
/// </summary>
[TestFixture]
public sealed class CssTableTests
{
    private const string Css = "<style>html,body{margin:0}body{font-size:16px;line-height:20px}div,p{margin:0}"
        + ".t{display:table}.r{display:table-row}.c{display:table-cell;vertical-align:top}.b{border:1px solid #333}.p{padding:6px 10px}"
        // What the user-agent sheet adds to a table element and its cells, undone.
        + "table{border-spacing:0;box-sizing:content-box}td{padding:0;vertical-align:top}</style>";
    private static readonly PdfOptions Page = new() { PageWidth = 400, PageHeight = 500, Margin = 15 };

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Css + html, output, Page);
        return output.ToArray();
    }

    private static LayoutPage Layout(string html)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + html, Page, default), Page, default)[0];

    private static PlacedText Run(LayoutPage page, string text) => page.Runs.First(run => run.Text.Contains(text, StringComparison.Ordinal));

    // Where every run and painted box lies.
    private static string Geometry(string html)
    {
        var page = Layout(html);
        return string.Join('|', page.Runs.Select(run => FormattableString.Invariant($"{run.Text}@{run.X:F2},{run.Baseline:F2}"))
            .Concat(page.PaintBoxes.OrderBy(box => (box.Top, box.X, box.Width, box.Height))
                .Select(box => FormattableString.Invariant($"[{box.X:F2},{box.Top:F2},{box.Width:F2},{box.Height:F2},{box.Style.BackgroundColor}]"))));
    }

    private static string Code(string html) => Assert.Throws<FactsPdfException>(() => Pdf(html))!.Code;

    [Test]
    public void RowsAndCellsLayOutLikeATableElements()
        => Assert.That(Geometry("<div class='t' style='width:100%'><div class='r'><div class='c b p'>a</div><div class='c b p'>bb</div></div>"
                + "<div class='r'><div class='c b p'>ccc ccc</div><div class='c b p'>d</div></div></div><p>after</p>"),
            Is.EqualTo(Geometry("<table style='width:100%'><tr><td class='b p'>a</td><td class='b p'>bb</td></tr>"
                + "<tr><td class='b p'>ccc ccc</td><td class='b p'>d</td></tr></table><p>after</p>")));

    [Test]
    public void CellsWithoutARowShareOne()
        => Assert.That(Geometry("<div class='t' style='width:100%'><div class='c b p' style='width:33.33%'>one</div><div class='c b p'>two</div></div>"),
            Is.EqualTo(Geometry("<table style='width:100%'><tr><td class='b p' style='width:33.33%'>one</td><td class='b p'>two</td></tr></table>")));

    [Test]
    public void ThereIsNoCellPaddingOrSpacingUnlessTheAuthorSetsIt()
    {
        var page = Layout("<div class='t'><div class='c'>one</div><div class='c'>two</div></div>");
        Assert.That(Run(page, "one").X, Is.EqualTo(15).Within(0.001));
        Assert.That(Run(page, "two").X, Is.EqualTo(15 + Run(page, "one").Width).Within(LayoutUnit.Points));
        var spaced = Layout("<div class='t' style='border-spacing:10px'><div class='c'>one</div><div class='c'>two</div></div>");
        Assert.That(Run(spaced, "one").X, Is.EqualTo(15 + 7.5).Within(0.001));
    }

    [Test]
    public void OrdinaryContentIsOneCellAsWideAsItsContent()
    {
        var page = Layout("<div class='t b p'>plain content</div>");
        var box = page.PaintBoxes.OrderBy(painted => painted.Order).First();
        Assert.That(box.Width, Is.EqualTo(Run(page, "plain").Width + 0.75 * 22).Within(0.01));
        Assert.That(Run(page, "plain").X, Is.EqualTo(15 + 0.75 * 11).Within(0.001));
    }

    [Test]
    public void AShortRowIsFilledWithEmptyCells()
        => Assert.That(Geometry("<div class='t' style='width:100%'><div class='r'><div class='c b p'>a</div></div>"
                + "<div class='r'><div class='c b p'>b</div><div class='c b p'>c</div></div></div>"),
            Is.EqualTo(Geometry("<table style='width:100%'><colgroup><col><col></colgroup><tr><td class='b p'>a</td></tr>"
                + "<tr><td class='b p'>b</td><td class='b p'>c</td></tr></table>")));

    [Test]
    public void MiddleAndBottomPlaceACellsContentInItsRow()
    {
        var page = Layout("<div class='t' style='width:100%'><div class='c' style='vertical-align:middle'>mid</div>"
            + "<div class='c'>tall<br>tall<br>tall</div><div class='c' style='vertical-align:bottom'>low</div></div>");
        var top = Run(page, "tall").Baseline;
        Assert.That(top - Run(page, "mid").Baseline, Is.EqualTo(15).Within(0.001));
        Assert.That(top - Run(page, "low").Baseline, Is.EqualTo(30).Within(0.001));
    }

    [Test]
    public void NegativeSideMarginsWidenTheTable()
    {
        var page = Layout("<div style='padding:0 30px'><div class='t' style='margin-left:-15px;margin-right:-15px;width:100%'>"
            + "<div class='c b'>a</div><div class='c b'>bb</div></div></div>");
        var box = page.PaintBoxes.OrderBy(painted => painted.Order).First();
        // The content box is 370pt less 60px; the table starts 15px left of it.
        Assert.That(box.X, Is.EqualTo(15 + 22.5 - 11.25).Within(0.001));
    }

    [Test]
    public void ACellContainsItsFloatsAndIgnoresMarginsAndMinHeight()
    {
        Assert.That(Pdf("<div class='t' style='width:100%'><div class='c' style='margin:20px;min-height:90px;position:relative'>cell</div>"
                + "<div class='c'>x</div></div><p>after</p>"),
            Is.EqualTo(Pdf("<div class='t' style='width:100%'><div class='c'>cell</div><div class='c'>x</div></div><p>after</p>")));
        var page = Layout("<div class='t' style='width:100%'><div class='c'><div style='float:left;width:40%'>float<br>two</div></div>"
            + "<div class='c'>x</div></div><p>after</p>");
        Assert.That(Run(page, "float").Baseline - Run(page, "after").Baseline, Is.EqualTo(30).Within(0.001));
    }

    [Test]
    public void ARowsBackgroundShowsThroughItsCells()
        => Assert.That(Geometry("<div class='t'><div class='r' style='background:#ffd'><div class='c p'>a</div><div class='c p' style='background:#dff'>b</div></div></div>"),
            Is.EqualTo(Geometry("<table><tr style='background:#ffd'><td class='p'>a</td><td class='p' style='background:#dff'>b</td></tr></table>")));

    [Test]
    public void BaselineIsWhatALaterDeclarationRestores()
        => Assert.That(Code("<div class='t'><div class='c'>a</div><div class='c' style='vertical-align:baseline'>b</div></div>"), Is.EqualTo("FPDF1201"));

    [TestCase("<div class='t'><div style='display:table-cell'>a</div><div style='display:table-cell'>b</div></div>", "FPDF1201")]
    [TestCase("<div><div class='c'>a cell without a table</div></div>", "FPDF1201")]
    [TestCase("<div class='t'><div class='c'>a</div>text<div class='c'>b</div></div>", "FPDF1201")]
    // A row or cell hidden on its own, and an outline around a row.
    [TestCase("<div class='t'><div class='r' style='visibility:hidden'><div class='c'>a</div></div></div>", "FPDF1201")]
    [TestCase("<div class='t'><div class='r'><div class='c' style='visibility:hidden'>a</div></div></div>", "FPDF1201")]
    [TestCase("<div class='t'><div class='r' style='outline:2px solid'><div class='c'>a</div></div></div>", "FPDF1201")]
    [TestCase("<table><tr style='outline:2px solid'><td>a</td></tr></table>", "FPDF1201")]
    [TestCase("<span class='c'>a</span>", "FPDF1202")]
    [TestCase("<p class='t'>a</p>", "FPDF1202")]
    [TestCase("<div class='t' style='float:left;width:50%'><div class='c'>a</div></div>", "FPDF1201")]
    [TestCase("<table><tr><td><div class='t' style='float:left'><div class='c'>a</div></div></td></tr></table>", "FPDF1201")]
    [TestCase("<div class='t'><div class='c' style='max-width:50%'>a</div></div>", "FPDF1302")]
    [TestCase("<div class='t'><div class='c' style='position:relative;top:5px'>a</div></div>", "FPDF1201")]
    [TestCase("<div style='position:relative'><div class='t'><div class='c'><div style='position:absolute;top:0'>a</div></div></div></div>", "FPDF1202")]
    public void WhatIsNotLaidOutLikeChromeIsRefused(string html, string code)
        => Assert.That(Code(html), Is.EqualTo(code));

    // Compared with Chrome: rows without content have no heights to share the table's height by, so they
    // share it equally, and a table without rows is still a box of its height.
    [TestCase("<div class='t' style='width:100px;height:100px;background:#080'></div><p>after</p>", 75)]
    [TestCase("<div class='t' style='width:100px;height:100px'><div class='r'><div class='c' style='background:#080'></div></div></div><p>after</p>", 75)]
    [TestCase("<table style='width:100px;height:100px'><tr><td style='background:#080'></td></tr></table><p>after</p>", 75)]
    [TestCase("<table style='width:100px;height:100px'><tr><td style='background:#080'></td></tr><tr><td></td></tr></table><p>after</p>", 37.5)]
    public void EmptyRowsShareTheHeightOfTheTable(string html, double height)
    {
        var page = Layout(html);
        Assert.That(page.PaintBoxes.Single(box => box.Height > 0).Height, Is.EqualTo(height).Within(0.01));
        Assert.That(Run(page, "after").Baseline, Is.EqualTo(Run(Layout("<div style='height:100px'></div><p>after</p>"), "after").Baseline).Within(0.01));
    }

    [Test]
    public void AHiddenTableHidesItsRowsAndCells()
        => Assert.That(Layout("<div class='t' style='visibility:hidden'><div class='r'><div class='c'>a</div></div></div><p>after</p>").Runs.Select(run => run.Text),
            Is.EqualTo(new[] { "after" }));

    // Compared with Chrome on 11 pages: white space directly in a table or row box makes no box.
    [TestCase("<div class='t'><span>a</span> <span>b</span></div>", "<div class='t'><span>a</span><span>b</span></div>")]
    [TestCase("<div class='t' style='white-space:pre'><span>a</span>\n <span>b</span></div>", "<div class='t' style='white-space:pre'><span>a</span><span>b</span></div>")]
    [TestCase("<div class='t'><div class='r'><span>a</span> <span>b</span></div></div>", "<div class='t'><div class='r'><span>a</span><span>b</span></div></div>")]
    public void WhiteSpaceDirectlyInATableOrRowBoxSeparatesNothing(string spaced, string joined)
        => Assert.That(Geometry(spaced), Is.EqualTo(Geometry(joined)));

    [TestCase("<div class='t'><span>a</span> b</div>", "<div class='t'><span>a</span>b</div>")]
    [TestCase("<div class='t'><span>a </span><span>b</span></div>", "<div class='t'><span>a</span><span>b</span></div>")]
    [TestCase("<div class='t'><div class='r'><div class='c'><span>a</span> <span>b</span></div></div></div>", "<div class='t'><div class='r'><div class='c'><span>a</span><span>b</span></div></div></div>")]
    public void OtherWhiteSpaceInATableBoxStillSeparates(string spaced, string joined)
        => Assert.That(Geometry(spaced), Is.Not.EqualTo(Geometry(joined)));

    [Test]
    public void DirectlyInATableCellItIsTheCellsBlockContent()
        => Assert.That(Geometry("<table style='width:100%'><tr><td><div class='t b'><div class='c p'>a</div></div>after</td><td>x</td></tr></table>"),
            Is.EqualTo(Geometry("<table style='width:100%'><tr><td><div><div class='t b'><div class='c p'>a</div></div></div>after</td><td>x</td></tr></table>")));

    // Compared with Chrome on 7 pages: a floated table is a float as wide as its content with the table in it.
    [Test]
    public void AFloatedTableIsAFloatAroundTheTable()
        => Assert.That(Geometry("<div style='overflow:hidden'><div class='t b' style='float:left;margin:4px 10px;padding:5px'>table</div><div style='float:right'>right</div></div><p>after</p>"),
            Is.EqualTo(Geometry("<div style='overflow:hidden'><div style='float:left;margin:4px 10px'><div class='t b' style='padding:5px'>table</div></div><div style='float:right'>right</div></div><p>after</p>")));

    // Compared with Chrome on 4 pages. A table that follows floats without clearing them counts beside them when the
    // box around both is sized from its content, though it stands below them once the box is that wide.
    [Test]
    public void ATableAfterFloatsWidensTheBoxAroundBothByItsOwnWidth()
    {
        const string floats = "<div style='float:left;width:100px'>one</div><div style='float:left;width:60px'>two</div>";
        static string Inner(string style) => $"<div class='t' style='width:100%;{style}background:#cde'><div class='c'><div style='width:80px'>in</div></div></div>";
        double Width(string html) => Layout(html).PaintBoxes.Max(box => box.Width);
        Assert.That(Width($"<div class='t b'>{floats}{Inner("")}</div>"), Is.EqualTo(1.5 + 180).Within(0.01));
        Assert.That(Width($"<div class='t b'>{floats}{Inner("clear:both;")}</div>"), Is.EqualTo(1.5 + 120).Within(0.01));
        Assert.That(Width($"<div class='b' style='float:left'>{floats}{Inner("")}</div>"), Is.EqualTo(1.5 + 180).Within(0.01));
    }

    // Compared with Chrome on 3 pages. At 13px the line box is a whole number of pixels and the estimate of the text's
    // ink a fraction more, which is no overlap of the next line of floats.
    [Test]
    public void LinesOfFloatsInACellMayMeetByLessThanHalfAPixel()
    {
        static string Rows(string size) => $"<div class='t' style='font-size:{size};line-height:normal;width:300px'>"
            + string.Concat(Enumerable.Range(0, 3).Select(i => $"<div style='width:100%'><div style='float:left;width:40%;background:#cde'>name {i}</div><div style='float:left;width:60%;background:#fe9'>{i}000</div></div>"))
            + "</div>";
        Assert.That(Pdf(Rows("13px")), Is.Not.Empty);
        Assert.That(Pdf(Rows("17px")), Is.Not.Empty);
        // Text that really reaches the next line of floats is still refused.
        Assert.That(Code(Rows("13px").Replace("line-height:normal", "line-height:9px")), Is.EqualTo("FPDF1201"));
    }

    [Test]
    public void TablesOfBothKindsNestToTheSameDepth()
    {
        static string Nest(int depth) => string.Concat(Enumerable.Repeat("<div class='t' style='height:40px'><div class='c'>", depth))
            + "x" + string.Concat(Enumerable.Repeat("</div></div>", depth));
        Assert.That(Pdf(Nest(HtmlDocumentReader.MaxTableNesting)), Is.Not.Empty);
        Assert.That(Code(Nest(HtmlDocumentReader.MaxTableNesting + 1)), Is.EqualTo("FPDF1003"));
        Assert.That(Code(Nest(40)), Is.EqualTo("FPDF1003"));
        // A table element counts with the display:table boxes around and inside it.
        static string Mixed(int boxes, int tables) => string.Concat(Enumerable.Repeat("<div class='t' style='height:40px'><div class='c'>", boxes))
            + string.Concat(Enumerable.Repeat("<table><tr><td>", tables)) + "x" + string.Concat(Enumerable.Repeat("</td></tr></table>", tables))
            + string.Concat(Enumerable.Repeat("</div></div>", boxes));
        Assert.That(Pdf(Mixed(4, HtmlDocumentReader.MaxTableNesting - 4)), Is.Not.Empty);
        Assert.That(Code(Mixed(4, HtmlDocumentReader.MaxTableNesting - 3)), Is.EqualTo("FPDF1003"));
        static string Outside(int tables, string inner) => string.Concat(Enumerable.Repeat("<table><tr><td><div>", tables)) + inner
            + string.Concat(Enumerable.Repeat("</div></td></tr></table>", tables));
        const string two = "<div class='t'><div class='c'><div class='t'><div class='c'>x</div></div></div></div>";
        Assert.That(Pdf(Outside(HtmlDocumentReader.MaxTableNesting - 2, two)), Is.Not.Empty);
        Assert.That(Code(Outside(HtmlDocumentReader.MaxTableNesting - 1, two)), Is.EqualTo("FPDF1003"));
    }

    [Test]
    public void TableElementsKeepTheirOwnDisplay()
        => Assert.That(Geometry("<style>.x{display:table-cell}.y{display:table}</style><table class='y'><tr><td class='x'>a</td></tr></table>"),
            Is.EqualTo(Geometry("<table><tr><td>a</td></tr></table>")));
}
