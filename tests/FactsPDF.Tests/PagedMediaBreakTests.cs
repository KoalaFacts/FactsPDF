using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

// Break values, avoided breaks between boxes, forced breaks in lists and tables, break-inside on
// flex and grid containers and table cells, and print shrink-to-fit of unpainted boxes (wave C15).
// Every expected split is what Chrome 158 printed for the same structure (the C15 reference pack,
// pages separated by '|'), on the eight-line page of OrphansWidowsTests: 200pt square, 20pt margins,
// 20pt lines.
public sealed class PagedMediaBreakTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 200, PageHeight = 200, Margin = 20 };

    private const string Base = "html,body{margin:0}p,li{margin:0;font-size:10pt;line-height:20pt}ul{margin:0;padding-left:20pt}"
        + "td,th{font-size:10pt;line-height:20pt;padding:0;font-weight:normal}table{border-spacing:0}";

    private static string P(string label, int lines, string style = "")
        => $"<p{(style.Length == 0 ? "" : $" style='{style}'")}>"
            + string.Join("<br>", Enumerable.Range(1, lines).Select(i => $"{label}{i}")) + "</p>";

    private static string Div(string style, string body) => $"<div style='{style}'>{body}</div>";

    private static string Doc(string css, string body)
        => $"<!doctype html><html><head><style>{Base}{css}</style></head><body>{body}</body></html>";

    private static string Split(string body, string css = "") => string.Join(" | ", TableLayoutTests.Layout(Doc(css, body), Page)
        .Select(page => string.Join(' ', page.Runs.Select(run => run.Text))));

    private static byte[] Pdf(string body, string css = "", PdfOptions? options = null) => TableLayoutTests.Pdf(Doc(css, body), options ?? Page);

    private static FactsPdfException Rejects(string body, string code)
    {
        using var output = new MemoryStream();
        output.Write("ORIGINAL"u8);
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Doc("", body), output, Page))!;
        Assert.That(error.Code, Is.EqualTo(code), error.Message);
        Assert.That(output.ToArray(), Is.EqualTo("ORIGINAL"u8.ToArray()));
        return error;
    }

    // Chrome 158 prints no blank page for a page side: left, right, recto and verso break like page
    // (break-right, break-left, break-recto, break-verso, legacy-pbb-left), and a side break on the
    // first box breaks nothing (break-left-first, break-right-first).
    [Test]
    public void AnHrForcedBreakStartsTheNextBlockOnANewPage()
        => Assert.That(Split(P("A", 1) + "<hr style='break-after:page'>" + P("B", 1)), Is.EqualTo("A1 | B1"));

    [TestCase("break-before:left")]
    [TestCase("break-before:right")]
    [TestCase("break-before:recto")]
    [TestCase("break-before:verso")]
    [TestCase("page-break-before:left")]
    [TestCase("page-break-before:right")]
    public void PageSideBreaksBreakLikePageWithoutABlankPage(string declaration)
    {
        Assert.That(Split(P("A", 1) + P("B", 1, declaration)), Is.EqualTo("A1 | B1"));
        Assert.That(Pdf(P("A", 1) + P("B", 1, declaration)), Is.EqualTo(Pdf(P("A", 1) + P("B", 1, "break-before:page"))));
        Assert.That(Split(P("A", 1, declaration) + P("B", 1)), Is.EqualTo("A1 B1"));
    }

    [Test]
    public void PageSideBreaksAfterAndOnPanelsBreakLikePage()
    {
        Assert.That(Split(P("A", 1, "break-after:right") + P("B", 1)), Is.EqualTo("A1 | B1"));
        Assert.That(Split(P("A", 1, "break-after:left") + P("B", 1, "break-before:right")), Is.EqualTo("A1 | B1"),
            "break-combined-right: two adjacent forced breaks make one page break");
        Assert.That(Split(P("A", 1) + Div("break-before:right;background:#ddf", P("B", 1))), Is.EqualTo("A1 | B1"));
    }

    // break-column, avoid-column-value and break-inside-avoid-column: the column values act only in
    // a multi-column container, which a report never has.
    [Test]
    public void ColumnBreakValuesBreakNothing()
    {
        Assert.That(Split(P("L", 2) + P("B", 1, "break-before:column")), Is.EqualTo("L1 L2 B1"));
        Assert.That(Split(P("L", 7) + Div("break-after:avoid-column", P("A", 1)) + P("B", 1)), Is.EqualTo("L1 L2 L3 L4 L5 L6 L7 A1 | B1"));
        Assert.That(Split(P("L", 6) + Div("break-inside:avoid-column", P("X", 1) + P("Y", 1) + P("Z", 1))),
            Is.EqualTo("L1 L2 L3 L4 L5 L6 X1 Y1 | Z1"));
    }

    // break-inside-avoid-page: avoid-page is avoid on paged media.
    [Test]
    public void AvoidPageIsAvoid()
    {
        Assert.That(Split(P("L", 6) + Div("break-inside:avoid-page", P("X", 1) + P("Y", 1) + P("Z", 1))),
            Is.EqualTo("L1 L2 L3 L4 L5 L6 | X1 Y1 Z1"));
        Assert.That(Split(P("L", 7) + Div("break-after:avoid-page", P("A", 1)) + P("B", 1)), Is.EqualTo("L1 L2 L3 L4 L5 L6 L7 | A1 B1"));
    }

    // avoid-after-single, avoid-before, avoid-after-panel, avoid-chain, avoid-propagate-last,
    // avoid-propagate-first, avoid-list-item: Chrome takes the last earlier break that violates
    // nothing, which moves the unit before the avoided boundary (only the last paragraph of a panel).
    public static IEnumerable<TestCaseData> AvoidedBoundaries()
    {
        TestCaseData Case(string name, string body, string chrome) => new TestCaseData(body, chrome).SetName(name);
        yield return Case("AfterAvoidMovesTheBoxBefore", P("L", 7) + Div("break-after:avoid", P("A", 1)) + Div("", P("B", 1) + P("C", 1)),
            "L1 L2 L3 L4 L5 L6 L7 | A1 B1 C1");
        yield return Case("BeforeAvoidMovesTheBoxBefore", P("L", 7) + Div("", P("A", 1)) + Div("break-before:avoid", P("B", 1) + P("C", 1)),
            "L1 L2 L3 L4 L5 L6 L7 | A1 B1 C1");
        yield return Case("OnlyThePanelsLastParagraphMoves", P("L", 6) + Div("break-after:avoid", P("A", 1) + P("D", 1)) + Div("", P("B", 1)),
            "L1 L2 L3 L4 L5 L6 A1 | D1 B1");
        yield return Case("AChainMovesTogether", P("L", 6) + Div("break-after:avoid", P("A", 1)) + Div("break-after:avoid", P("D", 1)) + P("B", 1),
            "L1 L2 L3 L4 L5 L6 | A1 D1 B1");
        yield return Case("ALastChildsAvoidReachesItsParentsEnd", Div("", P("L", 7) + P("A", 1, "break-after:avoid")) + P("B", 1),
            "L1 L2 L3 L4 L5 L6 L7 | A1 B1");
        yield return Case("AFirstChildsAvoidReachesItsParentsStart", P("L", 7) + P("A", 1) + Div("", P("B", 1, "break-before:avoid") + P("C", 1)),
            "L1 L2 L3 L4 L5 L6 L7 | A1 B1 C1");
        yield return Case("AParagraphPairKeepsTogether", P("L", 6) + P("A", 2, "break-after:avoid") + P("B", 1),
            "L1 L2 L3 L4 L5 L6 | A1 A2 B1");
        yield return Case("ListItemsKeepTogether",
            "<ul>" + string.Concat(Enumerable.Range(1, 7).Select(i => $"<li>I{i}</li>")) + "<li style='break-after:avoid'>A</li><li>B</li></ul>",
            "I1 I2 I3 I4 I5 I6 I7 | A B");
        yield return Case("ABoundaryThatFitsBreaksNothing", P("L", 5) + Div("break-after:avoid", P("A", 1)) + P("B", 1),
            "L1 L2 L3 L4 L5 A1 B1");
        // avoid-no-earlier: nothing precedes the unit on its page, so the avoided break is the last resort.
        yield return Case("AUnitAtThePageTopKeepsItsPlace", Div("break-after:avoid", P("A", 1)) + P("B", 9),
            "A1 B1 B2 B3 B4 B5 B6 B7 | B8 B9");
    }

    [TestCaseSource(nameof(AvoidedBoundaries))]
    public void AvoidedBoundariesBreakWhereChromeBreaks(string body, string chrome) => Assert.That(Split(body), Is.EqualTo(chrome));

    // avoid-vs-forced: a forced break wins over an avoid.
    [Test]
    public void AForcedBreakWinsOverAvoid()
    {
        Assert.That(Split(P("L", 3) + Div("break-after:avoid", P("A", 1)) + Div("break-before:page", P("B", 1))), Is.EqualTo("L1 L2 L3 A1 | B1"));
    }

    [Test]
    public void AvoidWithoutABreakThereKeepsTheBytes()
    {
        var plain = P("L", 3) + Div("", P("A", 1)) + Div("", P("B", 1));
        Assert.That(Pdf(P("L", 3) + Div("break-after:avoid", P("A", 1)) + Div("break-before:avoid", P("B", 1))), Is.EqualTo(Pdf(plain)));
    }

    // A break Chrome would take inside the unit before the boundary is not modelled.
    [Test]
    public void AvoidThatNeedsABreakInsideTheParagraphBeforeFails()
    {
        Rejects(P("L", 4) + P("A", 4, "break-after:avoid") + P("B", 1), "FPDF1302");
    }

    // break-before-li, break-after-li: list items break like panels and keep their markers.
    [Test]
    public void ListItemsTakeForcedBreaks()
    {
        Assert.That(Split("<ul><li>A</li><li style='break-before:page'>B</li><li>C</li></ul>"), Is.EqualTo("A | B C"));
        Assert.That(Split("<ol><li style='break-after:page'>A</li><li>B</li></ol>"), Is.EqualTo("1. A | 2. B"));
        Assert.That(Split(P("A", 1) + "<ul style='break-before:page'><li>B</li></ul>"), Is.EqualTo("A1 | B"));
    }

    private static string Rows(int count, int breakAt = -1, string declaration = "")
        => string.Concat(Enumerable.Range(1, count).Select(i => i == breakAt ? $"<tr style='{declaration}'><td>R{i}</td></tr>" : $"<tr><td>R{i}</td></tr>"));

    // break-before-tr, break-after-tr: a forced break between rows repeats the header on the next page.
    [Test]
    public void TableRowsTakeForcedBreaks()
    {
        Assert.That(Split("<table><thead><tr><th>H</th></tr></thead><tbody>" + Rows(4, 3, "break-before:page") + "</tbody></table>"),
            Is.EqualTo("H R1 R2 | H R3 R4"));
        Assert.That(Split("<table><tbody>" + Rows(4, 2, "break-after:page") + "</tbody></table>"), Is.EqualTo("R1 R2 | R3 R4"));
        // At the table's edges the break is the table's own (CSS Fragmentation 3 propagation).
        Assert.That(Split(P("A", 1) + "<table><tbody>" + Rows(2, 1, "break-before:page") + "</tbody></table>"), Is.EqualTo("A1 | R1 R2"));
        Assert.That(Split("<table><tbody>" + Rows(2, 2, "break-after:page") + "</tbody></table>" + P("B", 1)), Is.EqualTo("R1 R2 | B1"));
    }

    // break-before-tr-avoid: the page breaks at the last earlier row boundary that nothing avoids, as in Chrome.
    [Test]
    public void ABreakBetweenRowsThatIsAvoidedMovesToTheBoundaryBefore()
    {
        static string Table(string rows) => "<table><tbody>" + rows + "</tbody></table>";
        var plain = Split(Table(Rows(12)));
        var fit = plain.Split(" | ")[0].Split(' ').Length;
        Assert.That(fit, Is.InRange(3, 10), plain);
        string Moved(int last) => plain.Replace($"R{last} | R{last + 1}", $"| R{last} R{last + 1}", StringComparison.Ordinal);
        Assert.Multiple(() =>
        {
            // On the row, before or after the boundary, and on a cell of the row.
            Assert.That(Split(Table(Rows(12, fit + 1, "break-before:avoid"))).Split(" | ")[0], Is.EqualTo(Moved(fit).Split(" | ")[0]));
            Assert.That(Split(Table(Rows(12, fit, "page-break-after:avoid"))).Split(" | ")[0], Is.EqualTo(Moved(fit).Split(" | ")[0]));
            Assert.That(Split(Table(Rows(12).Replace($"<td>R{fit + 1}<", $"<td style='break-before:avoid'>R{fit + 1}<", StringComparison.Ordinal))).Split(" | ")[0],
                Is.EqualTo(Moved(fit).Split(" | ")[0]));
            // A boundary elsewhere changes nothing, and neither does an avoid on every row: no earlier break is better.
            Assert.That(Split(Table(Rows(12, fit, "break-before:avoid"))), Is.EqualTo(plain));
            Assert.That(Split(Table(Rows(12).Replace("<tr>", "<tr style='break-before:avoid'>", StringComparison.Ordinal))), Is.EqualTo(plain));
            // A forced break wins over an avoid at the same boundary.
            Assert.That(Split(Table(Rows(4, 3, "break-before:page").Replace("<tr><td>R2<", "<tr style='break-after:avoid'><td>R2<", StringComparison.Ordinal))),
                Is.EqualTo("R1 R2 | R3 R4"));
        });
    }

    // Compared with Chrome on 39 pages: a row that a height makes taller than its content is cut where the page
    // ends when the content fits the room left. The content stays at the top of the first piece, and the rest of
    // the height, at least the cell's bottom padding and border, follows empty on the next page.
    [Test]
    public void ARowTallerThanItsContentIsCutWhereThePageEnds()
    {
        // The page holds 160pt: three rows of 45pt leave 25pt, which holds the 20pt line of the fourth.
        var pages = TableLayoutTests.Layout(Doc("td{height:45pt}", "<table><tbody>" + Rows(6) + "</tbody></table>"), Page);
        Assert.That(string.Join(" | ", pages.Select(page => string.Join(' ', page.Runs.Select(run => run.Text)))), Is.EqualTo("R1 R2 R3 R4 | R5 R6"));
        double Baseline(int page, string text) => pages[page].Runs.First(run => run.Text == text).Baseline;
        Assert.Multiple(() =>
        {
            // In a whole row the line is in the middle, 12.5pt down; in the first piece of the cut row it is at the top.
            Assert.That(Math.Abs(Baseline(0, "R3") - Baseline(0, "R2")), Is.EqualTo(45).Within(0.001));
            Assert.That(Math.Abs(Baseline(0, "R4") - Baseline(0, "R3")), Is.EqualTo(32.5).Within(0.001));
            // The other 20pt of the row are above the fifth row on the next page.
            Assert.That(Math.Abs(Baseline(1, "R5") - Baseline(0, "R1")), Is.EqualTo(20).Within(0.001));
            Assert.That(Math.Abs(Baseline(1, "R6") - Baseline(1, "R5")), Is.EqualTo(45).Within(0.001));
        });
    }

    [Test]
    public void ARowIsNotCutWhenItsContentDoesNotFitOrItAvoidsTheBreak()
    {
        // Three rows of 50pt leave 10pt, less than a line.
        Assert.That(Split("<table><tbody>" + Rows(5) + "</tbody></table>", "td{height:50pt}"), Is.EqualTo("R1 R2 R3 | R4 R5"));
        Assert.That(Split("<table><tbody>" + Rows(5) + "</tbody></table>", "td{height:45pt;break-inside:avoid}"), Is.EqualTo("R1 R2 R3 | R4 R5"));
        // A row as tall as its content is never cut.
        Assert.That(Split("<table><tbody>" + Rows(10) + "</tbody></table>"), Is.EqualTo("R1 R2 R3 R4 R5 R6 R7 R8 | R9 R10"));
    }

    // The rest of a cut row is never shorter than the bottom padding and border of its cells.
    [Test]
    public void TheRestOfACutRowKeepsTheBottomPaddingOfItsCells()
    {
        // Below 4pt, three rows of 40pt (28 + 12) leave 36pt, which holds the 32pt the fourth row needs. Its other
        // 4pt are less than the 6pt of padding, so the next page gives it 6pt.
        var pages = TableLayoutTests.Layout(Doc("td{height:28pt;padding:6pt 0}", Div("height:4pt", "") + "<table><tbody>" + Rows(6) + "</tbody></table>"), Page);
        double Baseline(int page, string text) => pages[page].Runs.First(run => run.Text == text).Baseline;
        Assert.That(pages[0].Runs.Select(run => run.Text).ToArray(), Is.EqualTo(new[] { "R1", "R2", "R3", "R4" }));
        Assert.That(Math.Abs(Baseline(1, "R5") - Baseline(0, "R1")), Is.EqualTo(2).Within(0.001));
    }

    [Test]
    public void ARowThatCannotBeLaidOutInTwoPiecesFailsWhereChromeWouldCutIt()
    {
        var error = Rejects("<table style='border-collapse:collapse'><tbody>" + Rows(6).Replace("<td>", "<td style='height:45pt;border:1px solid'>", StringComparison.Ordinal) + "</tbody></table>", "FPDF1302");
        Assert.That(error.Message, Does.Contain("cuts where the page ends"));
    }

    // Compared with Chrome on 11 tables: a forced break on any cell of a row is the row's. Before the first row
    // of a table that starts the page it breaks nothing, like the row's own.
    [Test]
    public void ACellsForcedBreakIsItsRows()
    {
        static string Table(int row, int cell, string declaration) => "<table><tbody>" + string.Concat(Enumerable.Range(1, 4).Select(i =>
            "<tr>" + string.Concat(Enumerable.Range(1, 3).Select(j => $"<td{(i == row && j == cell ? $" style='{declaration}'" : "")}>R{i}C{j}</td>")) + "</tr>")) + "</tbody></table>";
        const string Before = "R1C1 R1C2 R1C3 R2C1 R2C2 R2C3 | R3C1 R3C2 R3C3 R4C1 R4C2 R4C3";
        const string After = "R1C1 R1C2 R1C3 R2C1 R2C2 R2C3 R3C1 R3C2 R3C3 | R4C1 R4C2 R4C3";
        Assert.Multiple(() =>
        {
            for (var cell = 1; cell <= 3; cell++)
            {
                Assert.That(Split(Table(3, cell, "break-before:page")), Is.EqualTo(Before));
                Assert.That(Split(Table(3, cell, "page-break-after:always")), Is.EqualTo(After));
            }
            Assert.That(Split(Table(1, 2, "break-before:page")), Does.Not.Contain("|"));
            Assert.That(Split(Table(4, 1, "break-after:page")), Does.Not.Contain("|"));
        });
    }

    // A row without cells has no content to cut or split: where the page ends it travels with its neighbours
    // (no height) or moves whole (a height), beside rows that are cut.
    [Test]
    public void RowsWithoutCellsPaginateWhereThePageEnds()
    {
        // The page holds eight 20pt lines.
        var empty = string.Concat(Enumerable.Range(1, 10).Select(i => $"<tr><td>R{i}</td></tr><tr></tr>"));
        Assert.That(Split("<table><tbody>" + empty + "</tbody></table>"), Is.EqualTo("R1 R2 R3 R4 R5 R6 R7 R8 | R9 R10"));
        var tall = string.Concat(Enumerable.Range(1, 6).Select(i => $"<tr><td>R{i}</td></tr><tr style='height:30pt'></tr>"));
        Assert.That(Split("<table><tbody>" + tall + "</tbody></table>"), Is.EqualTo("R1 R2 R3 | R4 R5 R6"));
        var cut = string.Concat(Enumerable.Range(1, 6).Select(i => $"<tr><td style='height:45pt'>R{i}</td></tr><tr></tr>"));
        Assert.That(Split("<table><tbody>" + cut + "</tbody></table>"), Is.EqualTo("R1 R2 R3 R4 | R5 R6"));
    }

    // A row with a column break value is not cut: it moves whole, as before rows were cut.
    [Test]
    public void ARowWithAColumnBreakValueIsNotCut()
        => Assert.That(Split("<table><tbody>" + Rows(6, 4, "break-before:column") + "</tbody></table>", "td{height:45pt}"), Is.EqualTo("R1 R2 R3 | R4 R5 R6"));

    // break-inside-td: avoid on a cell keeps the whole row, like avoid on the tr.
    [Test]
    public void CellBreakInsideAvoidKeepsTheRow()
    {
        var tall = string.Join("<br>", Enumerable.Range(1, 9).Select(i => $"C{i}"));
        var onCell = Pdf(P("L", 3) + $"<table><tr><td style='break-inside:avoid'>{tall}</td><td>D</td></tr></table>");
        var onRow = Pdf(P("L", 3) + $"<table><tr style='break-inside:avoid'><td>{tall}</td><td>D</td></tr></table>");
        Assert.That(onCell, Is.EqualTo(onRow));
    }

    // break-inside-flex, break-inside-grid: a flex or grid container with break-inside:avoid moves whole.
    [Test]
    public void FlexAndGridContainersTakeBreakInsideAvoid()
    {
        Assert.That(Split(P("L", 6) + Div("display:flex;break-inside:avoid", Div("", P("F", 3)) + Div("", P("G", 2)))),
            Is.EqualTo("L1 L2 L3 L4 L5 L6 | F1 F2 F3 G1 G2"));
        Assert.That(Split(P("L", 6) + Div("display:grid;grid-template-columns:1fr 1fr;break-inside:avoid", Div("", P("F", 3)) + Div("", P("G", 2)))),
            Is.EqualTo("L1 L2 L3 L4 L5 L6 | F1 F2 F3 G1 G2"));
    }

    // Print shrink-to-fit (shrink-unpainted, shrink-margin-left, shrink-margin-right, shrink-nested-padding,
    // shrink-overflow-hidden, shrink-empty): every block's border box counts, painted or not, but not its
    // margin and not inside a clipping box.
    private static readonly PdfOptions Wide = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };

    private static string Content(string body) => Encoding.Latin1.GetString(Pdf(body, options: Wide));

    [Test]
    public void UnpaintedBoxesWiderThanThePageShrinkItLikePaintedOnes()
    {
        // 350pt on a 260pt page area, which Chrome rounds up to 347px, prints at 260.25 / 350.
        Assert.That(Content(Div("width:350pt", P("W", 1))), Does.Contain("q 0.7435714 0 0 0.7435714 0 0 cm"));
        Assert.That(Content(Div("width:350pt;background:#ddf", P("W", 1))), Does.Contain("q 0.7435714 0 0 0.7435714 0 0 cm"));
        Assert.That(Content(Div("width:350pt;height:10pt", "") + P("E", 1)), Does.Contain("q 0.7435714 0 0 0.7435714 0 0 cm"));
        // A left margin moves the border box out: 60 + 240 = 300pt of 260pt.
        Assert.That(Content(Div("width:240pt;margin-left:60pt", P("S", 1))), Does.Contain("q 0.8675 0 0 0.8675 0 0 cm"));
        Assert.That(Content(Div("padding-left:40pt", Div("width:260pt", P("N", 1)))), Does.Contain("q 0.8675 0 0 0.8675 0 0 cm"));
    }

    [Test]
    public void MarginsAndClippedBoxesDoNotShrinkThePage()
    {
        Assert.That(Content(Div("width:240pt;margin-right:60pt", P("M", 1))), Does.Not.Contain(" cm\n"));
        Assert.That(Content(Div("overflow:hidden;width:200pt", Div("width:400pt", P("C", 1)))), Does.Not.Contain(" cm\n"));
    }
}
