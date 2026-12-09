using NUnit.Framework;

namespace FactsPDF.Tests;

// C12 tables: the user-agent border-spacing:2px of the separated border model, border-spacing values,
// empty-cells, caption-side:bottom, several row groups, multi-row headers, footers repeated on every
// page fragment and more than sixteen columns. The expected geometry is Chrome's, measured from the
// chrome-ref c12 pack (headless Chrome print, 1px = 0.75pt); the cases name the pack page they pin.
[TestFixture]
public sealed class TableSpacingAndGroupsTests
{
    private static readonly PdfOptions Small = new() { Tagged = false, PageWidth = 400, PageHeight = 300, Margin = 20 };
    private static readonly PdfOptions Long = new() { Tagged = false, PageWidth = 300, PageHeight = 200, Margin = 20 };

    // The pack's geometry paint: the table box, the cell boxes and the spacing between them all show.
    // Header cells are not bold, so the built-in font needs no bold font chain (FPDF1507).
    private const string Geometry = "html,body{margin:0}table{background:#fdd;border:1px solid #f00}td,th{border:1px solid #00f;background:#ddf}th{font-weight:normal}";
    private static readonly Rgb TableFill = new(1, 0xdd / 255d, 0xdd / 255d);
    private static readonly Rgb CellFill = new(0xdd / 255d, 0xdd / 255d, 1);
    private static readonly Rgb RowFill = new(0xcc / 255d, 1, 0xcc / 255d);

    private static List<LayoutPage> Layout(string css, string body, PdfOptions? options = null)
        => TableLayoutTests.Layout($"<style>{css}</style>{body}", options ?? Small);

    private static byte[] Pdf(string css, string body, PdfOptions? options = null)
        => TableLayoutTests.Pdf($"<style>{css}</style>{body}", options ?? Small);

    private static PaintedBox[] Filled(LayoutPage page, Rgb fill)
        => page.PaintBoxes.Where(box => box.Style.BackgroundColor == fill).ToArray();

    private static PaintedBox TableBox(LayoutPage page) => Filled(page, TableFill).Single();

    private static string Rows(int from, int to, int columns, string prefix = "")
        => string.Concat(Enumerable.Range(from, to - from + 1).Select(r =>
            "<tr>" + string.Concat(Enumerable.Range(0, columns).Select(c => $"<td>{prefix}{(char)('A' + c)}{r}</td>")) + "</tr>"));

    private const string TwoByTwo = "<table><colgroup><col style='width:30pt'><col style='width:40pt'></colgroup>"
        + "<tr><td>A1</td><td>B1</td></tr><tr><td>A2</td><td>B2</td></tr></table>";

    // default-borders: cell origin = table border 0.75pt + spacing 1.5pt; 1.5pt between cells and rows
    // and above the bottom border; the columns keep their widths and the table shrinks to them.
    [Test]
    public void UserAgentSpacingIsTwoPixelsAroundAndBetweenCells()
    {
        var page = Layout(Geometry, TwoByTwo).Single();
        var table = TableBox(page);
        var cells = Filled(page, CellFill);
        Assert.That(cells, Has.Length.EqualTo(4));
        Assert.That(table.X, Is.EqualTo(20).Within(1e-9));
        Assert.That(table.Width, Is.EqualTo(0.75 + 1.5 + 30 + 1.5 + 40 + 1.5 + 0.75).Within(1e-9));
        Assert.That(cells.Select(c => c.X - table.X), Is.EqualTo(new[] { 2.25, 33.75, 2.25, 33.75 }).Within(1e-9));
        Assert.That(cells.Select(c => c.Width), Is.EqualTo(new double[] { 30, 40, 30, 40 }).Within(1e-9));
        var h = cells[0].Height;
        Assert.That(cells[0].Top - table.Top, Is.EqualTo(2.25).Within(1e-9));
        Assert.That(cells[2].Top - cells[0].Top, Is.EqualTo(h + 1.5).Within(1e-9));
        Assert.That(table.Height, Is.EqualTo(0.75 + 1.5 + h + 1.5 + h + 1.5 + 0.75).Within(1e-9));
    }

