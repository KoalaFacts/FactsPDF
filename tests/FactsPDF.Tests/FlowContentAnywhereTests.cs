using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Flow content anywhere (wave W9): panels, headings, pre, blockquote, figure, description lists and rules
/// inside list items, dd and table cells, laid out with the ordinary block layout as Chrome prints them;
/// display:none and the hidden attribute on every element with a box or inline content; hr in any block
/// context with Chrome's auto inline margins and its height. Distances use ten point text on 20pt lines,
/// so every expected value is a sum of line heights, margins and borders (CSS 2 section 8.3.1 collapsing,
/// a table cell being a formatting-context root). Unsupported shapes keep failing with their codes.
/// </summary>
[TestFixture]
public sealed class FlowContentAnywhereTests
{
    private const string Css = "<style>html,body{margin:0;padding:0}body{font-size:10pt;line-height:20pt}" +
        "p,ul,ol,li,table,div,h2,blockquote,figure,dl,dd,pre{margin:0;padding:0}table{border-collapse:separate;border-spacing:0}td,th{padding:0}h2,h3,th{font-weight:normal}</style>";

    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20 };
    private static readonly PdfOptions Untagged = Page with { Tagged = false };

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        var settings = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + html, settings, default), settings, default);
    }

    private static byte[] Render(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Css + html, output, Untagged);
        return output.ToArray();
    }

    private static void Reject(string html, string code, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        output.Write("EXISTING PDF"u8);
        output.Position = 3;
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Css + html, output, options ?? Page))!;
        Assert.That(error.Code, Is.EqualTo(code), error.Message);
        Assert.That(output.ToArray(), Is.EqualTo("EXISTING PDF"u8.ToArray()));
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

    private static double Distance(string body, string first = "AAA", string second = "BBB")
    {
        var pages = Layout(body);
        var a = Find(pages, first, out var pageA);
        var b = Find(pages, second, out var pageB);
        Assert.That(pageB, Is.EqualTo(pageA));
        return a.Baseline - b.Baseline;
    }

    private static string Cell(string content) =>
        $"<p>AAA</p><table style='width:100pt'><tr><td>{content}</td></tr></table><p>BBB</p>";

    // ------------------------------------------------------------------ list items and dd

    [Test]
    public void ABlockquoteInAListItemCollapsesItsMarginThroughTheItemAndCarriesTheMarker()
    {
        // 5pt top margin collapses through li and ul (no padding or border) to sit between the lines.
        Assert.That(Distance("<p>AAA</p><ul><li><blockquote style='margin:5pt 0'>BBB</blockquote></li></ul>"),
            Is.EqualTo(20 + 5).Within(0.01));
        var pages = Layout("<ul style='padding-left:30pt'><li><blockquote style='margin:0 0 0 20pt'>BBB</blockquote></li></ul>");
        var text = Find(pages, "BBB", out _);
        // The text is indented by the blockquote, while the marker hangs at the list item's edge (Chrome
        // places an outside marker against the item, aligned with the first line found inside it).
        Assert.That(text.X, Is.EqualTo(20 + 30 + 20).Within(1e-9));
        Assert.That(pages[0].Discs, Has.Count.EqualTo(1));
        Assert.That(pages[0].Discs[0].X, Is.LessThan(20 + 30));
        Assert.That(pages[0].Discs[0].Y, Is.GreaterThan(text.Baseline).And.LessThan(text.Baseline + 10));
    }

    [TestCase("<pre>BBB</pre>")]
    [TestCase("<figure>BBB</figure>")]
    [TestCase("<dl><dt>BBB</dt><dd>DDD</dd></dl>")]
    [TestCase("<section><h2 style='font-size:10pt'>BBB</h2></section>")]
    [TestCase("<div><blockquote><div>BBB</div></blockquote></div>")]
    public void FlowBlocksInAListItemPutTheMarkerOnTheirFirstLine(string content)
    {
        var pages = Layout("<ol><li>" + content + "</li></ol>");
        var text = Find(pages, "BBB", out _);
        var marker = Find(pages, "1.", out _);
        Assert.That(marker.Baseline, Is.EqualTo(text.Baseline).Within(1e-9));
    }

    [Test]
    public void AnItemDescriptionIsIndentedByTheDdStartMargin()
    {
        var pages = Layout("<ul style='padding-left:20pt'><li><dl><dt>TTT</dt><dd style='margin-left:30pt'>DDD</dd></dl></li></ul>");
        Assert.That(Find(pages, "DDD", out _).X - Find(pages, "TTT", out _).X, Is.EqualTo(30).Within(1e-9));
    }

    [Test]
    public void ListsAndBlocksNestInsideADescriptionInsideAListItem()
        => Assert.DoesNotThrow(() => Layout("<ul><li>AAA<dl><dt>T</dt><dd><blockquote><p>Q</p><ul><li>BBB</li></ul></blockquote></dd></dl></li></ul>"));

    [Test]
    public void ARuleInAListItemSitsBetweenItsLinesWithItsMargins()
        // 20pt line, 4pt margin, 1px top and bottom border (1.5pt), 4pt margin.
        => Assert.That(Distance("<ul><li>AAA<hr style='margin:4pt 0'>BBB</li></ul>"), Is.EqualTo(20 + 4 + 1.5 + 4).Within(0.01));

    [Test]
    public void AMarkedItemHoldingOnlyARuleFailsButAnUnmarkedOneRenders()
    {
        // Chrome sets the marker beside a rule in an item with no line; a marker line before it would differ.
        Reject("<ul><li><hr></li></ul>", "FPDF1201");
        Assert.DoesNotThrow(() => Layout("<ul style='list-style:none'><li><hr></li></ul>"));
        Assert.DoesNotThrow(() => Layout("<ul><li><hr>AAA</li></ul>"));
    }

    [Test]
    public void AHiddenListItemIsRemovedAndNotNumbered()
    {
        Assert.That(Render("<ol><li>AAA</li><li hidden>XXX</li><li>BBB</li></ol>"), Is.EqualTo(Render("<ol><li>AAA</li><li>BBB</li></ol>")));
        Assert.That(Render("<ol><li>AAA</li><li style='display:none'>XXX</li><li>BBB</li></ol>"), Is.EqualTo(Render("<ol><li>AAA</li><li>BBB</li></ol>")));
        var pages = Layout("<ol><li>AAA</li><li hidden>XXX</li><li>BBB</li></ol>");
        Assert.That(Find(pages, "2.", out _).Baseline, Is.EqualTo(Find(pages, "BBB", out _).Baseline).Within(1e-9));
    }

    [TestCase("<ul><li>AAA<div hidden>XXX</div>BBB</li></ul>", "<ul><li>AAABBB</li></ul>")]
    [TestCase("<ul><li><p style='display:none'>XXX</p>AAA</li></ul>", "<ul><li>AAA</li></ul>")]
    [TestCase("<ul hidden><li>XXX</li></ul><p>AAA</p>", "<p>AAA</p>")]
    public void HiddenBlocksInListsRenderAsIfAbsent(string html, string without)
        => Assert.That(Render(html), Is.EqualTo(Render(without)));

    // ------------------------------------------------------------------ table cells

    [Test]
    public void APanelInACellLaysOutAsABlockAndTheRowTakesItsHeight()
        // The panel's margins stay inside the cell (a formatting-context root): 8 + 20 + 8.
        => Assert.That(Distance(Cell("<div style='margin:8pt 0'>X</div>")), Is.EqualTo(20 + 8 + 20 + 8).Within(0.01));

    [Test]
    public void AClosingMarginStillLengthensTheRow()
        // Over-correction: the bottom margin does not collapse out through the cell.
        => Assert.That(Distance(Cell("<div style='margin-bottom:8pt'>X</div>")), Is.EqualTo(20 + 20 + 8).Within(0.01));

    [Test]
    public void SiblingBlockMarginsInACellCollapse()
        // 6pt and 10pt between two panels collapse to 10pt.
        => Assert.That(Distance(Cell("<div style='margin-bottom:6pt'>X</div><div style='margin-top:10pt'>Y</div>")),
            Is.EqualTo(20 + 20 + 10 + 20).Within(0.01));

    [Test]
    public void AHeadingInACellUsesItsMarginsAndText()
        => Assert.That(Distance(Cell("<h2 style='margin:4pt 0'>X</h2>")), Is.EqualTo(20 + 4 + 20 + 4).Within(0.01));

    [Test]
    public void TextAroundABlockInACellFormsItsOwnLines()
        => Assert.That(Distance(Cell("TT1<div>X</div>TT3"), "TT1", "TT3"), Is.EqualTo(40).Within(0.01));

    [Test]
    public void ARuleInACellTakesItsMarginsAndBorders()
        => Assert.That(Distance(Cell("<hr style='margin:3pt 0'>")), Is.EqualTo(20 + 3 + 1.5 + 3).Within(0.01));

    [TestCase("<pre>A  B</pre>")]
    [TestCase("<blockquote>A</blockquote>")]
    [TestCase("<figure><figcaption>A</figcaption></figure>")]
    [TestCase("<dl><dt>A</dt><dd>B</dd></dl>")]
    [TestCase("<dd>A</dd>")]
    [TestCase("<section><article><header><h3>A</h3></header><p>B</p><footer>C</footer></article></section>")]
    [TestCase("<nav><ul><li><div>A</div></li></ul></nav>")]
    [TestCase("<div><table style='width:60pt'><tr><td>A</td></tr></table></div>")]
    [TestCase("<ul><li>A<table style='width:40pt'><tr><td><div>B</div></td></tr></table></li></ul>")]
    public void FlowContentInACellRenders(string content)
        => Assert.DoesNotThrow(() => Layout(Cell(content)));

    [Test]
    public void AThCentresTheTextOfItsBlocks()
    {
        var pages = Layout("<table style='width:100pt'><tr><th><div>X</div></th></tr></table>");
        var run = Find(pages, "X", out _);
        Assert.That(run.X, Is.GreaterThan(20 + 40));
    }

    [TestCase("<td>AAA<div hidden>XXX</div>BBB</td>", "<td>AAABBB</td>")]
    [TestCase("<td><p hidden>XXX</p>AAA</td>", "<td>AAA</td>")]
    [TestCase("<td>AAA<span style='display:none'>XXX</span>BBB</td>", "<td>AAABBB</td>")]
    [TestCase("<td>AAA<hr hidden>BBB</td>", "<td>AAABBB</td>")]
    [TestCase("<td>AAA<table hidden><tr><td>XXX</td></tr></table>BBB</td>", "<td>AAABBB</td>")]
    public void HiddenContentInACellRendersAsIfAbsent(string cell, string without)
        => Assert.That(Render("<table style='width:100pt'><tr>" + cell + "</tr></table>"),
            Is.EqualTo(Render("<table style='width:100pt'><tr>" + without + "</tr></table>")));

    [Test]
    public void ABlockInACaptionStillFails()
        => Reject("<table><caption><div>A</div></caption><tr><td>A</td></tr></table>", "FPDF1101");

    [Test]
    public void ARowWithBlockContentTallerThanAPageStillFails()
    {
        var tall = string.Concat(Enumerable.Repeat("<div>X</div>", 30));
        Reject("<table style='width:100pt'><tr><td>" + tall + "</td></tr></table>", "FPDF1302");
    }

    // ------------------------------------------------------------------ display:none and hidden

    [TestCase("<p>AAA <span style='display:none'>XXX</span>BBB</p>", "<p>AAA BBB</p>")]
    [TestCase("<p>AAA <b hidden>XXX</b>BBB</p>", "<p>AAA BBB</p>")]
    [TestCase("<p>AAA<br hidden>BBB</p>", "<p>AAABBB</p>")]
    [TestCase("<p>AAA</p><table style='display:none'><tr><td>XXX</td></tr></table><p>BBB</p>", "<p>AAA</p><p>BBB</p>")]
    [TestCase("<div>AAA<table hidden><tr><td>XXX</td></tr></table>BBB</div>", "<div>AAABBB</div>")]
    [TestCase("<p>AAA</p><hr style='display:none'><p>BBB</p>", "<p>AAA</p><p>BBB</p>")]
    [TestCase("<p>AAA <q hidden>XXX</q>BBB</p>", "<p>AAA BBB</p>")]
    [TestCase("<p>AAA<svg width='10' height='10' style='display:none'></svg>BBB</p>", "<p>AAABBB</p>")]
    [TestCase("<p>AAA<input hidden value='x'>BBB</p>", "<p>AAABBB</p>")]
    [TestCase("<p>AAA <a href='https://example.com/' hidden>XXX</a>BBB</p>", "<p>AAA BBB</p>")]
    public void DisplayNoneAndHiddenRemoveEveryKindOfElement(string html, string without)
        => Assert.That(Render(html), Is.EqualTo(Render(without)));

    [Test]
    public void AuthorDisplayInlineCannotResurrectAHiddenSpan()
        // display:inline is not a supported value, so a page trying to show a hidden span fails rather than guessing.
        => Reject("<p>A <span hidden style='display:inline'>B</span></p>", "FPDF1202");

    [TestCase("<table><caption style='display:none'>A</caption><tr><td>A</td></tr></table>")]
    [TestCase("<body style='display:none'><p>A</p></body>")]
    public void DisplayNoneOnTablePartsAndBodyStillFails(string html)
        => Reject(html, "FPDF1201");

    [TestCase("<table><tr><td style='display:none'>A</td></tr></table>")]
    [TestCase("<table><tr style='display:none'><td>A</td></tr></table>")]
    public void DisplayNoneOnAWholeRowOrEveryCellRemovesTheRow(string html)
        => Assert.That(Render(html), Is.EqualTo(Render("")));

    [Test]
    public void HiddenSpacerRowBetweenVisibleRowsLeavesThoseRowsUnchanged()
    {
        const string withHidden = "<table><tr><td>A</td><td>B</td></tr><tr><td colspan='2' style='display:none'></td></tr><tr><td>C</td><td>D</td></tr></table>";
        const string without = "<table><tr><td>A</td><td>B</td></tr><tr><td>C</td><td>D</td></tr></table>";
        Assert.That(Render(withHidden), Is.EqualTo(Render(without)));
    }

    [TestCase("<table><tr><td hidden>A</td></tr></table>")]
    [TestCase("<table><tr hidden><td>A</td></tr></table>")]
    [TestCase("<body hidden><p>A</p></body>")]
    [TestCase("<p>A<wbr hidden>B</p>")]
    public void HiddenOnTablePartsAndBodyStillFails(string html)
        => Reject(html, "FPDF1103");

    [Test]
    public void HiddenInlineContentIsStillValidated()
        => Reject("<p>A <span hidden><blink>x</blink></span></p>", "FPDF1102");

    // ------------------------------------------------------------------ rules

    [Test]
    public void ARuleClosesAnOpenParagraph()
        => Assert.That(Render("<p>AAA<hr>BBB"), Is.EqualTo(Render("<p>AAA</p><hr>BBB")));

    [Test]
    public void ARuleWithAWidthIsCentredByItsUserAgentAutoMargins()
    {
        var box = Layout("<hr style='width:100pt;border:0;height:2pt;background:#000'>").Single().PaintBoxes.Single();
        // Chrome's hr has margin-inline:auto: the 100pt rule is centred in the 260pt content width.
        Assert.That(box.X, Is.EqualTo(20 + 80).Within(1e-9));
        Assert.That(box.Width, Is.EqualTo(100).Within(1e-9));
        // Over-correction: an explicit horizontal margin still wins over the user-agent auto.
        var left = Layout("<hr style='width:100pt;margin-left:0;border:0;height:2pt;background:#000'>").Single().PaintBoxes.Single();
        Assert.That(left.X, Is.EqualTo(20).Within(1e-9));
    }

    [Test]
    public void ARuleTakesAHeightForItsContentBox()
    {
        var box = Layout("<hr style='height:10pt'>").Single().PaintBoxes.Single();
        // 10pt content box plus the user-agent 1px top and bottom borders.
        Assert.That(box.Height, Is.EqualTo(10 + 1.5).Within(1e-9));
        Assert.DoesNotThrow(() => Layout("<ul><li>A<hr style='min-height:4pt'></li></ul>"));
    }

    [TestCase("<h2>A<hr>B</h2>")]
    [TestCase("<pre>A<hr>B</pre>")]
    public void ARuleInsideAnInlineOrParagraphBoxStillFails(string html)
        => Reject(html, "FPDF1101");

    [Test]
    public void ABlockOrRuleInsideAnInlineElementSplitsIt()
    {
        Assert.DoesNotThrow(() => Layout("<div><span>A<div>B</div>C</span></div>"));
        Assert.DoesNotThrow(() => Layout("<div><span>A<hr>B</span></div>"));
    }

    // ------------------------------------------------------------------ Tagged PDF

    private static readonly PdfWriter Tagged = Pdf.Write().WithFonts(f =>
    {
        var font = PdfFont.FromBytes(FontFixture.Create(listDigits: true, quotationMarks: true));
        f.Regular(font).Bold(font).Italic(font).BoldItalic(font);
    });

    private static string Tree(string body) =>
        new PdfObjects(Tagged.ToBytes("<html lang=\"en\"><head><title>AB report</title></head><body>" + body + "</body></html>")).Tree();

    [TestCase("<table><tr><td><h2>AB</h2><p>WiB</p></td></tr></table>", "Document(Table(TR(TD(H2(#),P(#)))))")]
    [TestCase("<table><tr><td><blockquote><p>AB</p></blockquote></td></tr></table>", "Document(Table(TR(TD(BlockQuote(P(#))))))")]
    [TestCase("<ul><li><section><p>AB</p></section></li></ul>", "Document(L(LI(Lbl(#),LBody(Sect(P(#))))))")]
    [TestCase("<p>AB <span hidden>WiB</span></p>", "Document(P(#))")]
    public void NestedFlowContentKeepsItsStructureTypes(string body, string expected)
        => Assert.That(Tree(body), Is.EqualTo(expected));
}
