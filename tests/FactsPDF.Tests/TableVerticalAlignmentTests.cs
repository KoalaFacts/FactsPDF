using System.Text;
using FactsPDF.CommandLine;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>Scoped vertical placement inside whole fixed-column report table rows.</summary>
[TestFixture]
public sealed class TableVerticalAlignmentTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 220, Margin = 10 };

    private static string TwoCells(string leftStyle = "", string left = "SHORT",
        string right = "FIRST<br>SECOND<br>THIRD")
        => "<table style='width:200pt;font-size:10pt;line-height:1.2'>" +
           "<colgroup><col style='width:100pt'><col style='width:100pt'></colgroup>" +
           "<tbody><tr><td style='padding:4pt;background-color:#dce9f4;" + leftStyle + "'>" + left + "</td>" +
           "<td style='padding:4pt;background-color:#f2eee2'>" + right + "</td></tr></tbody></table>";

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
        => TableLayoutTests.Layout(html, options ?? Page);

    private static byte[] Pdf(string html, PdfOptions? options = null)
        => TableLayoutTests.Pdf(html, options ?? Page);

    private static void Reject(string html, string code, PdfOptions? options = null)
    {
        using var target = new MemoryStream();
        target.Write("PROTECTED PDF"u8);
        target.Position = 4;
        var error = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert(html, target, options ?? Page));
        Assert.That(error!.Code, Is.EqualTo(code));
        Assert.That(target.ToArray(), Is.EqualTo("PROTECTED PDF"u8.ToArray()));
        Assert.That(target.Position, Is.EqualTo(4));
        Assert.That(Pdf(TwoCells()), Is.Not.Empty,
            "A failed conversion must not poison the next independent report.");
    }

    [Test]
    public void WholeRowAlignsActualGlyphsAndPreservesPaintedCellGeometry()
    {
        var top = Layout(TwoCells("vertical-align:top")).Single();
        var middle = Layout(TwoCells("vertical-align:middle")).Single();
        var bottom = Layout(TwoCells("vertical-align:bottom")).Single();

        var first = top.Runs.Single(r => r.Text == "FIRST");
        var second = top.Runs.Single(r => r.Text == "SECOND");
        var third = top.Runs.Single(r => r.Text == "THIRD");
        Assert.That(top.Runs.Single(r => r.Text == "SHORT").Baseline,
            Is.EqualTo(first.Baseline).Within(0.000001));
        Assert.That(middle.Runs.Single(r => r.Text == "SHORT").Baseline,
            Is.EqualTo(second.Baseline).Within(0.000001));
        Assert.That(bottom.Runs.Single(r => r.Text == "SHORT").Baseline,
            Is.EqualTo(third.Baseline).Within(0.000001));

        static (double X, double Top, double Width, double Height)[] Boxes(LayoutPage page)
            => page.PaintBoxes.Select(b => (b.X, b.Top, b.Width, b.Height)).ToArray();
        Assert.That(Boxes(middle), Is.EqualTo(Boxes(top)));
        Assert.That(Boxes(bottom), Is.EqualTo(Boxes(top)));
        // The user-agent sheet makes rows and cells vertical-align:middle, so an unstyled cell in a
        // whole row renders like an authored middle and differs from top and bottom.
        Assert.That(Pdf(TwoCells()), Is.EqualTo(Pdf(TwoCells("vertical-align:middle"))),
            "The default table-cell alignment is the user-agent middle.");
        Assert.That(Pdf(TwoCells("vertical-align:top")), Is.Not.EqualTo(Pdf(TwoCells())));
        Assert.That(Pdf(TwoCells("vertical-align:bottom")), Is.Not.EqualTo(Pdf(TwoCells())));
    }

    [Test]
    public void StylesheetImportantAndCssWideValuesRespectWholeCellCascade()
    {
        var important = TwoCells("vertical-align:middle");
        important = "<style>td.priority{vertical-align:bottom!important}</style>" +
            important.Replace("<td style=", "<td class='priority' style=");
        var expected = "<style>td.priority{vertical-align:bottom!important}</style>" +
            TwoCells("vertical-align:bottom").Replace("<td style=", "<td class='priority' style=");
        Assert.That(Pdf(important), Is.EqualTo(Pdf(expected)));
        foreach (var keyword in new[] { "initial", "unset" })
            Assert.That(Pdf(TwoCells("vertical-align:" + keyword)),
                Is.EqualTo(Pdf(TwoCells("vertical-align:top"))), keyword);
        // inherit takes the row's value, which the user-agent sheet sets to middle.
        Assert.That(Pdf(TwoCells("vertical-align:inherit")),
            Is.EqualTo(Pdf(TwoCells("vertical-align:middle"))), "inherit");
    }

    [Test]
    public void ShorterBrandedImageAndItsDecorationMoveWithinWholeRow()
    {
        var image = PdfImage.FromBytes(PngFixture.Image(new byte[32 * 129], 32, 32));
        var options = Page with { Images = new Dictionary<string, PdfImage> { ["mark"] = image } };
        const string child = "<img src='mark' style='display:block;width:12pt;padding:1pt;border:1pt solid red'>";
        var top = Layout(TwoCells("vertical-align:top", child), options).Single();
        var middle = Layout(TwoCells("vertical-align:middle", child), options).Single();
        var bottom = Layout(TwoCells("vertical-align:bottom", child), options).Single();
        var totalFree = bottom.Images.Single().Top - top.Images.Single().Top;
        Assert.That(totalFree, Is.GreaterThan(0));
        Assert.That(middle.Images.Single().Top - top.Images.Single().Top,
            Is.EqualTo(totalFree / 2).Within(0.000001));
        var topBorder = top.PaintBoxes.Single(b => b.Width == 15.5);
        var midBorder = middle.PaintBoxes.Single(b => b.Width == 15.5);
        var bottomBorder = bottom.PaintBoxes.Single(b => b.Width == 15.5);
        Assert.That(midBorder.Top - topBorder.Top, Is.EqualTo(totalFree / 2).Within(0.000001));
        Assert.That(bottomBorder.Top - topBorder.Top, Is.EqualTo(totalFree).Within(0.000001));
        Assert.That(top.Images.Single().Image, Is.SameAs(image));
        Assert.That(Pdf(TwoCells("vertical-align:bottom", child), options), Is.Not.Empty);
    }

    [Test]
    public void ManyWholeRowsRepeatTableHeaderWithoutDuplicatingOrDroppingAlignedLabels()
    {
        var rows = string.Concat(Enumerable.Range(1, 10).Select(i =>
            $"<tr><td style='vertical-align:bottom;border:1pt solid blue'>R{i:00}</td>" +
            $"<td style='border:1pt solid red'>A{i:00}<br>B{i:00}<br>C{i:00}</td></tr>"));
        var html = "<style>th{font-weight:normal;vertical-align:middle}</style>" +
            "<table style='width:180pt;font-size:10pt;line-height:1.2'><colgroup>" +
            "<col style='width:90pt'><col style='width:90pt'></colgroup>" +
            "<thead><tr><th>ID</th><th>READING</th></tr></thead><tbody>" +
            rows + "</tbody></table>";
        var options = Page with { PageHeight = 135 };
        var pages = Layout(html, options);
        Assert.That(pages.Count, Is.GreaterThan(2));
        Assert.That(pages.All(p => p.Runs.Count(r => r.Text == "ID") == 1), Is.True);
        for (var i = 1; i <= 10; i++)
        {
            var label = pages.SelectMany(p => p.Runs).Single(r => r.Text == $"R{i:00}");
            var terminal = pages.SelectMany(p => p.Runs).Single(r => r.Text == $"C{i:00}");
            Assert.That(label.Baseline, Is.EqualTo(terminal.Baseline).Within(0.000001));
        }
        Assert.That(Pdf(html, options), Is.Not.Empty);
    }

    [Test]
    public void ManagedCliAndLibraryRenderIdenticalVerticallyAlignedReport()
    {
        var html = TwoCells("vertical-align:middle");
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(html));
        using var output = new MemoryStream();
        using var diagnostic = new StringWriter();
        var result = CliApplication.Run(["-", "-"], input, output, diagnostic);
        Assert.That(result, Is.Zero, diagnostic.ToString());
        Assert.That(output.ToArray(), Is.EqualTo(Pdf(html, new PdfOptions())));
    }

    [TestCase("vertical-align:baseline", "FPDF1202")]
    [TestCase("vertical-align:sub", "FPDF1202")]
    [TestCase("vertical-align:middle bottom", "FPDF1202")]
    [TestCase("vertical-align:calc(10pt)", "FPDF1202")]
    public void UnsupportedCellAlignmentsRemainStrictAndOutputPreserving(string css, string code)
        => Reject(TwoCells(css), code);

    // Inline text is an inline box that vertical-align shifts (InlineBoxModelTests).
    [Test]
    public void InlineTextTakesVerticalAlign()
        => Assert.DoesNotThrow(() => FactsPDF.Pdf.Write().ToBytes("<span style='vertical-align:middle'>TEXT</span>"));

    // On a block box vertical-align applies to nothing (Chrome 158 prints the page unchanged), so a valid
    // value is accepted and dropped.
    [TestCase("<p style='vertical-align:middle'>TEXT</p>", "<p>TEXT</p>")]
    [TestCase("<div style='vertical-align:bottom'>TEXT</div>", "<div>TEXT</div>")]
    [TestCase("<table style='vertical-align:middle'><colgroup><col style='width:100%'></colgroup><tbody><tr><td>T</td></tr></tbody></table>",
        "<table><colgroup><col style='width:100%'></colgroup><tbody><tr><td>T</td></tr></tbody></table>")]
    public void OnABlockBoxVerticalAlignIsDropped(string html, string oracle)
        => Assert.That(Pdf(html), Is.EqualTo(Pdf(oracle)));

    [TestCase("<p style='vertical-align:baseline'>TEXT <span style='VERTICAL-ALIGN:BASELINE'>MORE</span></p>", "<p>TEXT <span>MORE</span></p>")]
    [TestCase("<style>*{vertical-align:baseline}</style><div><p>TEXT</p></div>", "<div><p>TEXT</p></div>")]
    [TestCase("<style>p,span{vertical-align:baseline !important}</style><p>TEXT <span>MORE</span></p>", "<p>TEXT <span>MORE</span></p>")]
    [TestCase("<style>.unused{vertical-align:baseline}</style><p>TEXT</p>", "<p>TEXT</p>")]
    [TestCase("<style>*{vertical-align:baseline}</style><p>LINE<br>BREAK</p>", "<p>LINE<br>BREAK</p>")]
    public void InitialBaselineOutsideCellsRendersLikeTheUndeclaredPage(string html, string oracle)
        => Assert.That(Pdf(html), Is.EqualTo(Pdf(oracle)));

    // Cells inherit from their row and the row from its row group (Chrome's user-agent sheet), so an
    // alignment on either places the cells; a closer declaration, or one on the cell, wins.
    [TestCase("tr{vertical-align:top}", "td{vertical-align:top}")]
    [TestCase("tr{vertical-align:bottom}", "td{vertical-align:bottom}")]
    [TestCase("tbody{vertical-align:bottom}", "td{vertical-align:bottom}")]
    [TestCase("tbody{vertical-align:bottom}tr{vertical-align:top}", "td{vertical-align:top}")]
    [TestCase("tr{vertical-align:bottom}td{vertical-align:top}", "td{vertical-align:top}")]
    [TestCase("table{vertical-align:bottom}", "td{vertical-align:middle}")]
    [TestCase("thead{vertical-align:bottom}", "td{vertical-align:middle}")]
    public void RowAndRowGroupAlignmentReachesTheCells(string css, string oracle)
        => Assert.That(Pdf($"<style>{css}</style>" + TwoCells()), Is.EqualTo(Pdf($"<style>{oracle}</style>" + TwoCells())));

    [TestCase("<style>tr{vertical-align:baseline}</style>")]
    [TestCase("<style>tbody{vertical-align:2px}</style>")]
    [TestCase("<style>*{vertical-align:baseline}</style>")]
    [TestCase("<style>td{vertical-align:baseline}</style>")]
    public void BaselineReachingATableCellStillFails(string style)
        => Reject(style + TwoCells(), "FPDF1202");

    [Test]
    public void UnmatchedInvalidCssRuleStillRejectsAndProtectsDestination()
        => Reject("<style>.never{vertical-align:foo}</style>" + TwoCells(), "FPDF1202");


    [Test]
    public void NonterminalBottomAlignedRowIsNotRejectedByLaterTableBottomDecoration()
    {
        // Exactly 192pt of content fits a fresh 200pt page; the table's
        // 20pt bottom padding belongs to the next, terminal body row.
        // This predecessor is not an independently fragmented body row.
        var lines = string.Join("<br>", Enumerable.Range(1, 15).Select(i => $"L{i:00}"));
        var prefix = "<table style='width:180pt;font-size:10pt;line-height:1.2;padding-bottom:20pt'>" +
            "<colgroup><col style='width:90pt'><col style='width:90pt'></colgroup><tbody>";
        var leading = "<tr><td style='vertical-align:bottom;padding:6pt'>SHORT</td>" +
            "<td style='padding:6pt'>" + lines + "</td></tr>";
        var physical = "<tr><td style='padding:174pt 6pt 6pt 6pt'>SHORT</td>" +
            "<td style='padding:6pt'>" + lines + "</td></tr>";
        const string trailer = "<tr><td>NEXT</td><td>TAIL</td></tr></tbody></table>";
        var options = Page with { PageHeight = 220 };
        var html = prefix + leading + trailer;
        var pages = Layout(html, options);
        Assert.That(pages.Count, Is.EqualTo(2));
        Assert.That(pages[0].Runs.Single(r => r.Text == "SHORT").Baseline,
            Is.EqualTo(pages[0].Runs.Single(r => r.Text == "L15").Baseline).Within(0.000001));
        Assert.That(pages[1].Runs.Select(r => r.Text), Does.Contain("TAIL"));
        Assert.That(Pdf(html, options), Is.EqualTo(Pdf(prefix + physical + trailer, options)),
            "The valid nonterminal row must render like its independently specified physical offset.");

        // Without the second occupied row the same row becomes terminal:
        // bottom padding now makes it splittable and bottom alignment must
        // fail safely instead of silently top-aligning its fragments.
        Reject(prefix + leading + "</tbody></table>", "FPDF1302", options);
    }

    [TestCase("middle")]
    [TestCase("bottom")]
    public void RowsRequiringIndependentPageFragmentationRejectInsteadOfFakingTopAlignment(string value)
    {
        var html = TableRowFragmentationTests.Pair("BRIEF",
            TableRowFragmentationTests.Lines("CHECK", 30),
            leftStyle: $"vertical-align:{value}", header: false);
        Reject(html, "FPDF1302", new PdfOptions { PageWidth = 300, PageHeight = 100, Margin = 10 });
    }
}
