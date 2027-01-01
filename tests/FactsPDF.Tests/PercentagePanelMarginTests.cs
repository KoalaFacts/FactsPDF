using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Bounded outside-the-border percentage margins measured from the current
/// containing-block content width, independently of the page height.
/// </summary>
[TestFixture]
public sealed class PercentagePanelMarginTests
{
    private static readonly PdfOptions Page = new() { Tagged = false,
        PageWidth = 300, PageHeight = 500, Margin = 20
    };

    // Every percentage and page-height figure below assumes the 260pt page content width and the whole
    // page height, so the user-agent 8px body margin is reset for each rendering.
    private const string NoBodyMargin = "<style>html,body{margin:0}</style>";

    private static byte[] Render(string html, PdfOptions? options = null)
    {
        using var target = new MemoryStream();
        PdfConverter.Convert(NoBodyMargin + html, target, options ?? Page);
        return target.ToArray();
    }

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        var o = options ?? Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(NoBodyMargin + html, o, default), o, default);
    }

    private static void RejectPreservingOutput(string html, string code, PdfOptions? options = null)
    {
        using var target = new MemoryStream();
        target.Write("previous-pdf"u8);
        target.Position = 3;
        var exception = Assert.Throws<FactsPdfException>(() =>
            PdfConverter.Convert(NoBodyMargin + html, target, options ?? Page));
        Assert.That(exception!.Code, Is.EqualTo(code));
        Assert.That(target.ToArray(), Is.EqualTo("previous-pdf"u8.ToArray()));
        Assert.That(target.Position, Is.EqualTo(3));
    }

    [TestCase("div")]
    [TestCase("section")]
    [TestCase("article")]
    [TestCase("blockquote")]
    public void PercentageMarginsReserveRealOutsideSpaceAndPaintAtMeasuredPosition(string tag)
    {
        var actual = "<" + tag + " style='margin-top:10%;margin-bottom:5%;" +
            "padding:4pt;background:#ddeeff'><p style='margin:0'>MEASURED</p></" + tag + ">" +
            "<p style='margin:0'>AFTER</p>";
        var oracle = actual.Replace("margin-top:10%;margin-bottom:5%",
            "margin-top:26pt;margin-bottom:13pt");
        Assert.That(Render(actual), Is.EqualTo(Render(oracle)));
        var box = Layout(actual).Single().PaintBoxes.Single(x => x.Style.BackgroundColor.HasValue);
        Assert.That(box.Top, Is.EqualTo(46).Within(0.000001));
    }

    [Test]
    public void NestedPercentageMarginsUseTheInnerContainingWidthNotThePageOrParentOuterWidth()
    {
        const string start = "<section style='width:180pt;margin-top:10%;padding:4pt;background:#ddeeff'>" +
            "<article style='margin-top:";
        const string middle = ";margin-bottom:";
        const string end = ";background:#bbddff'><p style='margin:0'>NESTED</p></article>" +
            "</section><p style='margin:0'>AFTER</p>";
        var actual = start + "12.5%" + middle + "5%" + end;
        var oracle = start.Replace("margin-top:10%", "margin-top:26pt") +
            "22.5pt" + middle + "9pt" + end;
        Assert.That(Render(actual), Is.EqualTo(Render(oracle)));
        var boxes = Layout(actual).Single().PaintBoxes;
        Assert.That(boxes.Count, Is.EqualTo(2));
        Assert.That(boxes.Min(x => x.Top), Is.EqualTo(46).Within(0.000001));
        Assert.That(boxes.Max(x => x.Top), Is.EqualTo(72.5).Within(0.000001));
    }

    [Test]
    public void ShorthandLogicalSidesAndImportantUseTheExistingPhysicalCascade()
    {
        const string html = "<style>section{margin-block:2% 1%}" +
            ".report{margin-top:10%!important;margin-bottom:4%}</style>" +
            "<section class='report' style='margin:1% 0 3%'>" +
            "<p style='margin:0'>CASCADE</p></section>";
        const string oracle = "<section style='margin-top:26pt;margin-bottom:7.8pt'>" +
            "<p style='margin:0'>CASCADE</p></section>";
        Assert.That(Render(html), Is.EqualTo(Render(oracle)));

        const string logical = "<article style='margin-block-start:10%;margin-block-end:5%'>" +
            "<p style='margin:0'>LOGICAL</p></article>";
        const string physical = "<article style='margin-top:26pt;margin-bottom:13pt'>" +
            "<p style='margin:0'>LOGICAL</p></article>";
        Assert.That(Render(logical), Is.EqualTo(Render(physical)));
    }

    [Test]
    public void PanelInheritanceRetainsPercentageUntilTheChildKnowsItsOwnWidth()
    {
        const string percent = "<section style='width:180pt;margin-top:10%'>" +
            "<article style='margin-top:inherit;margin-bottom:unset'>" +
            "<p style='margin:0'>INHERIT</p></article></section>";
        const string points = "<section style='width:180pt;margin-top:26pt'>" +
            "<article style='margin-top:18pt;margin-bottom:0'>" +
            "<p style='margin:0'>INHERIT</p></article></section>";
        Assert.That(Render(percent), Is.EqualTo(Render(points)));
    }

    [Test]
    public void StandaloneHorizontalRuleUsesTheSameParentWidth()
    {
        const string percent = "<p style='margin:0'>TOP</p>" +
            "<hr style='margin-top:10%;margin-bottom:5%'>" +
            "<p style='margin:0'>END</p>";
        Assert.That(Render(percent), Is.EqualTo(Render(percent.Replace(
            "margin-top:10%;margin-bottom:5%", "margin-top:26pt;margin-bottom:13pt"))));
    }

    [Test]
    public void PercentMarginOnLongContinuedPanelAppearsOnlyOnFirstAndLastFragment()
    {
        var page = Page with { PageHeight = 150 };
        // Retain a genuine multi-page painted box, while reserving enough
        // final-fragment space for the 13pt closing margin and lower border.
        // A 30-row fixture on a 160pt page is intentionally unplaceable.
        var rows = string.Join("<br>", Enumerable.Range(1, 16).Select(i => $"Row-{i:00}"));
        var actual = "<section style='width:150pt;margin:10% auto 5%;" +
            "padding:4pt;border:1pt solid blue;background:#ddeeff'>" +
            "<p style='margin:0'>" + rows + "</p></section>";
        var oracle = actual.Replace("margin:10% auto 5%", "margin:26pt auto 13pt");
        Assert.That(Render(actual, page), Is.EqualTo(Render(oracle, page)));
        var pages = Layout(actual, page);
        Assert.That(pages.Count, Is.GreaterThan(1));
        Assert.That(pages.SelectMany(p => p.Runs).Count(), Is.EqualTo(16));
        var painted = pages.SelectMany(p => p.PaintBoxes).ToArray();
        Assert.That(painted.Length, Is.EqualTo(pages.Count));
        Assert.That(painted[0].Top, Is.EqualTo(46).Within(0.000001));
        Assert.That(painted.Skip(1).All(p => Math.Abs(p.Top - 20) < 0.000001), Is.True);
    }

    [TestCase("<p style='margin-top:-10%'>PARAGRAPH</p>", "FPDF1202")]
    [TestCase("<h2 style='margin-bottom:-5%'>HEADING</h2>", "FPDF1202")]
    [TestCase("<div style='margin-top:10%'><ul><li><p style='margin-top:10%'>WRONG CONTEXT</p></li></ul></div>", "FPDF1201")]
    [TestCase("<section style='margin-bottom:10%'><ol><li><p style='margin-bottom:5%'>WRONG CONTEXT</p></li></ol></section>", "FPDF1201")]
    [TestCase("<ul><li><section style='margin-top:5%'><p>LIST</p></section></li></ul>", "FPDF1201")]
    [TestCase("<ol><li><article style='margin-block-end:8%'><p>LIST</p></article></li></ol>", "FPDF1201")]
    [TestCase("<section style='margin-top:auto'>INVALID</section>", "FPDF1202")]
    [TestCase("<section style='margin-top:-1%'>INVALID</section>", "FPDF1202")]
    [TestCase("<section style='margin-top:10001%'>INVALID</section>", "FPDF1202")]
    [TestCase("<section style='margin:10% 0 auto'>INVALID</section>", "FPDF1202")]
    [TestCase("<ol style='margin-top:10%'><li>INVALID</li></ol>", "FPDF1201")]
    public void UnsupportedMarginsFailExplicitlyWithoutChangingTheExistingPdf(string html, string code)
        => RejectPreservingOutput(html, code);

    // The body is a real box with a margin of its own, so a percentage resolves against the page
    // content width like any other block: 10% of 260pt is 26pt.
    [Test]
    public void BodyPercentageMarginResolvesAgainstThePageContentWidth()
    {
        var body = Layout("<body style='margin-top:10%'><p style='margin:0'>BODY</p></body>");
        var reference = Layout("<body style='margin-top:26pt'><p style='margin:0'>BODY</p></body>");
        Assert.That(body.Single().Runs.Single().Baseline,
            Is.EqualTo(reference.Single().Runs.Single().Baseline).Within(0.000001));
        Assert.That(Render("<body style='margin-top:10%'><p style='margin:0'>BODY</p></body>"),
            Is.EqualTo(Render("<body style='margin-top:26pt'><p style='margin:0'>BODY</p></body>")));
        Assert.That(body.Single().Runs.Single().Baseline,
            Is.EqualTo(Layout("<p style='margin:26pt 0 0'>BODY</p>").Single().Runs.Single().Baseline).Within(0.000001));
    }

    // A negative margin is valid CSS, so only one that applies can fail.
    [TestCase("<style>p{margin-top:-5%}p{margin-top:0!important}</style><p>GOOD</p>")]
    [TestCase("<p style='margin-top:-5%;margin-top:0'>GOOD</p>")]
    public void ANegativeTextMarginThatLosesChangesNothing(string html)
        => Assert.That(Render(html), Is.EqualTo(Render("<p style='margin-top:0'>GOOD</p>")));

    [Test]
    public void ANegativeTextPercentMarginThatAppliesIsRefused()
        => RejectPreservingOutput("<p style='margin-top:-5%'>BAD</p>", "FPDF1202");

    [TestCase("20%")]
    [TestCase("52pt")]
    public void KeptCardTruncatesItsClosingOutsideMarginAtThePageEnd(string closingMargin)
    {
        var page = Page with { PageHeight = 160 };
        var leading = "<p style='margin:0'>" +
            string.Join("<br>", Enumerable.Range(1, 4).Select(i => $"LEAD-{i}")) + "</p>";
        var card = "<section style='break-inside:avoid;margin-top:10%;margin-bottom:" +
            closingMargin + ";padding:2pt;background:#ddeeff'>" +
            "<p style='margin:0'>CARD</p></section>";
        const string tail = "<p style='margin:0'>AFTER</p>";
        // Both 20% and 52pt use a 52pt closing gap at 260pt content width.
        // The card fits after the leading lines; its closing margin does not, but a margin that
        // adjoins an unforced page break is truncated, so only AFTER moves, to the top of page two.
        var pages = Layout(leading + card + tail, page);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Any(r => r.Text == "CARD"), Is.True);
        Assert.That(pages[1].Runs.Single().Text, Is.EqualTo("AFTER"));
        Assert.That(pages[1].Runs.Single().Baseline,
            Is.EqualTo(Layout(tail, page)[0].Runs.Single().Baseline).Within(0.000001));
    }

    [Test]
    public void KeptCardClosingMarginTallerThanThePageIsTruncatedNotRejected()
    {
        // Nothing follows the card, so its trailing margin has nothing to push.
        var pages = Layout(
            "<section style='break-inside:avoid;margin-top:10%;margin-bottom:40%'>" +
            "<p style='margin:0'>CARD</p></section>", Page with { PageHeight = 160 });
        Assert.That(pages, Has.Count.EqualTo(1));
        Assert.That(pages[0].Runs.Single().Text, Is.EqualTo("CARD"));
    }

    [Test]
    public void FittingEmptyPanelPercentMarginsStillReserveExactPhysicalSpace()
    {
        const string html = "<section style='margin-top:80%;margin-bottom:80%'></section>" +
            "<p style='margin:0'>AFTER EMPTY PANEL</p>";
        Assert.That(Render(html), Is.EqualTo(Render(html.Replace("80%", "208pt"))));
    }

    [TestCase("<p style='margin:0%'></p>")]
    [TestCase("<p style='margin:0;margin-top:0%'></p>")]
    [TestCase("<p style='margin-bottom:0%'></p>")]
    [TestCase("<p style='margin-block:0%'></p>")]
    [TestCase("<p style='margin:-0%'></p>")]
    [TestCase("<div><p style='margin:0%'></p></div>")]
    public void EmptyPanelZeroPercentParagraphCannotBypassCombinedPageFootprint(string child)
    {
        const string prefix = "<section style='margin-top:10%;margin-bottom:30%'>";
        const string suffix = "</section><p style='margin:0'>AFTER</p>";
        var percent = prefix + child + suffix;
        var points = prefix + child.Replace("0%", "0pt", StringComparison.Ordinal) + suffix;
        // 26pt + 78pt of parent margins cannot fit on a 100pt usable sheet.
        // A zero-percent empty child must not hide the parent from preflight.
        var shortPage = Page with { PageHeight = 140 };
        RejectPreservingOutput(percent, "FPDF1302", shortPage);
        RejectPreservingOutput(points, "FPDF1302", shortPage);

        // When the entire panel fits, 0% and 0pt must create identical PDF bytes.
        var fittingPage = Page with { PageHeight = 200 };
        Assert.That(Render(percent, fittingPage), Is.EqualTo(Render(points, fittingPage)));
        Assert.That(Layout(percent, fittingPage), Has.Count.EqualTo(1));
    }

    [TestCase("<p style='margin:0;margin-top:10%'></p>")]
    [TestCase("<p style='margin:0;margin-bottom:10%'></p>")]
    [TestCase("<div><p style='margin:0;margin-top:10%'></p></div>")]
    public void BlankPercentageSpacersCannotHideAnImpossiblePanelFootprint(string child)
    {
        const string prefix = "<section style='margin-top:10%;margin-bottom:30%'>";
        const string suffix = "</section><p style='margin:0'>AFTER</p>";
        var percent = prefix + child + suffix;
        var pointOracle = prefix + child.Replace("10%", "26pt", StringComparison.Ordinal) + suffix;
        // On a 260pt containing width, opening + blank child + closing
        // requires 26 + 26 + 78 = 130pt; a 100pt usable page cannot hold it.
        var shortPage = Page with { PageHeight = 140 };
        RejectPreservingOutput(percent, "FPDF1302", shortPage);
        RejectPreservingOutput(pointOracle, "FPDF1302", shortPage);

        // In a usable 160pt page, the original template and the resolved
        // point-value oracle must produce identical actual PDF bytes.
        var fittingPage = Page with { PageHeight = 200 };
        Assert.That(Render(percent, fittingPage), Is.EqualTo(Render(pointOracle, fittingPage)));
        Assert.That(Layout(percent, fittingPage), Has.Count.EqualTo(1));
    }

    [TestCase("<p style='margin:0;margin-bottom:24pt'>BEFORE</p>", "BEFOREAFTER")]
    [TestCase("<p style='margin:0;margin-bottom:40pt'></p>", "AFTER")]
    public void BlankPanelPreflightSharesThePrecedingParagraphGap(string leading, string expectedText)
    {
        var percent = leading + "<section style='margin-top:10%;margin-bottom:30%'>" +
            "<p style='margin:0;margin-top:10%'></p></section><p style='margin:0'>AFTER</p>";
        var pointOracle = percent.Replace("margin-top:10%'></p>", "margin-top:26pt'></p>",
            StringComparison.Ordinal);
        var page = Page with { PageHeight = 200 };
        // Two 14.4pt lines plus 26 + max(24,26) + 78 = 158.8pt.
        // An empty 40pt predecessor instead needs 26 + max(40,26) + 78 + 14.4 = 158.4pt.
        // Both fit the 160pt usable page without moving or adding a blank page.
        var pages = Layout(percent, page);
        Assert.That(pages, Has.Count.EqualTo(1));
        Assert.That(string.Concat(pages[0].Runs.Select(run => run.Text)), Is.EqualTo(expectedText));
        Assert.That(Render(percent, page), Is.EqualTo(Render(pointOracle, page)));
    }

    [TestCase("min-height")]
    [TestCase("height")]
    public void SharedBlankParagraphGapNeverDiscountsReservedPanelHeight(string property)
    {
        var html = "<p style='margin:0;margin-bottom:24pt'>BEFORE</p>" +
            "<section style='margin-top:10%;margin-bottom:30%;" + property + ":100pt'>" +
            "<p style='margin:0;margin-top:10%'></p></section><p style='margin:0'>AFTER</p>";
        var page = Page with { PageHeight = 270 };
        var pages = Layout(html, page);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Single().Text, Is.EqualTo("BEFORE"));
        Assert.That(pages[1].Runs.Single().Text, Is.EqualTo("AFTER"));
        // The panel keeps its 100pt box and 26pt opening (the blank child's margin collapses into
        // it), but its 78pt closing margin adjoins the unforced page break and is truncated:
        // AFTER starts at the top of page two.
        Assert.That(pages[1].Runs.Single().Baseline, Is.EqualTo(239.2).Within(0.000001));
        Assert.That(Render(html, page), Is.EqualTo(Render(
            html.Replace("margin-top:10%'></p>", "margin-top:26pt'></p>",
                StringComparison.Ordinal), page)));
    }

    [Test]
    public void NestedBlankPanelsCollapseTheirMarginsInsteadOfStackingThem()
    {
        const string html = "<div style='padding-top:20pt'><p style='margin:0;margin-bottom:40pt'></p>" +
            "<section style='margin-top:10%;margin-bottom:30%;background:#ddeeff'>" +
            "<p style='margin:0;margin-top:10%'></p></section></div>";
        // The empty paragraph's 40pt, the panel's 26pt and 78pt and its blank child's 26pt all
        // collapse into one 78pt gap below the 20pt padding, which fits the 140pt usable height
        // (added together they would not).
        var options = Page with { PageHeight = 180 };
        Assert.That(Layout(html, options), Has.Count.EqualTo(1));
        Assert.DoesNotThrow(() => Render(html, options));
    }

    [Test]
    public void SharedGapDoesNotInventPaintForAZeroHeightBlankPanel()
    {
        const string html = "<p style='margin:0;margin-bottom:40pt'>BUDGET</p>" +
            "<section style='margin-top:10%;margin-bottom:30%;background:#ddeeff'>" +
            "<p style='margin:0;margin-top:10%'></p></section>";
        var page = Page with { PageHeight = 200, MaxDisplayCommands = 1 };
        Assert.That(Layout(html, page), Has.Count.EqualTo(1));
        Assert.That(Render(html, page), Is.EqualTo(Render(
            html.Replace("margin-top:10%'></p>", "margin-top:26pt'></p>",
                StringComparison.Ordinal), page)));
    }

    [Test]
    public void SharedBlankParagraphGapStillMovesARealOverflowTogether()
    {
        const string panel = "<section style='margin-top:10%;margin-bottom:30%'>" +
            "<p style='margin:0;margin-top:10%'></p></section><p style='margin:0'>AFTER</p>";
        const string leading = "<p style='margin:0;margin-bottom:24pt'>ONE<br>TWO<br>THREE<br>FOUR</p>";
        var page = Page with { PageHeight = 200 };
        var fresh = Layout(panel, page);
        var moved = Layout(leading + panel, page);
        Assert.That(fresh, Has.Count.EqualTo(1));
        Assert.That(moved, Has.Count.EqualTo(2));
        Assert.That(moved[0].Runs.Any(run => run.Text == "AFTER"), Is.False);
        // The panel's collapsed margins adjoin the unforced break, so AFTER starts the new page.
        Assert.That(moved[1].Runs.Single().Baseline,
            Is.EqualTo(Layout("<p style='margin:0'>AFTER</p>", page)[0].Runs.Single().Baseline).Within(0.000001));
        Assert.That(Render(leading + panel, page), Is.EqualTo(Render(
            (leading + panel).Replace("margin-top:10%'></p>", "margin-top:26pt'></p>",
                StringComparison.Ordinal), page)));
    }

    [TestCase("hr")]
    [TestCase("section")]
    public void EmptyPercentageOutsideMarginsMoveTogetherWhenOnlyClosingGapWouldOverflow(string tag)
    {
        var page = Page with { PageHeight = 150 };
        var leading = "<p style='margin:0'>" +
            string.Join("<br>", Enumerable.Range(1, 4).Select(i => $"LEAD-{i}")) + "</p>";
        var empty = tag == "hr"
            ? "<hr style='margin-top:10%;margin-bottom:20%'>"
            : "<section style='margin-top:10%;margin-bottom:20%'></section>";
        const string tail = "<p style='margin:0'>AFTER</p>";
        // At 260pt containing width, 26pt opening + 52pt closing fit
        // a fresh 110pt page, but not the remainder after four lines.
        var fresh = Layout(empty + tail, page);
        var moved = Layout(leading + empty + tail, page);
        Assert.That(fresh, Has.Count.EqualTo(1));
        Assert.That(moved, Has.Count.EqualTo(2));
        Assert.That(moved[0].Runs.Any(r => r.Text == "AFTER"), Is.False);
        var freshTail = fresh[0].Runs.Single(r => r.Text == "AFTER");
        var movedTail = moved[1].Runs.Single(r => r.Text == "AFTER");
        // The 26pt opening margin adjoins the unforced page break and is truncated. The rule keeps its
        // 52pt closing margin (AFTER follows on the same page). An empty section's two margins
        // collapse into one that adjoins the break, so AFTER starts at the top of the page.
        Assert.That(movedTail.Baseline, Is.EqualTo(freshTail.Baseline + (tag == "hr" ? 26 : 52)).Within(0.000001),
            "The closing percentage margin must stay with its empty box across a page break.");
        if (tag == "hr")
        {
            Assert.That(moved[0].PaintBoxes, Is.Empty);
            Assert.That(moved[1].PaintBoxes.Single().Top,
                Is.EqualTo(20).Within(0.000001));
        }
        // Verify the *serialized PDF*, not only the internal layout model:
        // explicit page breaking before the empty box is an independent
        // placement oracle for the automatic keep-together decision.
        // A forced break keeps margins, so the oracle drops the ones the unforced break truncates.
        var forced = leading + "<section style='break-before:page'>" +
            empty.Replace("margin-top:10%", "margin-top:0")
                .Replace("margin-bottom:20%", tag == "hr" ? "margin-bottom:20%" : "margin-bottom:0") +
            tail + "</section>";
        Assert.That(Render(leading + empty + tail, page),
            Is.EqualTo(Render(forced, page)));
    }

    [Test]
    public void EmptyExplicitParagraphPlaceholderKeepsItsPercentageMarginsTogetherAcrossPages()
    {
        var page = Page with { PageHeight = 150 };
        var leading = "<p style='margin:0'>" +
            string.Join("<br>", Enumerable.Range(1, 4).Select(i => $"LEAD-{i}")) + "</p>";
        const string panel = "<section style='margin-top:10%;margin-bottom:20%'>" +
            "<p style='margin:0'></p></section>";
        const string tail = "<p style='margin:0'>AFTER</p>";
        var actual = leading + panel + tail;
        // The empty panel's margins collapse into one that adjoins the unforced break: truncated.
        var forced = leading + "<section style='break-before:page'>" +
            panel.Replace("margin-top:10%", "margin-top:0").Replace("margin-bottom:20%", "margin-bottom:0") + tail + "</section>";
        var pages = Layout(actual, page);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Any(r => r.Text == "AFTER"), Is.False);
        Assert.That(pages[1].Runs.Any(r => r.Text == "AFTER"), Is.True);
        Assert.That(Render(actual, page), Is.EqualTo(Render(forced, page)));
    }

    [Test]
    public void UnplaceablePercentMarginsAroundEmptyParagraphPlaceholderProtectPriorPdf()
        => RejectPreservingOutput(
            "<section style='margin-top:90%;margin-bottom:90%'>" +
            "<p style='margin:0'></p></section>", "FPDF1302");

    [TestCase("<div></div>")]
    [TestCase("<article><p style='margin:0'></p></article>")]
    [TestCase("<div></div><section><p style='margin:0'></p></section>")]
    public void UnplaceablePercentMarginsAroundUnoccupiedNestedWrappersPreservePdf(string children)
        => RejectPreservingOutput(
            "<section style='margin-top:90%;margin-bottom:90%'>" + children +
            "</section><p style='margin:0'>AFTER</p>", "FPDF1302");

    [Test]
    public void EmptyNestedWrappersAndPercentMarginsMoveTogetherToFreshPage()
    {
        var page = Page with { PageHeight = 150 };
        var leading = "<p style='margin:0'>" +
            string.Join("<br>", Enumerable.Range(1, 4).Select(i => $"LEAD-{i}")) + "</p>";
        const string panel = "<section style='margin-top:10%;margin-bottom:20%'>" +
            "<article><div><p style='margin:0'></p></div></article></section>";
        const string tail = "<p style='margin:0'>AFTER</p>";
        var actual = leading + panel + tail;
        var forced = leading + "<section style='break-before:page'>" +
            panel.Replace("margin-top:10%", "margin-top:0").Replace("margin-bottom:20%", "margin-bottom:0") + tail + "</section>";
        var pages = Layout(actual, page);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Any(r => r.Text == "AFTER"), Is.False);
        Assert.That(pages[1].Runs.Any(r => r.Text == "AFTER"), Is.True);
        Assert.That(Render(actual, page), Is.EqualTo(Render(forced, page)));
    }

    [TestCase("<article style='padding-top:4pt'><div></div></article>")]
    [TestCase("<div style='padding-top:5%;padding-bottom:2%'><section></section></div>")]
    public void OversizedOutsidePercentMarginsAroundPaddedBlankWrappersProtectPdf(string children)
        => RejectPreservingOutput(
            "<section style='margin-top:90%;margin-bottom:90%'>" + children +
            "</section><p style='margin:0'>AFTER</p>", "FPDF1302");

    [Test]
    public void PaddedNestedBlankWrappersAndOutsidePercentMarginsMoveAsOnePageFootprint()
    {
        var page = Page with { PageHeight = 150 };
        var leading = "<p style='margin:0'>" +
            string.Join("<br>", Enumerable.Range(1, 4).Select(i => $"LEAD-{i}")) + "</p>";
        const string panel = "<section style='margin-top:10%;margin-bottom:20%'>" +
            "<article style='padding-top:4pt;padding-bottom:3pt'>" +
            "<div style='padding-top:2pt'></div></article></section>";
        const string tail = "<p style='margin:0'>AFTER</p>";
        var actual = leading + panel + tail;
        // The opening margin adjoins the unforced break and is truncated; a forced break keeps it.
        var oracle = leading + "<section style='break-before:page'>" +
            panel.Replace("margin-top:10%", "margin-top:0") + tail + "</section>";
        var pages = Layout(actual, page);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Any(r => r.Text == "AFTER"), Is.False);
        Assert.That(pages[1].Runs.Any(r => r.Text == "AFTER"), Is.True);
        Assert.That(Render(actual, page), Is.EqualTo(Render(oracle, page)));
    }

    [TestCase("<div style='min-height:6pt'></div>")]
    [TestCase("<article style='height:6pt'></article>")]
    [TestCase("<article style='padding-top:2pt'><div style='min-height:4pt'></div></article>")]
    public void UnplaceablePercentMarginsAroundEmptySizedLeafProtectPreviousPdf(string children)
        => RejectPreservingOutput(
            "<section style='margin-top:90%;margin-bottom:90%'>" + children +
            "</section><p style='margin:0'>AFTER</p>", "FPDF1302");

    [TestCase("<article style='padding-top:12pt;padding-bottom:12pt'></article>")]
    [TestCase("<div style='min-height:24pt'></div>")]
    [TestCase("<section style='height:24pt'></section>")]
    public void NestedBlankHeightMustCountBeforeParentPercentageMarginsChooseThePage(string child)
    {
        var page = Page with { PageHeight = 150 };
        const string leading = "<p style='margin:0'>LEAD-1<br>LEAD-2</p>";
        var panel = "<section style='margin-top:10%;margin-bottom:15%'>" +
            child + "</section>";
        const string tail = "<p style='margin:0'>AFTER</p>";
        // 260pt containing width gives 26pt and 39pt outside margins.
        // Nested padding/height adds 24pt; all 89pt must fit together.
        // The margins alone fit after LEAD, but the full panel does not.
        var actual = leading + panel + tail;
        var oracle = leading + "<section style='break-before:page'>" +
            panel.Replace("margin-top:10%", "margin-top:0") + tail + "</section>";
        var pages = Layout(actual, page);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Any(r => r.Text == "AFTER"), Is.False);
        Assert.That(pages[1].Runs.Any(r => r.Text == "AFTER"), Is.True);
        Assert.That(Render(actual, page), Is.EqualTo(Render(oracle, page)));
    }

    [Test]
    public void EmptySizedNestedLeafAndPercentMarginsMoveTogetherToFreshPage()
    {
        var page = Page with { PageHeight = 150 };
        var leading = "<p style='margin:0'>" +
            string.Join("<br>", Enumerable.Range(1, 4).Select(i => $"LEAD-{i}")) + "</p>";
        const string panel = "<section style='margin-top:10%;margin-bottom:20%'>" +
            "<article style='padding-top:2pt'><div style='min-height:4pt'></div></article></section>";
        const string tail = "<p style='margin:0'>AFTER</p>";
        var actual = leading + panel + tail;
        var forced = leading + "<section style='break-before:page'>" +
            panel.Replace("margin-top:10%", "margin-top:0") + tail + "</section>";
        var pages = Layout(actual, page);
        Assert.That(pages, Has.Count.EqualTo(2));
        Assert.That(pages[0].Runs.Any(r => r.Text == "AFTER"), Is.False);
        Assert.That(pages[1].Runs.Any(r => r.Text == "AFTER"), Is.True);
        Assert.That(Render(actual, page), Is.EqualTo(Render(forced, page)));
    }

    [TestCase("margin-top:10pt")]
    [TestCase("margin-bottom:10pt")]
    [TestCase("margin-top:3%;margin-bottom:1%")]
    public void NestedBlankWrapperOutsideMarginsCannotHideImpossiblePercentagePanel(string innerMargin)
    {
        // 260pt containing width: parent 15% + 20% = 39pt + 52pt,
        // then at least 10pt of nested outside spacing. The 100pt usable
        // short page cannot hold the entire blank footprint.
        var html = "<section style='margin-top:15%;margin-bottom:20%'>" +
            "<article style='" + innerMargin + "'><p style='margin:0'></p></article>" +
            "</section><p style='margin:0'>AFTER</p>";
        RejectPreservingOutput(html, "FPDF1302", Page with { PageHeight = 140 });
    }

    [Test]
    public void NestedBlankOutsidePercentMarginsUseTheActualContainingWidths()
    {
        const string percentages = "<section style='margin-top:10%;margin-bottom:5%'>" +
            "<article style='width:180pt;margin-top:3%;margin-bottom:1%'>" +
            "<div style='margin-top:5%;margin-bottom:2%'></div></article></section>" +
            "<p style='margin:0'>AFTER</p>";
        const string points = "<section style='margin-top:26pt;margin-bottom:13pt'>" +
            "<article style='width:180pt;margin-top:7.8pt;margin-bottom:2.6pt'>" +
            "<div style='margin-top:9pt;margin-bottom:3.6pt'></div></article></section>" +
            "<p style='margin:0'>AFTER</p>";
        Assert.That(Render(percentages), Is.EqualTo(Render(points)));
    }

    [Test]
    public void BlankNestedPercentPaddingUsesEachWrappersContainingWidth()
    {
        const string percentages = "<section style='margin-top:10%;margin-bottom:5%'>" +
            "<article style='width:180pt;padding-top:10%;padding-bottom:5%'>" +
            "<div style='padding-top:10%;padding-bottom:5%'></div></article></section>" +
            "<p style='margin:0'>AFTER</p>";
        const string points = "<section style='margin-top:26pt;margin-bottom:13pt'>" +
            "<article style='width:180pt;padding-top:26pt;padding-bottom:13pt'>" +
            "<div style='padding-top:18pt;padding-bottom:9pt'></div></article></section>" +
            "<p style='margin:0'>AFTER</p>";
        Assert.That(Render(percentages), Is.EqualTo(Render(points)));
    }

    [TestCase("<section style='margin-top:200%'></section>")]
    [TestCase("<section style='margin-bottom:200%'><p style='margin:0'>TAIL</p></section>")]
    [TestCase("<section style='margin-top:90%;margin-bottom:90%'></section>")]
    [TestCase("<hr style='margin-top:90%;margin-bottom:90%'>")]
    public void UnplaceablePercentageMarginMustNotDisappearAtEmptyPanelOrPageBoundary(string html)
        => RejectPreservingOutput(html, "FPDF1302");

    [Test]
    public void TooLargeButSyntacticallyValidMarginFailsBeforeWriting()
        => RejectPreservingOutput("<section style='margin-top:10000%'>OVERFULL</section>",
            "FPDF1302", Page with { PageHeight = 160, MaxPages = 1 });

    [Test]
    public void PercentMarginFromUnmatchedSelectorStillRejectsInvalidSyntax()
        => RejectPreservingOutput("<style>.unmatched{margin-top:1rex}</style>" +
            "<section style='margin-top:5%'>SAFE</section>", "FPDF1202");

    [TestCase("pre")]
    [TestCase("h1")]
    [TestCase("h2")]
    [TestCase("h3")]
    [TestCase("h4")]
    [TestCase("h5")]
    [TestCase("h6")]
    public void BlankHeadingAndPreMarginsDoNotEvadeEmptyPanelPreflight(string tag)
        => VerifyBlankTextTagPanel(tag, nested: false);

    [TestCase("pre")]
    [TestCase("h1")]
    [TestCase("h2")]
    [TestCase("h3")]
    [TestCase("h4")]
    [TestCase("h5")]
    [TestCase("h6")]
    public void NestedBlankHeadingAndPreMarginsDoNotEvadeEmptyPanelPreflight(string tag)
        => VerifyBlankTextTagPanel(tag, nested: true);

    private static void VerifyBlankTextTagPanel(string tag, bool nested)
    {
        // Paragraph-like tags share the same zero-height empty-slot semantics.
        // Their nonzero top percentage must be counted with both outside margins;
        // even zero percentages must not evade the enclosing panel's page guard.
        foreach (var childMargin in new[] { "0%", "10%" })
        {
            var child = "<" + tag + " style='margin:0;margin-top:" + childMargin +
                "'></" + tag + ">";
            var contents = nested ? "<article><div>" + child + "</div></article>" : child;
            var html = "<section style='margin-top:10%;margin-bottom:30%'>" +
                contents + "</section><p style='margin:0'>AFTER</p>";
            var fixedChildMargin = childMargin == "0%" ? "0pt" : "26pt";
            var oracle = html.Replace("margin-top:" + childMargin + "'",
                "margin-top:" + fixedChildMargin + "'", StringComparison.Ordinal);

            // The 260pt containing width gives 26pt + 78pt outside margins;
            // a nonzero blank-text margin adds 26pt. Neither can occupy the
            // short page's 100pt usable height, regardless of tag or nesting.
            RejectPreservingOutput(html, "FPDF1302", Page with { PageHeight = 140 });
            RejectPreservingOutput(oracle, "FPDF1302", Page with { PageHeight = 140 });

            // On a usable 160pt page both inputs must yield identical actual
            // PDF bytes without an invented blank leading page.
            var fitting = Page with { PageHeight = 200 };
            var pages = Layout(html, fitting);
            Assert.That(pages, Has.Count.EqualTo(1));
            Assert.That(pages[0].Runs.Any(run => run.Text == "AFTER"), Is.True);
            Assert.That(Render(html, fitting), Is.EqualTo(Render(oracle, fitting)));
        }
    }
}
