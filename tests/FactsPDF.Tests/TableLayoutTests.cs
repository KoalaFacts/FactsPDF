using NUnit.Framework;

namespace FactsPDF.Tests;

public sealed class TableLayoutTests
{
    internal static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        options ??= new() { Tagged = false };
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(html, options, default), options, default);
    }
    internal static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? new PdfOptions { Tagged = false });
        return output.ToArray();
    }
    internal static string Fixture(string name) => File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "tables-e1", name + ".html"));
    internal static string Table(string content = "A", string tableStyle = "width:100pt;font-size:10pt;line-height:2", string cellStyle = "", string colStyle = "width:100%")
        => $"<table style='{tableStyle}'><colgroup><col style='{colStyle}'></colgroup><tbody><tr><td style='{cellStyle}'>{content}</td></tr></tbody></table>";

    // Neutral author defaults so these tests keep measuring table geometry from the authored values:
    // no 8px body margin, no 1px cell padding and top aligned cells (the user-agent defaults differ).
    internal const string Neutral = "<style>html,body{margin:0}table{border-spacing:0}td,th{padding:0;vertical-align:top}</style>";
    internal static List<LayoutPage> NLayout(string html, PdfOptions? options = null) => Layout(Neutral + html, options);
    internal static byte[] NPdf(string html, PdfOptions? options = null) => Pdf(Neutral + html, options);

    [Test]
    public void AuthoredPointAndPercentFixturesHaveExactGeometryAndIdenticalPdf()
    {
        var page = NLayout(Fixture("points")).Single();
        var boxes = page.PaintBoxes;
        Assert.That(boxes, Has.Count.EqualTo(9));
        Assert.That(boxes.Select(b => b.X), Is.EqualTo(new double[] { 36, 116, 256, 36, 116, 256, 36, 116, 256 }));
        Assert.That(boxes.Select(b => b.Top), Is.EqualTo(new double[] { 36, 36, 36, 63.5, 63.5, 63.5, 91, 91, 91 }));
        Assert.That(boxes.Select(b => b.Width), Is.EqualTo(new double[] { 80, 140, 260, 80, 140, 260, 80, 140, 260 }));
        Assert.That(boxes.Select(b => b.Height), Is.EqualTo(new double[] { 27.5, 27.5, 27.5, 27.5, 27.5, 27.5, 45.5, 45.5, 45.5 }));
        Assert.That(page.Runs.Select(r => r.Text), Is.EqualTo(new[] { "ID", "Category", "Description", "R001", "Overview", "One complete row", "R002", "Detail", "First line", "Second line" }));
        Assert.That(page.Runs.Select(r => r.X), Is.EqualTo(new double[] { 40.75, 120.75, 260.75, 40.75, 120.75, 260.75, 40.75, 120.75, 260.75, 260.75 }));
        Assert.That(page.Runs[0].Baseline, Is.EqualTo(841.89 - 40.75 - 12.6).Within(0.000001));
        Assert.That(page.Runs[^2].Baseline - page.Runs[^1].Baseline, Is.EqualTo(18).Within(0.000001));
        Assert.That(NPdf(Fixture("percentages")), Is.EqualTo(NPdf(Fixture("points"))));
    }

    [TestCase("width:100pt", "width:100pt")]
    [TestCase("width:133.33333333333333px", "width:100%")]
    [TestCase("width:50%", "width:100%")]
    public void TableWidthUsesParentContentAndCellsUseExplicitTracks(string tableStyle, string colStyle)
    {
        var page = NLayout("<div style='width:200pt;padding:3pt;border:2pt solid red'>"
            + Table(tableStyle: tableStyle, cellStyle: "padding:4pt;border:1pt solid blue", colStyle: colStyle) + "</div>").Single();
        var cell = page.PaintBoxes.Single(b => b.X == 40.5);
        Assert.That(cell.Width, Is.EqualTo(100).Within(0.000001));
        Assert.That(page.Runs.Single().X, Is.EqualTo(45.25));
    }

    [Test]
    public void AutoTableOuterBoxFillsParentWhileExplicitWidthIsTheBorderBox()
    {
        var automatic = NLayout("<div style='width:200pt'>" + Table(tableStyle: "padding:5pt;border:1pt solid red;background-color:white", cellStyle: "background-color:blue") + "</div>").Single();
        Assert.That(automatic.PaintBoxes.Select(b => b.Width), Is.EqualTo(new double[] { 200, 188.5 }));
        Assert.That(automatic.Runs.Single().X, Is.EqualTo(41.75));
        var explicitWidth = NLayout("<div style='width:200pt'>" + Table(tableStyle: "width:100pt;padding:5pt;border:1pt solid red;background-color:white", cellStyle: "background-color:blue") + "</div>").Single();
        // Chrome's user-agent sheet gives table box-sizing:border-box: the 100pt width includes padding and border.
        Assert.That(explicitWidth.PaintBoxes.Select(b => b.Width), Is.EqualTo(new double[] { 100, 88.5 }));
    }

    [TestCase("left", 41.75)] [TestCase("center", 83)] [TestCase("right", 124.25)]
    public void CellPaddingPercentagesAndTextAlignmentUseTrackContent(string alignment, double x)
    {
        var page = NLayout(Table(tableStyle: "width:100pt;font-size:10pt;line-height:2", cellStyle: $"padding:5%;border:1pt solid red;text-align:{alignment}")).Single();
        Assert.That(page.Runs.Single().X, Is.EqualTo(x)); // track100 - decoration11.5 - glyph6 = 82.5
        Assert.That(page.PaintBoxes.Single().Height, Is.EqualTo(31.5));
    }

    [Test]
    public void RowUsesTallestWrappedCellAndKeepsShorterTextAtTop()
    {
        const string html = "<style>td{padding:2pt;border:1pt solid red}</style><table style='width:100pt;font-size:10pt;line-height:2'><colgroup><col style='width:50pt'><col style='width:50pt'></colgroup><tbody><tr><td>A B C D E</td><td>Z</td></tr></tbody></table>";
        var page = NLayout(html).Single();
        Assert.That(page.Runs.Select(r => r.Text), Is.EqualTo(new[] { "A B C D", "E", "Z" }));
        Assert.That(page.PaintBoxes.Select(b => b.Height), Is.EqualTo(new double[] { 45.5, 45.5 }));
        Assert.That(page.Runs[0].Baseline, Is.EqualTo(page.Runs[2].Baseline));
        Assert.That(page.PaintBoxes[0].X + page.PaintBoxes[0].Width, Is.EqualTo(page.PaintBoxes[1].X));
        Assert.That(page.PaintBoxes.Select(b => b.CommandCount), Is.EqualTo(new[] { 4, 4 }));
    }

    [TestCase("", 5.5)] [TestCase("  \n ", 5.5)] [TestCase("<br>", 25.5)] [TestCase("<br><br>", 45.5)]
    public void EmptyAndExplicitBreakCellsRetainExistingLineSemantics(string content, double height)
    {
        var page = NLayout(Table(content, cellStyle: "padding:2pt;border:1pt solid red")).Single();
        Assert.That(page.PaintBoxes.Single().Height, Is.EqualTo(height));
        Assert.That(page.Runs, Is.Empty);
    }

    [TestCase("width:0")]
    public void ZeroColumnWidthFailsBeforeWriting(string width)
        => TableStructureTests.Fails(Table(colStyle: width), "FPDF1302");

    // Columns that do not sum to the table content width are shared out as Chrome does (as constrained
    // columns of automatic layout): a lone column takes the whole width.
    [TestCase("width:99pt")] [TestCase("width:100.0011pt")]
    public void MismatchedColumnWidthsAreSharedOutLikeChrome(string width)
    {
        var cell = NLayout(Table(colStyle: width, cellStyle: "background-color:red")).Single().PaintBoxes.Single();
        Assert.That(cell.Width, Is.EqualTo(100).Within(1e-9));
    }

    [TestCase("width:99.9995pt")] [TestCase("width:100.0005pt")]
    public void AcceptedWidthToleranceDoesNotRedistributeTracks(string width)
    {
        var cell = NLayout(Table(colStyle: width, cellStyle: "background-color:red")).Single().PaintBoxes.Single();
        Assert.That(cell.Width, Is.EqualTo(double.Parse(width[6..^2], System.Globalization.CultureInfo.InvariantCulture)));
    }

    [TestCase("zero-content-width")]
    public void AuthoredNegativeGeometryFixturesFailBeforeWriting(string name)
        // With the user-agent 2px border-spacing the columns no longer sum to the table width and C12 shares
        // them out as Chrome does (the 10pt column grows to its min-content), so the fixed columns are kept
        // with border-spacing:0, where 10pt less 8pt padding and 2pt border leaves no content width.
        => TableStructureTests.Fails("<style>table{border-spacing:0}</style>" + Fixture(name), "FPDF1302");

    [TestCase("padding:50pt")] [TestCase("padding:49pt;border:1pt solid red")]
    public void CellMustHavePositiveContentWidth(string cellStyle)
        => TableStructureTests.Fails(Table(cellStyle: cellStyle), "FPDF1302");

    [Test]
    public void ATableWiderThanThePageKeepsItsWidth()
    {
        var page = Layout(Table(tableStyle: "width:300pt"), new() { Tagged = false, PageWidth = 220, Margin = 10 }).Single();
        // A content-box width, with the fixture's padding and border of 3pt on each side.
        Assert.That(page.LayoutRight, Is.EqualTo(10 + 306).Within(0.001));
    }

    [Test]
    public void TableSplitsBetweenRowsAfterContentAndExactEmptyPageFitSucceeds()
    {
        var options = new PdfOptions { Tagged = false, PageHeight = 120.5, Margin = 10 };
        // 20pt of text, then a header and a row of 27.5pt each and a row of 45.5pt on a 100.5pt page: the
        // last row does not fit and follows the repeated header on the next page.
        var pages = NLayout("<p style='margin-top:0;margin-bottom:0;font-size:10pt;line-height:2'>BEFORE</p>" + Fixture("points"), options);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs[0].Text, Is.EqualTo("BEFORE"));
        Assert.That(pages[0].PaintBoxes.Select(b => b.Top).Distinct(), Is.EqualTo(new double[] { 30, 57.5 }));
        Assert.That(pages[1].PaintBoxes.Select(b => b.Top).Min(), Is.EqualTo(10));
        Assert.That(pages[1].PaintBoxes.Select(b => b.Top + b.Height).Max(), Is.EqualTo(83));
        Assert.That(NLayout(Fixture("points"), options), Has.Count.EqualTo(1));
        Assert.That(NLayout(Fixture("points"), options with { PageHeight = 120.49 }), Has.Count.EqualTo(2));
    }

    [Test]
    public void NewAncestorLeadingDecorationMovesWithTableAndMustFit()
    {
        var o = new PdfOptions { Tagged = false, PageHeight = 100, Margin = 10 };
        var table = Table("A<br>B<br>C", cellStyle: "border:1pt solid blue"); // 61.5pt
        var pages = NLayout("<p style='margin-top:0;margin-bottom:0;font-size:10pt;line-height:2'>BEFORE</p><div style='padding:3pt;border:1pt solid red'>" + table + "</div>", o);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[1].PaintBoxes.Single(b => b.X == 13.75).Top, Is.EqualTo(13.75));
        Assert.That(pages[1].PaintBoxes.Single(b => b.X == 10).Top, Is.EqualTo(10));
        TableStructureTests.Fails("<div style='padding-top:19pt'>" + table + "</div>", "FPDF1302", o);
    }

    [Test]
    public void BreakAfterPreviousParagraphAndBeforeFollowingParagraphRespectWholeTable()
    {
        var pages = NLayout("<p style='break-after:page'>BEFORE</p>" + Table() + "<p style='break-before:page'>AFTER</p>");
        Assert.That(pages, Has.Count.EqualTo(3));
        Assert.That(pages.Select(p => p.Runs.Single().Text), Is.EqualTo(new[] { "BEFORE", "A", "AFTER" }));
    }

    [Test]
    public void HeaderAndInlineRolesUseExplicitChainsAndRoleLocalFallback()
    {
        var normal = PdfFont.FromBytes(FontFixture.Create());
        var bold = PdfFont.FromBytes(FontFixture.Create(latinOnly: true));
        var fallback = PdfFont.FromBytes(FontFixture.Create());
        var italic = PdfFont.FromBytes(FontFixture.Create());
        var boldItalic = PdfFont.FromBytes(FontFixture.Create());
        var o = new PdfOptions { Tagged = false, Fonts = [normal], BoldFonts = [bold, fallback], ItalicFonts = [italic], BoldItalicFonts = [boldItalic] };
        var html = "<table style='width:100pt'><colgroup><col style='width:100%'></colgroup><thead><tr><th>A中</th></tr></thead><tbody><tr><td>A<i>A</i><b><i>A</i></b></td></tr></tbody></table>";
        Assert.That(NLayout(html, o).Single().Runs.Select(r => r.Font), Is.EqualTo(new[] { bold, fallback, normal, italic, boldItalic }));
        var synthesized = NLayout(html, o with { BoldFonts = [] }).Single().Runs[0].Font!;
        Assert.That((synthesized.Program, synthesized.SyntheticBold), Is.EqualTo((normal, true)), "A missing bold chain is synthesized from the regular one.");
        TableStructureTests.Fails(html, "FPDF1504", o with { BoldFonts = [bold] });
        Assert.That(NPdf(html, o), Is.Not.Empty);
    }

    [Test]
    public void CjkWrapAndMixedInlineHeightShareParagraphMetrics()
    {
        var o = new PdfOptions { Tagged = false, Fonts = [PdfFont.FromBytes(FontFixture.Create())] };
        var content = "中文中文<br>A<span style='font-size:20pt;line-height:1.5'>A</span>";
        const string style = "width:30pt;font-size:10pt;line-height:2";
        var cell = NLayout(Table(content, style, "background-color:red"), o).Single();
        var paragraph = NLayout($"<p style='{style};margin-top:0;margin-bottom:0'>{content}</p>", o).Single();
        Assert.That(cell.Runs, Is.EqualTo(paragraph.Runs));
        Assert.That(cell.PaintBoxes.Single().Height, Is.EqualTo(69.984375)); // two 20pt CJK lines, then a 30pt mixed line, in whole 1/64px
    }
}