    // spacing-one, spacing-two: one value for both axes, or horizontal then vertical.
    [TestCase("border-spacing:6px", 4.5, 4.5)]
    [TestCase("border-spacing:10px 4px", 7.5, 3)]
    [TestCase("border-spacing:0", 0, 0)]
    public void SpacingValuesSeparateColumnsAndRows(string declaration, double horizontal, double vertical)
    {
        var page = Layout(Geometry + "table{" + declaration + "}", TwoByTwo).Single();
        var table = TableBox(page);
        var cells = Filled(page, CellFill);
        Assert.That(cells[0].X - table.X, Is.EqualTo(0.75 + horizontal).Within(1e-9));
        Assert.That(cells[1].X - (cells[0].X + 30), Is.EqualTo(horizontal).Within(1e-9));
        Assert.That(cells[0].Top - table.Top, Is.EqualTo(0.75 + vertical).Within(1e-9));
        Assert.That(cells[2].Top - (cells[0].Top + cells[0].Height), Is.EqualTo(vertical).Within(1e-9));
    }

    // spacing-fraction, spacing-units: Chrome keeps whole CSS pixels (2.5px is 2px, 0.7pt is 0;
    // 0.5em at 10pt is 6px, 1mm is 3px); inherit takes the parent's value; the collapsing model ignores it.
    [TestCase("table{border-spacing:2.5px 0.7pt}", "table{border-spacing:2px 0}")]
    [TestCase("table{font-size:10pt;border-spacing:0.5em 1mm}", "table{font-size:10pt;border-spacing:6px 3px}")]
    [TestCase("div{border-spacing:8px}table{border-spacing:inherit}", "table{border-spacing:8px}")]
    [TestCase("table{border-collapse:collapse;border-spacing:10px}", "table{border-collapse:collapse}")]
    [TestCase("table{border-spacing:initial}", "table{border-spacing:0}")]
    public void SpacingComputesLikeChrome(string declared, string equivalent)
        => Assert.That(Pdf(Geometry + declared, "<div>" + TwoByTwo + "</div>"), Is.EqualTo(Pdf(Geometry + equivalent, "<div>" + TwoByTwo + "</div>")));

    [TestCase("6", "6px")]
    [TestCase("0", "0px")]
    [TestCase("  6.9px", "6px")]
    [TestCase("6.999px", "7px")]
    [TestCase("&#x9;0007legacy", "7px")]
    [TestCase("7 %", "7px")]
    [TestCase("32767", "0px")]
    [TestCase("9999999999999999999999999999", "0px")]
    [TestCase("6%", "2px")]
    [TestCase("6.%", "2px")]
    [TestCase("6*", "2px")]
    [TestCase("+6", "2px")]
    [TestCase("-6", "2px")]
    [TestCase("auto", "2px")]
    [TestCase("", "2px")]
    public void CellSpacingUsesChromiumsLegacyDimension(string attribute, string spacing)
    {
        var markup = TwoByTwo.Replace("<table>", $"<table cellspacing='{attribute}'>", StringComparison.Ordinal);
        Assert.That(Pdf(Geometry, markup), Is.EqualTo(Pdf(Geometry + $"table{{border-spacing:{spacing}}}", TwoByTwo)));
    }

    [TestCase("table{border-spacing:3px 4px}", "3px 4px")]
    [TestCase("@layer a{table{border-spacing:3px}}", "3px")]
    [TestCase("table{border-spacing:revert}", "2px")]
    [TestCase("table{border-spacing:revert-layer}", "6px")]
    [TestCase("table{border-spacing:revert-layer!important}", "6px")]
    [TestCase("@layer a{table{border-spacing:3px}}@layer b{table{border-spacing:revert-layer!important}}", "3px")]
    [TestCase("@layer a{table{border-spacing:revert-layer!important}}@layer b{table{border-spacing:3px!important}}", "6px")]
    [TestCase("@layer a{table{border-spacing:3px}}@layer b{table{border-spacing:var(--missing,revert-layer)}}", "3px")]
    public void CellSpacingSitsBelowAuthorRules(string css, string spacing)
    {
        var markup = TwoByTwo.Replace("<table>", "<table cellspacing='6'>", StringComparison.Ordinal);
        Assert.That(Pdf(Geometry + css, markup), Is.EqualTo(Pdf(Geometry + $"table{{border-spacing:{spacing}}}", TwoByTwo)));
    }

