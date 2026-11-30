using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace FactsPDF.Tests;

[TestFixture]
public sealed class ListLayoutTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 140, Margin = 20 };
    private static bool Marker(PlacedText run) => Regex.IsMatch(run.Text, @"^\d+\.$");
    // The coordinates below are measured from the page margin, so the 8px user-agent body margin is reset.
    private const string NoBodyMargin = "<style>html,body{margin:0}</style>";
    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        var o = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(NoBodyMargin + html, o, default), o, default);
    }
    private static byte[] Pdf(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? Page);
        return output.ToArray();
    }
    private static void Fails(string html, string code, PdfOptions? options = null, bool source = false)
    {
        using var output = new MemoryStream(); output.Write("sentinel"u8); output.Position = 2;
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, options ?? Page));
        Assert.That(error!.Code, Is.EqualTo(code));
        Assert.That(output.ToArray(), Is.EqualTo("sentinel"u8.ToArray()));
        Assert.That(output.Position, Is.EqualTo(2));
        if (source) Assert.That(error.SourceOffset, Is.GreaterThanOrEqualTo(0));
    }

    // The list has no marker-sized gutter: items start after the 30pt (40px) list padding and a marker box
    // ("1. " with its suffix space, rounded up to Chrome's 1/64 px unit) ends at its item's edge whatever its
    // width, so a later wide marker moves nothing.
    [TestCase(12)]
    [TestCase(100)]
    public void LaterWideMarkerSetsUniformSiblingGutter(int count)
    {
        var html = "<ol>" + string.Concat(Enumerable.Range(1, count).Select(i => $"<li>Row{i}</li>")) + "</ol>";
        var runs = Layout(html, Page with { PageHeight = 3000 }).SelectMany(p => p.Runs).ToArray();
        Assert.That(runs.Where(Marker).Select(r => r.Text), Is.EqualTo(Enumerable.Range(1, count).Select(i => $"{i}.")));
        Assert.That(runs.Where(r => !Marker(r)).Select(r => r.X), Is.All.EqualTo(20 + 30).Within(0.000001));
        foreach (var marker in runs.Where(Marker))
            Assert.That(marker.X + ListLayout.Ceil64((marker.Text.Length + 1) * 7.2), Is.EqualTo(20 + 30).Within(0.000001));
    }

    [Test]
    public void WrappedLinesAndLaterParagraphsKeepItemContentIndent()
    {
        var runs = Layout("<ol><li style='width:80pt'>alpha beta gamma delta epsilon<p>later</p></li></ol>")
            .SelectMany(p => p.Runs).ToArray();
        Assert.That(runs.Count(Marker), Is.EqualTo(1));
        Assert.That(runs.Where(r => !Marker(r)).Count(), Is.GreaterThan(2));
        Assert.That(runs.Where(r => !Marker(r)).Select(r => r.X), Is.All.EqualTo(50).Within(0.000001));
    }

    [Test]
    public void NestedListsHaveIndependentCountersAndAddTheirOwnGutter()
    {
        var runs = Layout("<ol><li>A<ol><li>B</li><li>C</li></ol>D</li><li>E</li></ol><ol><li>F</li></ol>")
            .SelectMany(p => p.Runs).ToArray();
        Assert.That(runs.Where(Marker).Select(r => r.Text), Is.EqualTo(new[] { "1.", "1.", "2.", "2.", "1." }));
        // Each list level indents its items by the 30pt list padding.
        Assert.That(runs.Single(r => r.Text == "B").X, Is.EqualTo(80));
        Assert.That(runs.Where(r => r.Text is "A" or "D" or "E" or "F").Select(r => r.X), Is.All.EqualTo(50));
    }

    // Item x = 20 + 30 list padding; text starts after 3pt border + 8pt padding; the item content is 50% of 230.
    [TestCase("left", 61)]
    [TestCase("center", 111.3)]
    [TestCase("right", 161.6)]
    public void PercentItemWidthUsesReducedContainingWidthAndMarkerStaysInGutter(string align, double x)
    {
        var runs = Layout($"<ol><li style='width:50%;padding-left:8pt;border:3pt solid red;text-align:{align}'>AA</li></ol>")[0].Runs;
        Assert.That(runs.Single(r => r.Text == "AA").X, Is.EqualTo(x).Within(0.000001));
        Assert.That(runs.Single(Marker).X, Is.EqualTo(50 - ListLayout.Ceil64(3 * 7.2)).Within(0.000001));
    }

    [Test]
    public void MarkerAndFirstLineMoveToNextPageTogether()
    {
        var pages = Layout("<p style='line-height:4'>Lead</p><ol><li>Alpha</li><li>Beta</li></ol>", Page with { PageHeight = 100 });
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Select(r => r.Text), Is.EqualTo(new[] { "Lead" }));
        Assert.That(pages[1].Runs.Select(r => r.Text), Is.EqualTo(new[] { "1.", "Alpha", "2.", "Beta" }));
        Assert.That(pages[1].Runs[0].Baseline, Is.EqualTo(pages[1].Runs[1].Baseline));
    }

    [Test]
    public void LongItemSpansPagesWithoutRepeatedMarker()
    {
        var words = string.Join(" ", Enumerable.Repeat("alpha", 50));
        var pages = Layout($"<ol><li style='width:90pt'>{words}</li><li>End</li></ol>", Page with { PageHeight = 100 });
        Assert.That(pages.Count, Is.GreaterThan(2));
        Assert.That(pages.SelectMany(p => p.Runs).Where(Marker).Select(r => r.Text), Is.EqualTo(new[] { "1.", "2." }));
        Assert.That(pages.Skip(1).Take(pages.Count - 2).SelectMany(p => p.Runs).Any(Marker), Is.False);
        Assert.That(pages.All(p => p.Runs.Count > 0), Is.True);
    }

    [Test]
    public void EmptyFirstParagraphGetsLocalStrutLineWithoutStealingLaterBaseline()
    {
        var runs = Layout("<ol><li><p></p><p>A</p></li></ol>")[0].Runs;
        Assert.That(runs.Select(r => r.Text), Is.EqualTo(new[] { "1.", "A" }));
        Assert.That(runs[0].Baseline - runs[1].Baseline, Is.EqualTo(26.4).Within(0.000001)); // 14.4 strut line + the 12pt paragraph margin
    }

    [Test]
    public void EmptyMarkedParagraphKeepsExplicitPageBreak()
    {
        var pages = Layout("<p>Lead</p><ol><li><p style='break-before:page'></p><p>A</p></li><li>B</li></ol>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Any(Marker), Is.False);
        Assert.That(pages[1].Runs.Where(Marker).Select(r => r.Text), Is.EqualTo(new[] { "1.", "2." }));
    }

    // Chrome's li-only-nested-list probe: an item holding only a nested list hangs its marker on the nested
    // list's first line, beside the inner marker, each at its own item's edge; an empty item has its own line.
    [Test]
    public void NestedOnlyItemSharesTheNestedFirstLineAndEmptyItemHasItsOwn()
    {
        var runs = Layout("<ol><li><ol><li>A</li></ol></li><li></li><li>B</li></ol>")[0].Runs;
        Assert.That(runs.Where(Marker).Select(r => r.Text), Is.EqualTo(new[] { "1.", "1.", "2.", "3." }));
        var a = runs.Single(r => r.Text == "A");
        var firstLine = runs.Where(r => r.Baseline == a.Baseline).Where(Marker).Select(r => r.X).Order().ToArray();
        Assert.That(firstLine, Is.EqualTo(new[] { 50 - ListLayout.Ceil64(21.6), 80 - ListLayout.Ceil64(21.6) }).Within(0.000001));
        Assert.That(a.X, Is.EqualTo(80).Within(0.000001));
        var two = runs.Where(Marker).ElementAt(2);
        Assert.That(two.Baseline, Is.LessThan(a.Baseline));
    }

    [Test]
    public void LargeMarkerContributesToFirstLineStrut()
    {
        var runs = Layout("<ol style='margin:0'><li style='font-size:36pt'><p style='font-size:12pt;margin:0'>A<br>B</p></li></ol>")[0].Runs;
        var marker = runs.Single(Marker);
        Assert.That(marker.Style.FontSize, Is.EqualTo(36));
        Assert.That(marker.Baseline, Is.EqualTo(87.6).Within(0.000001));
        Assert.That(marker.Baseline, Is.EqualTo(runs.Single(r => r.Text == "A").Baseline));
        Assert.That(runs.Single(r => r.Text == "B").Baseline, Is.EqualTo(66).Within(0.000001));
    }

    [TestCase("ol")]
    [TestCase("ul")]
    public void OversizedMarkerReportsItemSourceAndProtectsOutput(string tag)
    {
        var options = Page with { PageHeight = 100 };
        var html = $"<{tag}><li style='font-size:72pt'><p style='font-size:12pt'>A</p></li></{tag}>";
        Assert.That(Layout("<div style='font-size:72pt'><p style='font-size:12pt'>A</p></div>", options), Has.Count.EqualTo(1));
        using var output = new MemoryStream(); output.Write("sentinel"u8); output.Position = 2;
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, options));
        Assert.That(error!.Code, Is.EqualTo("FPDF1302"));
        Assert.That(error.SourceOffset, Is.EqualTo(html.IndexOf("<li", StringComparison.Ordinal)));
        Assert.That(output.ToArray(), Is.EqualTo("sentinel"u8.ToArray()));
        Assert.That(output.Position, Is.EqualTo(2));
        var ordinary = Assert.Throws<FactsPdfException>(() => Pdf("<p style='font-size:72pt'>A</p>", options));
        Assert.That(ordinary!.SourceOffset, Is.EqualTo(0), "A paragraph outside a list points at its own element");
    }

    [Test]
    public void EmptyListWithoutMarginDoesNotChangeOrdinaryPdfBytes()
        => Assert.That(Pdf("<ul style='margin:0'></ul><ol style='margin:0'></ol><p>A</p>"), Is.EqualTo(Pdf("<p>A</p>")));

    // An empty block's margins collapse through it, so the user-agent 1em above and below an empty
    // list is one 1em gap before the next block.
    [Test]
    public void EmptyListMarginsCollapseIntoOneGapBeforeTheNextBlock()
        => Assert.That(Pdf("<ul></ul><ol></ol><p>A</p>"), Is.EqualTo(Pdf("<p style='margin-top:12pt'>A</p>")));

    [Test]
    public void RepeatedLayoutDoesNotMutateParsedTree()
    {
        var tree = HtmlDocumentReader.ReadTree("<ol><li></li><li><ul><li>A</li></ul></li></ol>", Page, default);
        var before = BlockTreeTraversal.Paragraphs(tree, default).Count();
        var a = TextLayout.Layout(tree, Page, default);
        var b = TextLayout.Layout(tree, Page, default);
        Assert.That(PdfSerializer.Build(a, Page, default).ToArray(), Is.EqualTo(PdfSerializer.Build(b, Page, default).ToArray()));
        Assert.That(BlockTreeTraversal.Paragraphs(tree, default).Count(), Is.EqualTo(before));
        Assert.That(a.SelectMany(p => p.Runs).Count(Marker), Is.EqualTo(2));
    }

    [Test]
    public void FontlessUnorderedListUsesTwoVectorDiscs()
    {
        var pdf = Encoding.ASCII.GetString(Pdf("<ul><li>A</li><li>B</li></ul>"));
        Assert.That(Regex.Count(pdf, @" c(?:\s|$)"), Is.EqualTo(8));
        Assert.That(pdf, Does.Contain("/BaseFont /Courier"));
    }

    [TestCase("ol")]
    [TestCase("ul")]
    public void EachMarkerCountsTowardsExactCommandLimit(string tag)
    {
        var html = $"<{tag}><li>A</li><li>B</li></{tag}>";
        Assert.DoesNotThrow(() => Pdf(html, Page with { MaxDisplayCommands = 4 }));
        Fails(html, "FPDF1401", Page with { MaxDisplayCommands = 3 });
    }

    [Test]
    public void ListMarkerMissingDigitUsesItemSourceAndProtectsOutput()
        => Fails("<ol><li>A</li></ol>", "FPDF1504", Page with { Fonts = [PdfFont.FromBytes(FontFixture.Create())] }, source: true);

    [Test]
    public void ListMarkerMissingStyleDoesNotBorrowNormalChain()
        => Fails("<ol><li style='font-weight:bold'><p style='font-weight:normal'>A</p></li></ol>", "FPDF1507", source: true);

    [Test]
    public void ExplicitFontsMeasureDigitsAndFallbackSeparatelyFromBody()
    {
        var body = PdfFont.FromBytes(FontFixture.Create());
        var digits = PdfFont.FromBytes(FontFixture.Create(listDigits: true));
        var html = "<ol>" + string.Concat(Enumerable.Repeat("<li>A</li>", 100)) + "</ol>";
        var runs = Layout(html, Page with { Fonts = [body, digits], PageHeight = 3000 }).SelectMany(p => p.Runs).ToArray();
        Assert.That(runs.Where(Marker).All(r => ReferenceEquals(r.Font, digits)), Is.True);
        Assert.That(runs.Where(r => r.Text == "A").All(r => ReferenceEquals(r.Font, body)), Is.True);
        // Items start after the 30pt list padding; the marker box "100. " is (3*600 + 200 + 300)/1000*12 =
        // 27.6pt (the space from the body font), rounded up to 1/64 px, and ends at the item's edge.
        Assert.That(runs.Where(r => r.Text == "A").Select(r => r.X), Is.All.EqualTo(50));
        Assert.That(runs.Single(r => r.Text == "100.").X, Is.EqualTo(50 - ListLayout.Ceil64(27.6)).Within(0.000001));
    }

    [Test]
    public void DecimalMarkerKeepsItemRoleWhenFirstParagraphOverridesIt()
    {
        var normal = PdfFont.FromBytes(FontFixture.Create(listDigits: true));
        var bold = PdfFont.FromBytes(FontFixture.Create(listDigits: true));
        var runs = Layout("<ol><li style='font-weight:bold'><p style='font-weight:normal'>A</p></li></ol>",
            Page with { Fonts = [normal], BoldFonts = [bold] })[0].Runs;
        Assert.That(runs.Single(Marker).Font, Is.SameAs(bold));
        Assert.That(runs.Single(r => r.Text == "A").Font, Is.SameAs(normal));
    }

    [Test]
    public void DiscFitsInsideLineEvenWithNegativeFontDescentAfterLeading()
    {
        var bytes = FontFixture.Create();
        FontFixture.U16(bytes, FontFixture.Table(bytes, "hhea") + 4, 2000);
        FontFixture.U16(bytes, FontFixture.Table(bytes, "hhea") + 6, 0);
        FontFixture.U16(bytes, FontFixture.Table(bytes, "OS/2") + 68, 2000);
        FontFixture.U16(bytes, FontFixture.Table(bytes, "OS/2") + 70, 0);
        var font = PdfFont.FromBytes(bytes);
        Assert.That(font.Ascent1000, Is.EqualTo(2000));
        Assert.That(font.Descent1000, Is.EqualTo(0));
        var page = Layout("<ul style='line-height:1;margin:0'><li></li><li></li></ul>", Page with { Fonts = [font] })[0];
        // Strut ascent=18, descent=-6; disc needs descent >= -1.8.
        Assert.That(page.Discs[0].Y - page.Discs[1].Y, Is.EqualTo(16.2).Within(0.000001));
        // Blink's symbol square from the 32px whole-pixel ascent: 2/3 is 21, the side (21 + 1) / 2 = 11px and the
        // top 3 * (32 - 21) / 2 = 16px below the ascent line, so its bottom is 32 - 16 - 11 = 5px above the
        // first baseline at 120 - 18.
        Assert.That(page.Discs[0].Radius, Is.EqualTo(11 * 0.75 / 2).Within(0.000001));
        Assert.That(page.Discs[0].Y - page.Discs[0].Radius, Is.EqualTo(Page.PageHeight - Page.Margin - 18 + 5 * 0.75).Within(0.000001));
    }

    [Test]
    public void CancelledListConversionLeavesOutputAndPositionUnchanged()
    {
        using var output = new MemoryStream(); output.Write("sentinel"u8); output.Position = 2;
        Assert.Throws<OperationCanceledException>(() => PdfConverter.Convert("<ol><li>A</li></ol>", output,
            Page, new CancellationToken(true)));
        Assert.That(output.ToArray(), Is.EqualTo("sentinel"u8.ToArray()));
        Assert.That(output.Position, Is.EqualTo(2));
    }

    [Test]
    public void ListPaginationAndOutputBudgetsProtectOutput()
    {
        var words = string.Join(" ", Enumerable.Repeat("alpha", 50));
        var html = $"<ol><li style='width:90pt'>{words}</li></ol>";
        Fails(html, "FPDF1303", Page with { MaxPages = 1 });
        Fails("<ul><li>A</li></ul>", "FPDF1401", Page with { MaxOutputBytes = 100 });
    }

    [Test]
    public void DecoratedListAndItemsUseExistingSliceEdges()
    {
        var pages = Layout("<ol style='border:1pt solid red'><li style='border:1pt solid blue'><p>A</p>" +
            "<p style='break-before:page'>B</p></li><li>C</li></ol>");
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages.SelectMany(p => p.Runs).Where(Marker).Select(r => r.Text), Is.EqualTo(new[] { "1.", "2." }));
        Assert.That(pages[0].PaintBoxes.All(b => b.IsFirstFragment && !b.IsLastFragment), Is.True);
        Assert.That(pages[1].PaintBoxes.All(b => !b.IsFirstFragment && b.IsLastFragment), Is.True);
        Assert.That(pages[0].PaintBoxes.Single(b => b.Style.BorderTop.Color == new Rgb(1, 0, 0)).X, Is.EqualTo(20));
        Assert.That(pages[0].PaintBoxes.Single(b => b.Style.BorderTop.Color == new Rgb(0, 0, 1)).X, Is.EqualTo(50.75)); // 0.75pt list border + 30pt list padding
    }
}
