using NUnit.Framework;

namespace FactsPDF.Tests;

public sealed class HeadingKeepTests
{
    internal static readonly PdfOptions Page = new() { PageWidth = 240, PageHeight = 100, Margin = 10 };
    internal const string Css = "<style>p,h1,h2,h3,h4,h5,h6{font-size:10pt;line-height:2;margin-top:0;margin-bottom:0;font-weight:normal}</style>";
    // Css plus a zero body margin: the user-agent sheet's 8px body margin would shift every expected page split.
    private const string Reset = Css + "<style>html,body{margin:0}</style>";
    internal static string Before(int lines) => "<p>" + string.Join("<br>", Enumerable.Repeat("BEFORE", lines)) + "</p>";
    internal static string Heading(string text = "TITLE", string extra = "") => $"<h2 style='break-after:avoid;{extra}'>{text}</h2>";
    private static string[] Pages(string html, PdfOptions? options = null) => TableLayoutTests.Layout(Reset + html, options ?? Page)
        .Select(p => string.Join(',', p.Runs.Select(r => r.Text))).ToArray();

    [Test]
    public void InsufficientTailMovesCompleteHeadingAndFirstParagraph()
        => Assert.That(Pages(Before(2) + Heading() + "<p>A<br>B</p><p>AFTER</p>"),
            Is.EqualTo(new[] { "BEFORE,BEFORE", "TITLE,A,B,AFTER" }));

    [TestCase("TITLE")] [TestCase("A<span>B</span><span style='color:red'>C</span><span style='font-size:9pt'>D</span>")]
    public void FitsHereProducesIdenticalPdfBytes(string title)
    {
        var html = Reset + Before(1) + Heading(title) + "<p>A<br>B</p>";
        Assert.That(TableLayoutTests.Pdf(html, Page), Is.EqualTo(TableLayoutTests.Pdf(html.Replace("break-after:avoid;", ""), Page)));
    }

    // As in Chrome: only one line of the paragraph would follow the heading here (orphans 2), so
    // the heading moves although the group is taller than a page; the next page then keeps two
    // lines for the widows.
    [Test]
    public void OversizedCombinationMovesWhenItsParagraphCannotKeepItsOrphans()
    {
        var html = Before(2) + Heading() + "<p>A<br>B<br>C<br>D</p>";
        Assert.That(Pages(html), Is.EqualTo(new[] { "BEFORE,BEFORE", "TITLE,A,B", "C,D" }));
    }

    // As in Chrome: two lines can follow the heading here, so the paragraph breaks inside instead
    // of moving with the heading, even though the whole group would fit a fresh page. Three lines
    // cannot keep both two orphans and two widows, so the orphans win.
    [Test]
    public void HeadingStaysWhenItsParagraphKeepsItsOrphansHere()
        => Assert.That(Pages(Before(1) + Heading() + "<p>A<br>B<br>C</p>"),
            Is.EqualTo(new[] { "BEFORE,TITLE,A,B", "C" }));

    [TestCase("break-before:page", "")]
    [TestCase("", "break-after:page")]
    public void InternalExplicitBreakWins(string paragraph, string heading)
        => Assert.That(Pages(Before(1) + Heading(extra: heading) + $"<p style='{paragraph}'>A<br>B</p>"),
            Is.EqualTo(new[] { "BEFORE,TITLE", "A,B" }));

    [Test]
    public void FirstBeforeAndFinalAfterBreaksKeepExistingPlacement()
        => Assert.That(Pages(Before(1) + Heading(extra: "break-before:page") + "<p style='break-after:page'>A</p><p>AFTER</p>"),
            Is.EqualTo(new[] { "BEFORE", "TITLE,A", "AFTER" }));

    [TestCase("")] [TestCase("<p></p><p>  </p>")]
    public void ConsecutiveMarkedHeadingsKeepWholeChain(string empty)
        => Assert.That(Pages(Before(2) + Heading("ONE") + empty + Heading("TWO") + "<p>A</p>"),
            Is.EqualTo(new[] { "BEFORE,BEFORE", "ONE,TWO,A" }));

