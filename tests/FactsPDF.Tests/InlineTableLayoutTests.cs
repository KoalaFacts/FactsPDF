using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>display:inline-table on a table: the block table layout honours the parent first-line indent.</summary>
[TestFixture]
public sealed class InlineTableLayoutTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20, Tagged = false };

    [Test]
    public void AnInlineTableMovesRightByTheParentsFirstLineIndentAndCanOverflowThePage()
    {
        const string html = "<style>html,body{margin:0}table{display:inline-table;border-spacing:0;border-collapse:collapse}td{padding:0}</style>" +
            "<body><div style='text-indent:36pt'><table style='width:100%'><tr><td>A</td></tr></table></div>" +
            "<div><table style='width:100%'><tr><td>B</td></tr></table></div></body>";
        var document = HtmlDocumentReader.ReadTree(html, Page, default);
        var body = (BlockNode)document.Children[0];
        var panel = (BlockNode)body.Children[0];
        var table = (TableNode)panel.Children[0];
        Assert.That(table.BoxStyle.Flex.InlineTable, Is.True);
        var runs = TextLayout.Layout(document, Page, default)[0].Runs;
        Assert.Multiple(() =>
        {
            Assert.That(runs.Single(run => run.Text == "A").X, Is.EqualTo(56).Within(0.001));
            Assert.That(runs.Single(run => run.Text == "B").X, Is.EqualTo(20).Within(0.001));
        });
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        var text = System.Text.Encoding.Latin1.GetString(output.ToArray());
        // The 36pt overflow makes Chrome print-shrink the wider layout page back to 300pt.
        Assert.That(text, Does.Contain("/MediaBox [0 0 300 400]"));
    }

    private const string Css = "<style>html,body{margin:0}body{font-size:10pt;line-height:12pt}table{display:inline-table;border-spacing:0}"
        + "td{padding:3pt 0 5pt;line-height:12pt}</style>";

    private static List<PlacedText> Runs(string body) => TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + "<body>" + body + "</body>", Page, default), Page, default)[0].Runs;

    private static string Table(string name, int rows = 1)
        => "<table>" + string.Concat(Enumerable.Range(1, rows).Select(i => $"<tr><td>{name}{i}</td></tr>")) + "</table>";

    // Compared with Chrome on 25 pages: inline-tables and text of one line stand side by side, each table on its
    // first row's baseline.
    [Test]
    public void InlineTablesInOneLineStandSideBySideOnTheirFirstRows()
    {
        var runs = Runs("<div>" + Table("A", 2) + " " + Table("B", 3) + Table("C") + "</div><p>after</p>");
        PlacedText Run(string text) => runs.Single(run => run.Text.Trim() == text);
        Assert.Multiple(() =>
        {
            Assert.That(Run("B1").X, Is.GreaterThan(Run("A1").X));
            Assert.That(Run("C1").X, Is.GreaterThan(Run("B1").X));
            Assert.That(Run("B1").Baseline, Is.EqualTo(Run("A1").Baseline).Within(0.001));
            Assert.That(Run("C1").Baseline, Is.EqualTo(Run("A1").Baseline).Within(0.001));
            // The line is as tall as its tallest table: three rows of 20pt.
            Assert.That(Run("A1").Baseline - Run("B3").Baseline, Is.EqualTo(40).Within(0.001));
            Assert.That(Run("after").Baseline, Is.LessThan(Run("B3").Baseline));
        });
    }

    // Without a baseline-aligned cell the first row's baseline is the bottom content edge of its cells, as in
    // Chrome: text of the line sits that far below the text of the cell.
    [Test]
    public void TextBesideAnInlineTableSitsOnTheBottomContentEdgeOfItsFirstRow()
    {
        var runs = Runs("<div>before " + Table("A", 2) + " after</div>");
        PlacedText Run(string text) => runs.Single(run => run.Text.Trim() == text);
        var cellDescent = Run("A1").Baseline - (Page.PageHeight - 20 - 15);
        Assert.Multiple(() =>
        {
            Assert.That(Run("before").Baseline, Is.EqualTo(Page.PageHeight - 20 - 15).Within(0.001));
            Assert.That(Run("after").Baseline, Is.EqualTo(Run("before").Baseline).Within(0.001));
            Assert.That(cellDescent, Is.GreaterThan(0));
            Assert.That(Run("A1").X, Is.GreaterThan(Run("before").X));
            Assert.That(Run("after").X, Is.GreaterThan(Run("A1").X));
        });
    }

    // An inline-table alone in its line stays a block table, which pages split between rows.
    [Test]
    public void AnInlineTableAloneInItsLineStillSplitsBetweenPages()
    {
        var pages = TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + "<body><div>" + Table("A", 30) + "</div><p>after</p></body>", Page, default), Page, default);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs[^1].Text, Is.EqualTo("A18"));
    }

    [Test]
    public void AnInlineTableWithAPercentageWidthInALineFillsThatShareOfTheLine()
    {
        var runs = Runs("<div>x <table style='width:50%'><tr><td>A1</td><td style='text-align:right'>R</td></tr></table> y</div>");
        var left = runs.Single(run => run.Text.Trim() == "A1").X;
        Assert.That(runs.Single(run => run.Text.Trim() == "y").X, Is.GreaterThan(left + 130 - 0.001));
    }
}