    [TestCase("table{border-collapse:collapse}", "cellspacing='6'", "table{border-collapse:collapse}")]
    [TestCase("table{border-spacing:3px}", "cellspacing='6' style='border-spacing:revert-layer'", "table{border-spacing:3px}")]
    [TestCase("table{border-spacing:3px}", "cellspacing='bogus' style='border-spacing:revert-layer'", "table{border-spacing:3px}")]
    [TestCase("table{border-spacing:3px}", "cellspacing='6' style='border-spacing:9px'", "table{border-spacing:9px}")]
    public void CellSpacingUsesNormalTableLayoutAndInlineCascade(string css, string attributes, string equivalent)
    {
        var markup = TwoByTwo.Replace("<table>", $"<table {attributes}>", StringComparison.Ordinal);
        Assert.That(Pdf(Geometry + css, markup), Is.EqualTo(Pdf(Geometry + equivalent, TwoByTwo)));
    }

    // spacing-percent-cols: percentage columns share the content width less the spacing.
    [Test]
    public void PercentageColumnsShareTheWidthLessTheSpacing()
    {
        var page = Layout("html,body{margin:0}td{background:#ddf}",
            "<table style='width:300pt'><colgroup><col style='width:30%'><col style='width:70%'></colgroup><tr><td>A1</td><td>B1</td></tr></table>").Single();
        var cells = Filled(page, CellFill);
        Assert.That(cells.Select(c => c.Width), Is.EqualTo(new[] { 0.3 * 295.5, 0.7 * 295.5 }).Within(1e-9));
        Assert.That(cells[1].X - (cells[0].X + cells[0].Width), Is.EqualTo(1.5).Within(1e-9));
    }

    // spacing-fixed-cols-full: columns written to sum to the table width leave no room for the spacing;
    // Chrome shrinks them toward their content minimums in proportion to what they can give (here the
    // empty cells' 3pt of padding and borders): 300px wide, 100px and 200px columns become 98px and 194px.
    [Test]
    public void ColumnsThatFillTheWidthShrinkToMakeRoomForTheSpacing()
    {
        var page = Layout(Geometry, "<table style='width:225pt'><colgroup><col style='width:75pt'><col style='width:150pt'></colgroup><tr><td></td><td></td></tr></table>").Single();
        var cells = Filled(page, CellFill);
        var available = 225 - 1.5 - 4.5;
        Assert.That(cells[0].Width, Is.EqualTo(3 + (available - 6) * 72 / 219).Within(1e-9));
        Assert.That(cells[1].Width, Is.EqualTo(3 + (available - 6) * 147 / 219).Within(1e-9));
        Assert.That(TableBox(page).Width, Is.EqualTo(225).Within(1e-9));
    }

    // spacing-colspan: a spanning cell covers the spacing between its columns.
    [Test]
    public void SpanningCellCoversTheSpacingBetweenItsColumns()
    {
        var page = Layout(Geometry + "table{border-spacing:8px}",
            "<table><colgroup><col style='width:30pt'><col style='width:40pt'><col style='width:20pt'></colgroup>"
            + "<tr><td colspan='2'>Spanning</td><td>C1</td></tr><tr><td>A2</td><td>B2</td><td>C2</td></tr></table>").Single();
        var cells = Filled(page, CellFill);
        Assert.That(cells[0].Width, Is.EqualTo(30 + 6 + 40).Within(1e-9));
        Assert.That(cells[1].X, Is.EqualTo(cells[4].X).Within(1e-9));
    }

    // spacing-row-bg: row and group backgrounds paint behind each cell only, never in the spacing.
    [Test]
    public void RowBackgroundsPaintOnlyBehindCells()
    {
        var page = Layout("html,body{margin:0}table{border-spacing:6px}tr{background:#cfc}",
            "<table><colgroup><col style='width:30pt'><col style='width:40pt'></colgroup><tr><td>A1</td><td>B1</td></tr></table>").Single();
        var fills = Filled(page, RowFill);
        Assert.That(fills.Select(f => f.Width), Is.EqualTo(new double[] { 30, 40 }).Within(1e-9));
        Assert.That(fills[1].X - (fills[0].X + 30), Is.EqualTo(4.5).Within(1e-9));
    }