    [Test]
    public void EmptyPercentageSpacerMovesKeptHeadingWithFirstTextParagraph()
    {
        // A 220pt containing width makes 10% exactly 22pt. The 20pt lead,
        // 20pt heading, 22pt empty spacer and 20pt follower exceed an 80pt
        // usable page, but the complete heading group fits a fresh page.
        var percentage = Before(1) + Heading()
            + "<p style='margin-top:10%;margin-bottom:0'></p><p>A</p>";
        var fixedPoint = percentage.Replace("margin-top:10%", "margin-top:22pt");
        Assert.That(Pages(percentage), Is.EqualTo(new[] { "BEFORE", "TITLE,A" }),
            "An empty spacer must not strand the keep-marked heading.");
        Assert.That(TableLayoutTests.Pdf(Reset + percentage, Page),
            Is.EqualTo(TableLayoutTests.Pdf(Reset + fixedPoint, Page)),
            "Percent and fixed-length spacers must have identical real PDF geometry.");
    }

    [Test]
    public void BreakOnlyParagraphContributesLineGeometry()
        => Assert.That(Pages(Before(2) + Heading() + "<p><br></p><p>A</p>"),
            Is.EqualTo(new[] { "BEFORE,BEFORE", "TITLE,A" }));

    [TestCase("")]
    public void BoundaryDoesNotSearchForAnotherParagraph(string suffix)
    {
        var html = Reset + Before(3) + Heading() + suffix;
        Assert.That(TableLayoutTests.Pdf(html, Page), Is.EqualTo(TableLayoutTests.Pdf(html.Replace("break-after:avoid;", ""), Page)));
    }

    // With C15's general break-after:avoid between blocks outside tables, a heading with break-after:avoid
    // followed by another heading or a div moves with it instead of breaking between them.
    [TestCase("<h2>OTHER</h2><p>A</p>", "BEFORE,BEFORE,BEFORE | TITLE,OTHER,A")]
    [TestCase("<div><p>A<br>B</p></div>", "BEFORE,BEFORE,BEFORE | TITLE,A,B")]
    public void HeadingBreakAfterAvoidMovesWithNonParagraphBlock(string suffix, string expected)
        => Assert.That(string.Join(" | ", Pages(Before(3) + Heading() + suffix)), Is.EqualTo(expected));

    [TestCase("auto")] [TestCase("initial")] [TestCase("unset")] [TestCase("inherit")]
    public void CascadeCanResetKeep(string value)
    {
        var html = Reset + "<style>h2{break-after:avoid}</style>" + Before(2) + $"<h2 style='break-after:{value}'>TITLE</h2><p>A<br>B</p>";
        Assert.That(TableLayoutTests.Pdf(html, Page), Is.EqualTo(TableLayoutTests.Pdf(html.Replace("h2{break-after:avoid}", ""), Page)));
    }

    [Test]
    public void ImportantWinsAndDoesNotImplicitlyInherit()
        => Assert.That(Pages("<style>h2{break-after:avoid!important}</style>" + Before(2) + "<h2 style='break-after:auto'>TITLE</h2><p>A<br>B</p>"),
            Is.EqualTo(new[] { "BEFORE,BEFORE", "TITLE,A,B" }));

    // Outside the bounded heading keep (on a paragraph, or a heading in a list) break-after:avoid is the
    // general avoid between boxes (PagedMediaBreakTests); with no break at the boundary it changes nothing.
    [TestCase("<p style='break-after:avoid'>A</p>")]
    [TestCase("<ul><li><div><h2 style='break-after:avoid'>A</h2><p>B</p></div></li></ul>")]
    [TestCase("<style>p{break-after:avoid}</style><p style='break-after:auto'>A</p>")]
    public void AvoidOutsideTheHeadingKeepIsTheGeneralAvoid(string html)
        => Assert.That(TableLayoutTests.Pdf(Reset + html, Page),
            Is.EqualTo(TableLayoutTests.Pdf(Reset + html.Replace("break-after:avoid", "break-after:auto"), Page)));

    [Test]
    public void ExactResourceLimitsAndAtomicFailureRemain()
    {
        var html = Reset + Before(2) + Heading() + "<p>A<br>B</p>";
        var expected = TableLayoutTests.Pdf(html, Page);
        Assert.That(TableLayoutTests.Pdf(html, Page with { MaxDisplayCommands = 5, MaxPages = 2, MaxOutputBytes = expected.Length }), Is.EqualTo(expected));
        Fails(html, "FPDF1401", Page with { MaxDisplayCommands = 4 });
        Fails(html, "FPDF1303", Page with { MaxPages = 1 });
        Fails(html, "FPDF1401", Page with { MaxOutputBytes = expected.Length - 1 });
    }

    [TestCase("", 1)] [TestCase("background-color:red", 2)]
    public void LookaheadDoesNotPreemptBudgetFailureWithLaterMissingGlyph(string decoration, int budget)
        => Fails(Reset + Heading(extra: decoration) + "<p>中文</p>", "FPDF1401", Page with { MaxDisplayCommands = budget });

