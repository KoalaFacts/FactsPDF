using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// A table directly inside a table cell, laid out as the cell's content the way a browser prints it:
/// the inner table takes the cell's content width (automatic layout inside it), and the outer row
/// grows to fit it. The expected distances and positions were measured against a browser's printed
/// PDF of the same markup (ten point text on 20pt lines, cells aligned to the top).
/// </summary>
[TestFixture]
public sealed class NestedTableTests
{
    private const string Css = "<style>html,body{margin:0;padding:0}body{font-size:10pt;line-height:20pt}" +
        "p,ul,ol,li,table,div,h2{margin:0;padding:0}table{border-collapse:separate;border-spacing:0}td,th{padding:0;vertical-align:top}</style>";

    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        var settings = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + html, settings, default), settings, default);
    }

    private static PlacedText Find(List<LayoutPage> pages, string text, out int page)
    {
        for (var i = 0; i < pages.Count; i++)
        {
            var run = pages[i].Runs.FirstOrDefault(r => r.Text == text);
            if (run is not null) { page = i; return run; }
        }
        throw new AssertionException($"No run '{text}'.");
    }

    private static double Distance(string html, string first = "AAA", string second = "BBB")
    {
        var pages = Layout(html);
        var a = Find(pages, first, out var pageA);
        var b = Find(pages, second, out var pageB);
        Assert.That(pageB, Is.EqualTo(pageA));
        return a.Baseline - b.Baseline;
    }

    // AAA, a table with one cell holding the markup, BBB.
    private static string Around(string cell, string table = "width:100pt")
        => $"<p>AAA</p><table style='{table}'><tr><td>{cell}</td></tr></table><p>BBB</p>";

    private static FactsPdfException Fails(string html, string code, bool strict = true)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Css + html, output, Page with { Strict = strict }));
        Assert.That(error!.Code, Is.EqualTo(code), error.Message);
        Assert.That(output.Length, Is.Zero);
        return error;
    }

    [Test]
    public void TheInnerRowsAreTheCellContentAndTheOuterRowTakesTheirHeight()
        => Assert.That(Distance(Around("<table><tr><td>T1</td></tr><tr><td>T2</td></tr></table>")), Is.EqualTo(20 + 20 + 20).Within(0.75));

    [Test]
    public void TextBeforeAndAfterTheInnerTableFormsItsOwnLines()
    {
        const string cell = "xx<table><tr><td>T1</td></tr></table>yy";
        Assert.That(Distance(Around(cell)), Is.EqualTo(20 + 20 + 20 + 20).Within(0.75));
        var pages = Layout(Around(cell));
        Assert.That(Find(pages, "xx", out _).Baseline - Find(pages, "T1", out _).Baseline, Is.EqualTo(20).Within(0.75));
        Assert.That(Find(pages, "T1", out _).Baseline - Find(pages, "yy", out _).Baseline, Is.EqualTo(20).Within(0.75));
        // Lines and line breaks around it stay lines of the cell.
        Assert.That(Distance(Around("a<br>b<table><tr><td>T1</td></tr></table>c<br>d")), Is.EqualTo(20 + 5 * 20).Within(0.75));
    }

    [Test]
    public void TwoInnerTablesStackWithTheTextBetweenThem()
        => Assert.That(Distance(Around("<table><tr><td>T1</td></tr></table>mid<table><tr><td>T2</td></tr></table>")),
            Is.EqualTo(20 + 3 * 20).Within(0.75));

    // Over-correction: the cell's own padding stays around the inner table (the inner table is
    // placed in the content box), it is neither dropped nor doubled.
    [Test]
    public void CellPaddingStaysAroundTheInnerTable()
    {
        const string html = "<p>AAA</p><table style='width:100pt'><tr><td style='padding:6pt 4pt'><table><tr><td>T1</td></tr></table></td></tr></table><p>BBB</p>";
        Assert.That(Distance(html), Is.EqualTo(20 + 6 + 20 + 6).Within(0.75));
        Assert.That(Find(Layout(html), "T1", out _).X, Is.EqualTo(20 + 4).Within(0.75));
    }

    [Test]
    public void AnInnerTableOfFullWidthWrapsAtTheCellContentWidth()
    {
        var pages = Layout(Around("<table style='width:100%'><tr><td>aaa bbb ccc ddd eee fff</td></tr></table>"));
        // 100pt holds four of the six words, so the text takes two lines inside the cell.
        Assert.That(Find(pages, "aaa bbb ccc ddd", out _).Baseline - Find(pages, "eee fff", out _).Baseline, Is.EqualTo(20).Within(0.75));
        Assert.That(Distance(Around("<table style='width:100%'><tr><td>aaa bbb ccc ddd eee fff</td></tr></table>")), Is.EqualTo(20 + 40).Within(0.75));
    }

    [Test]
    public void InnerColumnWidthsFollowAutomaticLayoutInsideTheCell()
    {
        var pages = Layout(Around("<table><tr><td style='width:60pt'>k</td><td>v</td></tr></table>", "width:200pt"));
        Assert.That(Find(pages, "v", out _).X, Is.EqualTo(20 + 60).Within(0.75));
    }

    // Over-correction: the inner table's own margins stay inside the cell and lengthen the row.
    [Test]
    public void InnerTableMarginsStayInsideTheCell()
        => Assert.That(Distance(Around("<table style='margin:8pt 0'><tr><td>T1</td></tr></table>")), Is.EqualTo(20 + 8 + 20 + 8).Within(0.75));

    [Test]
    public void AHeaderCellMayHoldATableToo()
        => Assert.That(Distance("<p>AAA</p><table style='width:100pt'><tr><th style='font-weight:normal'><table><tr><td>T1</td></tr></table></th><td>Z</td></tr></table><p>BBB</p>"),
            Is.EqualTo(20 + 20).Within(0.75));

    [Test]
    public void TablesNestThreeLevelsDeep()
    {
        var pages = Layout(Around("L1<table><tr><td>L2<table><tr><td>L3</td></tr></table></td></tr></table>", "width:140pt"));
        Assert.That(Find(pages, "L1", out _).Baseline - Find(pages, "L3", out _).Baseline, Is.EqualTo(40).Within(0.75));
        Assert.That(Find(pages, "L3", out _).Baseline - Find(pages, "BBB", out _).Baseline, Is.EqualTo(20).Within(0.75));
    }

    [Test]
    public void ALevelPastTheLimitFailsWithTheNestingLimitCode()
    {
        // Around adds the outermost table.
        static string Nest(int inner) => string.Concat(Enumerable.Repeat("a<table><tr><td>", inner)) + "d" + string.Concat(Enumerable.Repeat("</td></tr></table>", inner));
        Assert.That(Layout(Around(Nest(HtmlDocumentReader.MaxTableNesting - 1), "width:200pt")), Is.Not.Empty);
        var error = Fails(Around(Nest(HtmlDocumentReader.MaxTableNesting), "width:200pt"), "FPDF1003");
        Assert.That(error.Message, Does.Contain("8 levels"));
    }

    // A table with a height or a footer is measured more than once; without the kept result each level would
    // lay the one inside it out again every time, 2 to the power of the depth in all.
    [TestCase("<table style='height:5pt'><thead><tr><td>h</td></tr></thead><tfoot><tr><td>f</td></tr></tfoot><tbody><tr><td>", "</td></tr></tbody></table>")]
    [TestCase("<table style='height:5pt'><tr><td>", "</td></tr></table>")]
    [TestCase("<table><tfoot><tr><td>f</td></tr></tfoot><tbody><tr><td>", "</td></tr></tbody></table>")]
    [TestCase("<table style='height:5pt'><tfoot><tr><td>f</td><td>g</td></tr></tfoot><tr><td rowspan='2'>", "</td><td>a</td></tr><tr><td>b</td></tr></table>")]
    public void EachNestedCellIsLaidOutOnceHoweverOftenItsTableIsMeasured(string open, string close)
    {
        int Fragments(int depth)
        {
            var html = string.Concat(Enumerable.Repeat(open, depth)) + "x" + string.Concat(Enumerable.Repeat(close, depth));
            var before = TableCellBlocks.FragmentsLaidOut;
            Assert.That(Layout(html), Is.Not.Empty);
            return TableCellBlocks.FragmentsLaidOut - before;
        }
        var shallow = Fragments(3);
        var deep = Fragments(HtmlDocumentReader.MaxTableNesting);
        // One fragment for each cell that holds a table, at each width it is measured at.
        Assert.That(deep, Is.LessThanOrEqualTo(shallow + 3 * (HtmlDocumentReader.MaxTableNesting - 3)));
    }

    // Compared with Chrome at four to eight levels: a deeper table is laid out like any other.
    [Test]
    public void EachLevelIsLaidOutInsideTheCellAroundIt()
    {
        static string Nest(int depth) => depth == 0 ? "L0"
            : "<table><tr><td style='padding-left:2pt'>" + Nest(depth - 1) + "</td><td style='padding-left:3pt'>S" + depth + "</td></tr></table>";
        var pages = Layout(Nest(6));
        var leaf = Find(pages, "L0", out _);
        // Six cells around the leaf move it right by their padding; all the text stands on one line.
        Assert.That(leaf.X, Is.EqualTo(20 + 6 * 2).Within(1e-6));
        var previous = leaf;
        for (var level = 1; level <= 6; level++)
        {
            var side = Find(pages, "S" + level, out _);
            Assert.That(side.Baseline, Is.EqualTo(leaf.Baseline).Within(1e-6));
            Assert.That(side.X, Is.EqualTo(previous.X + previous.Width + 3).Within(1e-6));
            previous = side;
        }
    }

    // The same markup renders identically whatever the mode: nothing about a nested table is dropped.
    [Test]
    public void NonStrictModeRendersTheSameBytes()
    {
        var html = "<!doctype html>" + Css + Around("xx<table><tr><td>T1</td></tr></table>yy");
        byte[] Pdf(bool strict)
        {
            using var output = new MemoryStream();
            PdfConverter.Convert(html, output, Page with { Strict = strict });
            return output.ToArray();
        }
        Assert.That(Pdf(false), Is.EqualTo(Pdf(true)));
    }

    // Where the nesting would need layout that is not implemented, it fails instead of guessing.
    [Test]
    public void ATableOutsideACellsDirectContentStillFails()
    {
        Fails("<table><caption><table><tr><td>A</td></tr></table></caption><tr><td>B</td></tr></table>", "FPDF1101");
        // A table in a list item of a cell is block content now; a marked item that starts with it fails as anywhere.
        Fails(Around("<ul><li><table><tr><td>A</td></tr></table></li></ul>"), "FPDF1201");
    }

    [Test]
    public void ARowTooTallForThePageStillFailsWithTheCellBlockMessage()
    {
        var rows = string.Concat(Enumerable.Range(0, 30).Select(i => $"<tr><td>R{i}</td></tr>"));
        var error = Fails(Around("<table>" + rows + "</table>", "width:100pt;border:1pt solid"), "FPDF1302");
        Assert.That(error.Message, Does.Contain("nested table"));
    }

    // A row with a nested table moves whole to the next page when it fits there (like a row with a
    // list); a browser would split it between the inner rows.
    [Test]
    public void ARowThatDoesNotFitMovesWholeToTheNextPage()
    {
        const string inner = "<table><tr><td>in1</td></tr><tr><td>in2</td></tr><tr><td>in3</td></tr></table>";
        var pages = Layout("<div style='height:320pt'></div><table style='width:100pt;border:1pt solid'><tr><td>" + inner + "</td></tr></table>");
        Find(pages, "in1", out var first);
        Find(pages, "in3", out var last);
        Assert.That(first, Is.EqualTo(1));
        Assert.That(last, Is.EqualTo(1));
    }

    [Test]
    public void TheOuterHeaderRepeatsAndNestedRowsFollowTheirOuterRow()
    {
        var rows = string.Concat(Enumerable.Range(0, 30).Select(i => $"<tr><td><table><tr><td>k{i}</td><td>v{i}</td></tr></table></td></tr>"));
        var pages = Layout("<table style='width:200pt'><thead><tr><td>H</td></tr></thead><tbody>" + rows + "</tbody></table>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages.Select(p => p.Runs.Count(r => r.Text == "H")), Is.All.EqualTo(1));
        Assert.That(pages.SelectMany(p => p.Runs).Select(r => r.Text).Where(t => t.StartsWith('k')),
            Is.EqualTo(Enumerable.Range(0, 30).Select(i => $"k{i}")));
        // Every inner pair stays on one page, side by side.
        foreach (var i in Enumerable.Range(0, 30))
        {
            Find(pages, "k" + i, out var left);
            Find(pages, "v" + i, out var right);
            Assert.That(right, Is.EqualTo(left));
        }
    }

    private static string Lines(int count, string name) =>
        string.Concat(Enumerable.Range(0, count).Select(i => $"<p>{name}{i}</p>"));

    private static string Places(List<LayoutPage> pages) => string.Join('|', pages.Select(page =>
        string.Join(',', page.Runs.Select(run => FormattableString.Invariant($"{run.Text}@{run.X:F2},{run.Baseline:F2}")))));

    // Compared with Chrome on 13 pages: a wrapper table is split between pages like the boxes it stands for.
    [TestCase("<table style='width:100%'><tr><td><div style='padding:5pt'>{0}</div></td></tr></table>",
        "<div><div><div style='padding:5pt'>{0}</div></div></div>")]
    [TestCase("<table style='width:200pt;margin:0 auto'><tr><td style='padding:3pt 6pt'><div>{0}</div></td></tr></table>",
        "<div style='width:200pt;margin:0 auto'><div style='padding:3pt 6pt'><div>{0}</div></div></div>")]
    [TestCase("<table style='width:100%'><tr><td><div style='padding:1pt'>{0}</div><table style='width:100%'><tr><td><div style='padding:1pt'>{0}</div></td></tr></table></td></tr></table>",
        "<div><div><div style='padding:1pt'>{0}</div><div><div><div style='padding:1pt'>{0}</div></div></div></div></div>")]
    public void AWrapperTableTallerThanAPageIsSplitLikeItsBoxes(string table, string boxes)
    {
        var lines = Lines(30, "line");
        var pages = Layout(table.Replace("{0}", lines));
        Assert.That(pages, Has.Count.GreaterThan(1));
        Assert.That(Places(pages), Is.EqualTo(Places(Layout(boxes.Replace("{0}", lines)))));
    }

    [Test]
    public void ARowWithBlockContentIsSplitWhereThePageEnds()
    {
        var table = "<table style='width:100%'><tr><td><div style='padding:2pt'>" + Lines(8, "in") + "</div></td></tr></table>";
        var pages = Layout(Lines(12, "before") + table);
        // The table starts on the first page and ends on the second.
        Find(pages, "in0", out var first);
        Find(pages, "in7", out var last);
        Assert.That((first, last), Is.EqualTo((0, 1)));
        Assert.That(Places(pages), Is.EqualTo(Places(Layout(Lines(12, "before") + "<div><div><div style='padding:2pt'>" + Lines(8, "in") + "</div></div></div>"))));
    }

    [TestCase("<table><tr><td><div>{0}</div></td></tr></table>", TestName = "no width")]
    [TestCase("<table style='width:100%;border:1pt solid'><tr><td><div>{0}</div></td></tr></table>", TestName = "a border")]
    [TestCase("<table style='width:100%;border-spacing:2px'><tr><td><div>{0}</div></td></tr></table>", TestName = "border-spacing")]
    [TestCase("<table style='width:100%'><tr><td><div style='margin-top:5pt'>{0}</div></td></tr></table>", TestName = "a margin at the cell edge")]
    [TestCase("<table style='width:100%'><tr><td><div>{0}</div></td><td><div>x</div></td></tr><tr><td><div>y</div></td><td><div>z</div></td></tr></table>", TestName = "two columns in two rows")]
    [TestCase("<table style='width:100%'><tr><td><div>{0}</div></td><td style='vertical-align:middle'><div>x</div></td></tr></table>", TestName = "a cell that is not aligned to the top")]
    [TestCase("<table style='width:100%'><tr><td colspan='2'><div>{0}</div></td><td><div>x</div></td></tr></table>", TestName = "a cell over two columns")]
    [TestCase("<table style='width:100%'><thead><tr><td><div>h</div></td></tr></thead><tr><td><div>{0}</div></td></tr></table>", TestName = "a header row")]
    public void ATableThatBoxesWouldNotReproduceStillFails(string table)
    {
        var error = Assert.Throws<FactsPdfException>(() => Layout(table.Replace("{0}", Lines(30, "line"))));
        Assert.That(error!.Code, Is.EqualTo("FPDF1302"));
    }

    // Compared with Chrome on a public invoice template (three pages): one row of top-aligned cells with block
    // content prints like a flex row of stretched items at the columns' widths, each cell split on its own.
    [Test]
    public void ARowOfBlockCellsTallerThanAPageIsSplitLikeAFlexRow()
    {
        var lines = Lines(30, "line");
        var side = Lines(3, "side");
        var pages = Layout("<table style='width:100%'><tr><td style='width:40%;background:red'><div>" + side + "</div></td>" +
            "<td style='width:60%;padding:2pt'><div>" + lines + "</div></td></tr></table><p>after</p>");
        var flex = Layout("<div style='display:flex'><div style='width:40%;flex:none;background:red'><div>" + side + "</div></div>" +
            "<div style='width:60%;flex:none;box-sizing:border-box;padding:2pt'><div>" + lines + "</div></div></div><p>after</p>");
        Assert.That(pages, Has.Count.GreaterThan(1));
        Assert.That(Places(pages), Is.EqualTo(Places(flex)));
        // The short cell's background reaches the end of the row on every page.
        Assert.That(pages.Select(page => page.PaintBoxes.Count), Is.EqualTo(flex.Select(page => page.PaintBoxes.Count)));
        Assert.That(pages[^1].PaintBoxes, Is.Not.Empty);
    }
}