    // spacing-long: a continuation fragment starts with its first row at the fragment's top edge (no
    // border, no spacing); the last fragment ends with the spacing and the bottom border.
    [Test]
    public void ContinuationDropsTheSpacingAboveItsFirstRow()
    {
        var pages = Layout(Geometry, "<table style='width:100%'><tbody>" + Rows(1, 24, 3) + "</tbody></table>", Long);
        Assert.That(pages, Has.Count.GreaterThan(1));
        var first = Filled(pages[0], CellFill);
        Assert.That(first[0].Top, Is.EqualTo(20 + 0.75 + 1.5).Within(1e-9));
        foreach (var page in pages.Skip(1))
            Assert.That(Filled(page, CellFill)[0].Top, Is.EqualTo(20).Within(1e-9));
        var last = pages[^1];
        var lastCell = Filled(last, CellFill)[^1];
        var table = TableBox(last);
        Assert.That(table.Top + table.Height, Is.EqualTo(lastCell.Top + lastCell.Height + 1.5 + 0.75).Within(1e-9));
        Assert.That(pages.SelectMany(p => p.Runs).Count(r => r.Text == "A24"), Is.EqualTo(1));
    }

    // long-thead-tfoot, long-tfoot-only, long-tfoot-2rows: the footer group closes every fragment, 1.5pt
    // below the fragment's last body row; the header opens every fragment at its top edge.
    [TestCase("<thead><tr><th>H1</th><th>H2</th><th>H3</th></tr></thead>", "<tr><td>F1</td><td>F2</td><td>F3</td></tr>")]
    [TestCase("", "<tr><td>F1</td><td>F2</td><td>F3</td></tr>")]
    [TestCase("<thead><tr><th>H1</th><th>H2</th><th>H3</th></tr></thead>", "<tr><td>F1</td><td>F2</td><td>F3</td></tr><tr><td colspan='3'>Total</td></tr>")]
    public void FooterRepeatsAtTheFootOfEveryFragment(string head, string footer)
    {
        var pages = Layout(Geometry + "tfoot td{background:#cfc}", $"<table style='width:100%'>{head}<tbody>{Rows(1, 24, 3)}</tbody><tfoot>{footer}</tfoot></table>", Long);
        Assert.That(pages, Has.Count.GreaterThan(2));
        Assert.That(pages.SelectMany(p => p.Runs).Count(r => r.Text == "A12"), Is.EqualTo(1));
        foreach (var page in pages)
        {
            Assert.That(page.Runs.Count(r => r.Text == "F1"), Is.EqualTo(1));
            if (head.Length > 0) Assert.That(page.Runs.Count(r => r.Text == "H1"), Is.EqualTo(1));
            var runs = page.Runs;
            var f1 = runs.FindIndex(r => r.Text == "F1");
            // Every body cell precedes the footer on its page.
            Assert.That(runs.Take(f1).Any(r => r.Text.StartsWith('A')), Is.True);
            Assert.That(runs.Skip(f1).Any(r => r.Text.Length > 1 && r.Text[0] == 'A' && char.IsDigit(r.Text[1])), Is.False);
            var footerTop = Filled(page, RowFill).Min(c => c.Top);
            var bodyBottom = Filled(page, CellFill).Max(c => c.Top + c.Height);
            Assert.That(footerTop - bodyBottom, Is.EqualTo(1.5).Within(1e-9));
        }
        if (head.Length > 0)
            foreach (var page in pages.Skip(1))
                Assert.That(Filled(page, CellFill)[0].Top, Is.EqualTo(20).Within(1e-9));
    }

    // long-tfoot-big: Chrome stops repeating a footer when the repeated header and footer take more
    // than a quarter of the page; the footer is then placed once after the last row.
    [Test]
    public void TallFooterIsPlacedOnce()
    {
        var pages = Layout(Geometry, "<table style='width:100%'><thead><tr><th>H1</th><th>H2</th><th>H3</th></tr></thead><tbody>"
            + Rows(1, 16, 3) + "</tbody><tfoot><tr><td>F1<br>x<br>x<br>x</td><td>F2</td><td>F3</td></tr></tfoot></table>", Long);
        Assert.That(pages, Has.Count.GreaterThan(1));
        Assert.That(pages.SelectMany(p => p.Runs).Count(r => r.Text == "F1"), Is.EqualTo(1));
        Assert.That(pages[^1].Runs.Any(r => r.Text == "F1"), Is.True);
        Assert.That(pages.All(p => p.Runs.Any(r => r.Text == "H1")), Is.True);
    }

    // long-tfoot-rowgroup: tfoot{display:table-row-group} places the footer rows once.
    [Test]
    public void RowGroupFooterIsPlacedOnce()
    {
        var pages = Layout(Geometry + "tfoot{display:table-row-group}", "<table style='width:100%'><tbody>" + Rows(1, 24, 3)
            + "</tbody><tfoot><tr><td>F1</td><td>F2</td><td>F3</td></tr></tfoot></table>", Long);
        Assert.That(pages.SelectMany(p => p.Runs).Count(r => r.Text == "F1"), Is.EqualTo(1));
    }