    // The chain moves once (no line of the paragraph follows it here); on the fresh page breaking
    // inside the paragraph, despite its orphans, beats separating it from the kept headings.
    [Test]
    public void OversizedChainMovesOnceAndThenBreaksInsideItsParagraph()
        => Assert.That(Pages(Before(1) + Heading("ONE") + Heading("TWO") + Heading("THREE") + "<p>A<br>B</p>"),
            Is.EqualTo(new[] { "BEFORE", "ONE,TWO,THREE,A", "B" }));
    private static void Fails(string html, string code, PdfOptions options)
    {
        using var output = new MemoryStream(); output.Write("sentinel"u8); output.Position = 3;
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, options));
        Assert.That(error!.Code, Is.EqualTo(code));
        Assert.That(output.ToArray(), Is.EqualTo("sentinel"u8.ToArray()));
        Assert.That(output.Position, Is.EqualTo(3));
    }

    [Test]
    public void ParagraphPaddingBordersAndInternalMarginsMoveWithText()
    {
        var html = Before(2) + Heading(extra: "padding:2pt;border:1pt solid red;margin-bottom:3pt")
            + "<p style='padding:2pt;border:1pt solid blue;margin-top:5pt'>A<br>B</p>";
        var pages = TableLayoutTests.Layout(Reset + html, Page);
        Assert.That(pages[0].PaintBoxes, Is.Empty);
        Assert.That(pages[1].Runs.Select(r => r.Text), Is.EqualTo(new[] { "TITLE", "A", "B" }));
        Assert.That(pages[1].PaintBoxes.Select(b => b.Top), Is.EqualTo(new[] { 10d, 40.5d }));
        Assert.That(pages[1].PaintBoxes.Select(b => b.Height), Is.EqualTo(new[] { 25.5d, 45.5d }));
    }

    [TestCase("h2")]
    [TestCase("h3")]
    public void FirstHeadingInUnconsumedMarginedPanelLosesItsMarginsOnGroupPageMove(string tag)
    {
        var options = Page with { PageWidth = 300, PageHeight = 150, Margin = 20 };
        const string css = "<style>html,body{margin:0}p,h2,h3{font-size:12pt;line-height:1;margin-bottom:0;font-weight:normal}</style>";
        var lead = "<p style='margin:0'>" + string.Join("<br>", Enumerable.Repeat("LEAD", 7)) + "</p>";
        var panel = "<section style='margin-top:25pt;background:blue'>" +
            $"<{tag} style='break-after:avoid;margin-top:12pt;margin-bottom:0'>TITLE</{tag}>" +
            "<p style='margin:0'>BODY</p></section>";
        var fresh = TableLayoutTests.Layout(css + panel, options);
        var moved = TableLayoutTests.Layout(css + lead + panel, options);

        Assert.That(fresh, Has.Count.EqualTo(1));
        Assert.That(moved, Has.Count.EqualTo(2));
        Assert.That(moved[0].Runs, Has.Count.EqualTo(7));
        Assert.That(moved[1].Runs.Select(run => run.Text), Is.EqualTo(new[] { "TITLE", "BODY" }));
        // The margins adjoining an unforced page break are truncated: the panel and its heading start
        // at the top of the page, where a fresh page puts them below the collapsed 25pt margin.
        Assert.That(moved[1].PaintBoxes.Single().Top, Is.EqualTo(options.Margin).Within(0.000001));
        Assert.That(moved[1].Runs[0].Baseline,
            Is.EqualTo(fresh[0].Runs[0].Baseline + 25).Within(0.000001));
    }

    [Test]
    public void EmptyParagraphSpacingAndPaintAreMeasuredWithoutTextCommands()
    {
        var pages = TableLayoutTests.Layout(Reset + Before(2) + Heading()
            + "<p style='padding:2pt;background-color:red;margin-top:3pt;margin-bottom:5pt'></p><p>A</p>", Page);
        Assert.That(pages[0].Runs, Has.Count.EqualTo(2));
        Assert.That(pages[1].PaintBoxes.Single().Height, Is.EqualTo(4));
        Assert.That(pages[1].Runs[0].Baseline - pages[1].Runs[1].Baseline, Is.EqualTo(32));
    }

    [Test]
    public void RequiredAncestorTopMovesOnceAndDoesNotStrandPaint()
    {
        var pages = TableLayoutTests.Layout(Reset + Before(2) + "<div style='padding-top:5pt;border:1pt solid red'>"
            + Heading(extra: "margin-top:8pt") + "<p>A<br>B</p></div>", Page);
        Assert.That(pages[0].PaintBoxes, Is.Empty);
        Assert.That(pages[1].PaintBoxes.Single().Top, Is.EqualTo(10));
        // The heading's 8pt margin lies below the div's padding and border (0.75pt), so it does not adjoin
        // the page break and stays: 63.25 is 8pt lower than the heading without it.
        Assert.That(pages[1].Runs[0].Baseline, Is.EqualTo(63.25));
    }

    [TestCase("break-before:page")] [TestCase("break-after:page")]
    public void EmptyParagraphExplicitPageCancelsGroup(string property)
        => Assert.That(Pages(Before(2) + Heading() + $"<p style='{property}'></p><p>A<br>B</p>"),
            Is.EqualTo(new[] { "BEFORE,BEFORE,TITLE", "A,B" }));

    [Test]
    public void FinalParagraphExternalMarginDoesNotEnlargeGroup()
        => Assert.That(Pages(Before(2) + Heading() + "<p style='margin-bottom:100pt'>A<br>B</p>"),
            Is.EqualTo(new[] { "BEFORE,BEFORE", "TITLE,A,B" }));

    [Test]
    public void OversizedIndividualLineRetainsOriginalError()
        => Fails(Reset + Before(1) + Heading() + "<p style='line-height:9'>A</p>", "FPDF1302", Page);

    [Test]
    public void PreCanceledConversionPreservesDestination()
    {
        using var output = new MemoryStream(); output.Write("sentinel"u8);
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => PdfConverter.Convert(Reset + Heading() + "<p>A</p>", output, Page, cancellation.Token));
        Assert.That(output.ToArray(), Is.EqualTo("sentinel"u8.ToArray()));
    }

    [Test]
    public void FailedAndOversizedChainsEmitAtMostOneLookahead()
    {
        var chain = string.Concat(Enumerable.Repeat(Heading(), 1000));
        foreach (var suffix in new[] { "", "<p>A</p>", "<p style='break-before:page'>A</p>" })
        {
            var tree = HtmlDocumentReader.ReadTree(Reset + chain + suffix, Page, default);
            Assert.That(BlockLayout.Steps(tree, Page, default).OfType<LayoutHeadingGroup>().Count(), Is.LessThanOrEqualTo(1));
        }
    }

    [Test]
    public void RealWrappingUsesParagraphContentWidth()
        => Assert.That(Pages(Before(2) + Heading() + "<p style='width:30pt'>A A A A A A</p>"),
            Is.EqualTo(new[] { "BEFORE,BEFORE", "TITLE,A A A,A A A" }));

    [Test]
    public void ExplicitFontRolesAndInlineRunsRemainByteIdenticalWhenGroupFits()
    {
        var font = PdfFont.FromBytes(FontFixture.Create());
        var options = Page with { Fonts = [font], BoldFonts = [font], ItalicFonts = [font], BoldItalicFonts = [font] };
        var html = Reset + Heading("A<span>A</span><b>A</b><i>A</i><b><i>A</i></b>") + "<p>A</p>";
        Assert.That(TableLayoutTests.Pdf(html, options), Is.EqualTo(TableLayoutTests.Pdf(html.Replace("break-after:avoid;", ""), options)));
    }

    [Test]
    public void PreformattedFollowerMovesWithMarkedHeadingAndMatchesExplicitCssParagraph()
    {
        const string preStyle = "<style>pre{font-size:10pt;line-height:2;margin:0;font-weight:normal}</style>";
        var prefix = Reset + preStyle + Before(2) + Heading();
        var pre = prefix + "<pre>A\nB</pre><p>AFTER</p>";
        var paragraph = prefix + "<p style='white-space:pre'>A\nB</p><p>AFTER</p>";
        var pages = TableLayoutTests.Layout(pre, Page);
        Assert.That(pages.Select(p => string.Join(',', p.Runs.Select(r => r.Text))),
            Is.EqualTo(new[] { "BEFORE,BEFORE", "TITLE,A,B,AFTER" }),
            "A heading and the first preformatted line must share a fresh page when the tail cannot fit them.");
        Assert.That(TableLayoutTests.Pdf(pre, Page), Is.EqualTo(TableLayoutTests.Pdf(paragraph, Page)),
            "The <pre> follower must participate in heading keep exactly like a p with white-space:pre.");
    }

}