    // long-thead-2rows: every header row repeats.
    [Test]
    public void MultiRowHeaderRepeats()
    {
        var pages = Layout(Geometry, "<table style='width:100%'><thead><tr><th>H1</th><th>H2</th><th>H3</th></tr><tr><th colspan='3'>Sub</th></tr></thead><tbody>"
            + Rows(1, 24, 3) + "</tbody></table>", Long);
        Assert.That(pages, Has.Count.GreaterThan(1));
        foreach (var page in pages)
        {
            Assert.That(page.Runs.Count(r => r.Text == "H1"), Is.EqualTo(1));
            Assert.That(page.Runs.Count(r => r.Text == "Sub"), Is.EqualTo(1));
        }
    }

    // multi-thead-tfoot, tbody-after-tfoot: the first thead comes first and the first tfoot last; any
    // further thead or tfoot is a body group in source order.
    [Test]
    public void RowGroupsAreOrderedLikeChrome()
    {
        var page = Layout(Geometry, "<table><tfoot><tr><td>F</td></tr></tfoot><tbody><tr><td>B1</td></tr></tbody>"
            + "<thead><tr><th>H</th></tr></thead><tbody><tr><td>B2</td></tr></tbody><thead><tr><td>T</td></tr></thead>"
            + "<tfoot><tr><td>G</td></tr></tfoot></table>").Single();
        Assert.That(page.Runs.Select(r => r.Text), Is.EqualTo(new[] { "H", "B1", "B2", "T", "G", "F" }));
    }

    // multi-tbody: the spacing between row groups is the row spacing; each group's background reaches its cells.
    [Test]
    public void SeveralBodiesKeepTheirBackgroundsAndTheRowSpacing()
    {
        var page = Layout("html,body{margin:0}tbody.a{background:#cfc}",
            "<table><tbody class='a'><tr><td>A1</td></tr></tbody><tbody><tr><td>A2</td></tr></tbody></table>").Single();
        var green = Filled(page, RowFill).Single();
        Assert.That(page.Runs.Select(r => r.Text), Is.EqualTo(new[] { "A1", "A2" }));
        Assert.That(page.Runs[1].Baseline, Is.EqualTo(page.Runs[0].Baseline - green.Height - 1.5).Within(1e-9));
    }

    // caption-bottom: the caption sits directly below the table box, as wide as the table.
    [Test]
    public void BottomCaptionIsPlacedBelowTheTable()
    {
        var page = Layout(Geometry + "caption{caption-side:bottom;background:#cfc}",
            "<table>" + "<caption>Bottom caption</caption>" + TwoByTwo[7..] + "<p>after</p>").Single();
        var table = TableBox(page);
        var caption = Filled(page, RowFill).Single();
        Assert.That(caption.Top, Is.EqualTo(table.Top + table.Height).Within(1e-9));
        Assert.That(caption.Width, Is.EqualTo(table.Width).Within(1e-9));
        Assert.That(table.Top, Is.EqualTo(20).Within(1e-9));
        var after = page.Runs.Single(r => r.Text == "after");
        Assert.That(TextLayoutBaselineBelow(after, caption.Top + caption.Height), Is.True);
    }

    private static bool TextLayoutBaselineBelow(PlacedText run, double top) => Small.PageHeight - run.Baseline > top;

    // caption-bottom-long: a long table's bottom caption follows its last fragment only.
    [Test]
    public void BottomCaptionFollowsTheLastFragment()
    {
        var pages = Layout(Geometry + "caption{caption-side:bottom;background:#cfc}",
            "<table style='width:100%'><caption>Bottom caption</caption><thead><tr><th>H1</th><th>H2</th><th>H3</th></tr></thead><tbody>"
            + Rows(1, 24, 3) + "</tbody></table>", Long);
        Assert.That(pages, Has.Count.GreaterThan(1));
        Assert.That(pages.Take(pages.Count - 1).All(p => Filled(p, RowFill).Length == 0), Is.True);
        var table = TableBox(pages[^1]);
        Assert.That(Filled(pages[^1], RowFill).Single().Top, Is.EqualTo(table.Top + table.Height).Within(1e-9));
    }

    // empty-cells-hide, empty-cells-hide-nbsp: an empty cell (nothing but collapsible white space)
    // paints neither background nor border, but keeps its size, and the row background still shows;
    // a no-break space, an empty span or a br is content.
    [Test]
    public void HiddenEmptyCellsPaintOnlyTheRowBackground()
    {
        var page = Layout(Geometry + "table{border-spacing:6px;empty-cells:hide}tr.r{background:#cfc}",
            "<table><tr><td>A1</td><td></td><td>&#160;</td><td><span></span></td><td><br></td></tr>"
            + "<tr class='r'><td>A2</td><td> </td><td>C2</td><td>D2</td><td>E2</td></tr></table>",
            // The built-in font has no U+00A0 (FPDF1301): the fixture font has it, A, the digits and C, D, E.
            Small with { Fonts = [PdfFont.FromBytes(FontFixture.Create(listDigits: true, extraScalars: "CDE".Select(c => (int)c)))] }).Single();
        // Painted with their own fill: A1, the no-break space, the span and the br cells, and A2, C2, D2, E2.
        Assert.That(Filled(page, CellFill), Has.Length.EqualTo(8));
        // The hidden white-space cell of the second row shows only the row background, over its border box.
        var hidden = Filled(page, RowFill).Single();
        Assert.That(hidden.Style.BorderTop.Transparent, Is.True);
        Assert.That(hidden.Width, Is.EqualTo(3).Within(1e-9), "1px borders and 1px padding: an empty cell is 4px wide");
    }

    // empty-cells-show: the initial value paints empty cells; the collapsing model ignores hide.
    [TestCase("")]
    [TestCase("table{border-collapse:collapse;empty-cells:hide}")]
    public void EmptyCellsShowOrCollapsedPaintEveryCell(string css)
    {
        var page = Layout(Geometry + css, "<table><tr><td>A1</td><td></td></tr></table>").Single();
        Assert.That(Filled(page, CellFill), Has.Length.EqualTo(2));
    }

    // cols-20, cols-20-colgroup: more than sixteen columns, automatic or from a colgroup.
    [Test]
    public void TwentyColumnsRender()
    {
        var cells = string.Concat(Enumerable.Range(1, 20).Select(i => $"<td>{i}</td>"));
        var page = Layout(Geometry + "td{padding:0}", $"<table><tr>{cells}</tr><tr>{cells}</tr></table>").Single();
        Assert.That(Filled(page, CellFill), Has.Length.EqualTo(40));
        var colgroup = string.Concat(Enumerable.Repeat("<col style='width:10.5pt'>", 20));
        var fixedPage = Layout(Geometry + "td{padding:0;font-size:6pt}", $"<table><colgroup>{colgroup}</colgroup><tr>{cells}</tr></table>").Single();
        Assert.That(Filled(fixedPage, CellFill).Select(c => c.Width), Is.All.EqualTo(10.5).Within(1e-9));
        Assert.That(TableBox(fixedPage).Width, Is.EqualTo(20 * 10.5 + 21 * 1.5 + 1.5).Within(1e-9));
    }

    // long-collapse-thead-tfoot: Chrome repeats a collapsed table's footer too; its grid lines under every
    // fragment are not modelled, so it fails unless the footer is a row group placed once.
    [Test]
    public void CollapsedRepeatedFooterFailsPrecisely()
    {
        var body = "<table style='width:100%'><thead><tr><th>H1</th></tr></thead><tbody>" + Rows(1, 24, 1) + "</tbody><tfoot><tr><td>F1</td></tr></tfoot></table>";
        var error = Assert.Throws<FactsPdfException>(() => Pdf(Geometry + "table{border-collapse:collapse}", body, Long));
        Assert.That(error!.Code, Is.EqualTo("FPDF1302"));
        Assert.That(Pdf(Geometry + "table{border-collapse:collapse}tfoot{display:table-row-group}", body, Long), Is.Not.Empty);
    }

    // A table of header rows alone has no body: its rows are laid out once.
    [Test]
    public void HeaderOnlyTableRenders()
        => Assert.That(Pdf(Geometry, "<table><thead><tr><th>A</th></tr><tr><th>B</th></tr></thead></table>"),
            Is.EqualTo(Pdf(Geometry, "<table><tbody><tr><th>A</th></tr><tr><th>B</th></tr></tbody></table>")));
}
