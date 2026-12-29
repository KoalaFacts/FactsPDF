using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// position:relative and the box offsets as Chrome prints them (CSS 2.1 sections 9.3 and 9.4.3, CSS
/// Positioned Layout 3): the box is laid out where it stands and then everything it paints moves by its
/// offset, leaving the flow around it unchanged; left wins over right and top over bottom; left and right
/// percentages refer to the containing block's width; on a static box the offsets and z-index change
/// nothing. A positioned box whose paint would overlap other content in an order the one-layer PDF page
/// cannot reproduce, one that moves across a page break or off the page area, and absolute, fixed and
/// sticky positioning fail explicitly. clear and br clear lay out as without them, since no float exists.
/// </summary>
[TestFixture]
public sealed class RelativePositioningTests
{
    // Ten point text on 20pt lines in a 300x400pt page with 20pt margins; user-agent margins are zeroed.
    private const string Css = "<style>html,body{margin:0;padding:0}body{font-size:10pt;line-height:20pt}" +
        "p,div,ul,li,table{margin:0;padding:0}table{border-spacing:0}td{padding:0}</style>";

    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20, Tagged = false };

    private static List<LayoutPage> Layout(string body)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + body, Page, default), Page, default);

    private static byte[] Pdf(string body)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Css + body, output, Page);
        return output.ToArray();
    }

    private static FactsPdfException Fails(string body, string code)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Css + body, output, Page));
        Assert.That(error!.Code, Is.EqualTo(code), body);
        Assert.That(output.Length, Is.Zero);
        return error;
    }

    private static PlacedText Find(List<LayoutPage> pages, string text)
        => pages.SelectMany(page => page.Runs).FirstOrDefault(run => run.Text == text)
            ?? throw new AssertionException($"No run '{text}'.");

    // Asserts how far the run moved between the static and the positioned page: right and down are positive.
    private static void Moved(string still, string positioned, double dx, double dy, string text = "AAA")
    {
        var before = Find(Layout(still), text);
        var after = Find(Layout(positioned), text);
        Assert.That(after.X - before.X, Is.EqualTo(dx).Within(0.001), "x");
        Assert.That(before.Baseline - after.Baseline, Is.EqualTo(dy).Within(0.001), "y");
    }

    private static byte[] RawPdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, Page);
        return output.ToArray();
    }

    // ---------------------------------------------------------------- offsets

    [Test]
    public void LeftAndTopMoveTheBoxRightAndDownAndLeaveTheFlowAlone()
    {
        const string still = "<div>AAA</div><div>BBB</div>";
        const string positioned = "<div style='position:relative;left:12pt;top:7pt'>AAA</div><div>BBB</div>";
        Moved(still, positioned, 12, 7);
        // The next box is laid out as if its sibling had not moved.
        Moved(still, positioned, 0, 0, "BBB");
    }

    [Test]
    public void RightAndBottomAloneMoveTheBoxLeftAndUp()
        => Moved("<div style='padding:30pt'><div>AAA</div></div>",
                "<div style='padding:30pt'><div style='position:relative;right:12pt;bottom:7pt'>AAA</div></div>", -12, -7);

    // Over-constrained offsets: in left-to-right horizontal writing left wins over right and top over bottom.
    [Test]
    public void LeftWinsOverRightAndTopOverBottom()
        => Moved("<div>AAA</div>", "<div style='position:relative;left:5pt;right:40pt;top:3pt;bottom:30pt'>AAA</div>", 5, 3);

    [Test]
    public void LeftPercentageRefersToTheContainingBlockWidth()
        => Moved("<div style='width:200pt'><div>AAA</div></div>",
                "<div style='width:200pt'><div style='position:relative;left:10%'>AAA</div></div>", 20, 0);

    [TestCase("inset:5pt 10pt", 10d, 5d)]
    [TestCase("inset:4pt auto auto 6pt", 6d, 4d)]
    [TestCase("inset-inline-start:6pt;inset-block-end:4pt", 6d, -4d)]
    [TestCase("inset-inline:auto 8pt;inset-block:auto 3pt", -8d, -3d)]
    [TestCase("--x:12pt;left:var(--x)", 12d, 0d)]
    public void InsetFormsMapToThePhysicalOffsets(string offsets, double dx, double dy)
        => Moved("<div style='padding:30pt'><div>AAA</div></div>",
                $"<div style='padding:30pt'><div style='position:relative;{offsets}'>AAA</div></div>", dx, dy);

    [Test]
    public void NestedPositionedBoxesAddTheirOffsets()
        => Moved("<div><div>AAA</div></div>",
                "<div style='position:relative;left:10pt'><div style='position:relative;left:5pt;top:2pt'>AAA</div></div>", 15, 2);

    [Test]
    public void TheBackgroundAndBordersMoveWithTheText()
    {
        var still = Layout("<div style='width:100pt;background:#ddd;border:1pt solid #333'>AAA</div>")[0].PaintBoxes.Single();
        var moved = Layout("<div style='width:100pt;position:relative;left:10pt;top:5pt;background:#ddd;border:1pt solid #333'>AAA</div>")[0].PaintBoxes.Single();
        Assert.That((moved.X - still.X, moved.Top - still.Top), Is.EqualTo((10d, 5d)));
        Assert.That((moved.Width, moved.Height), Is.EqualTo((still.Width, still.Height)));
    }

    [Test]
    public void ATransformTurnsAboutTheMovedBox()
    {
        // Chrome applies a transform to the box where its relative offset put it: the matrix equals that of
        // the same box placed there by a margin (checked against Chrome's print of rotate(10deg)).
        static string[] Matrices(byte[] pdf) => System.Text.RegularExpressions.Regex
            .Matches(System.Text.Encoding.Latin1.GetString(pdf), @"[-\d. ]+ cm").Select(m => m.Value).ToArray();
        var moved = Matrices(Pdf("<div style='width:100pt;position:relative;left:40pt;transform:rotate(10deg)'>AAA</div>"));
        var placed = Matrices(Pdf("<div style='width:100pt;margin-left:40pt;transform:rotate(10deg)'>AAA</div>"));
        Assert.That(moved, Is.Not.Empty);
        Assert.That(moved, Is.EqualTo(placed));
    }

    // ---------------------------------------------------------------- what changes nothing

    [TestCase("position:relative")]
    [TestCase("position:relative;top:0;left:0;z-index:3")]
    [TestCase("position:relative;inset:auto;z-index:0")]
    // The over-correction case: offsets and z-index on a static box move and reorder nothing.
    [TestCase("top:30pt;left:30pt;z-index:-1")]
    [TestCase("inset:10pt 20pt;position:static")]
    [TestCase("position:relative;left:12pt;position:static")]
    public void APositionedBoxThatDoesNotMovePrintsLikeAStaticOne(string declarations)
        => Assert.That(Pdf($"<div style='{declarations}'>AAA</div><p>BBB</p>"), Is.EqualTo(Pdf("<div>AAA</div><p>BBB</p>")));

    [Test]
    public void OffsetsOnInlineTextAndListItemsThatStayStaticChangeNothing()
        => Assert.That(Pdf("<p>AAA <span style='top:5pt;left:5pt;z-index:2'>BBB</span></p><ul><li style='bottom:3pt;inset:1pt'>CCC</li></ul>"),
            Is.EqualTo(Pdf("<p>AAA <span>BBB</span></p><ul><li>CCC</li></ul>")));

    [TestCase("position:relative")]
    [TestCase("position:relative;top:0;left:auto")]
    [TestCase("position:relative;left:20px;left:0")]
    [TestCase("left:20px;top:5px")]
    public void APanelInAListItemThatDoesNotMovePrintsLikeAStaticOne(string declarations)
        => Assert.That(Pdf($"<ul><li><div style='{declarations}'>AAA</div></li></ul>"), Is.EqualTo(Pdf("<ul><li><div>AAA</div></li></ul>")));

    [Test]
    public void OverflowOnTheBodyAppliesToThePageAndClipsNothing()
        => Assert.That(Pdf("<body style='overflow:hidden'><div style='position:relative;top:40pt'>AAA</div></body>"),
            Is.EqualTo(Pdf("<body><div style='position:relative;top:40pt'>AAA</div></body>")));

    [Test]
    public void AZeroOffsetBoxSpanningPagesPrintsLikeAStaticOne()
    {
        var lines = string.Concat(Enumerable.Range(0, 30).Select(i => $"<p>Line {i}</p>"));
        Assert.That(Pdf($"<div style='position:relative'>{lines}</div>"), Is.EqualTo(Pdf($"<div>{lines}</div>")));
    }

    [TestCase("<html style='position:relative;top:0;z-index:4'>")]
    [TestCase("<html style='inset:auto'>")]
    public void RootElementPositioningWithoutAnOffsetChangesNothing(string root)
        => Assert.That(RawPdf(root + Css + "<p>AAA</p>"), Is.EqualTo(RawPdf("<html>" + Css + "<p>AAA</p>")));

    [Test]
    public void ANonzeroOffsetOnTheRootElementFails()
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert("<html style='top:5pt'>" + Css + "<p>AAA</p>", output, Page));
        Assert.That(error!.Code, Is.EqualTo("FPDF1201"));
    }

    [TestCase("clear:both")]
    [TestCase("clear:left")]
    [TestCase("clear:inline-end;CLEAR:Right")]
    public void ClearLaysOutAsNoneSinceNoFloatExists(string declarations)
        => Assert.That(Pdf($"<p style='{declarations}'>AAA</p><div style='{declarations}'>BBB</div>"),
            Is.EqualTo(Pdf("<p>AAA</p><div>BBB</div>")));

    [TestCase("all")]
    [TestCase("left")]
    [TestCase("both")]
    [TestCase("none")]
    public void BrClearLaysOutAsAPlainBreak(string value)
        => Assert.That(Pdf($"<p>AAA<br clear='{value}'>BBB</p>"), Is.EqualTo(Pdf("<p>AAA<br>BBB</p>")));

    // ---------------------------------------------------------------- paint order

    [Test]
    public void PositionedTextMayCoverALaterSiblingsBackground()
    {
        // Chrome paints the positioned text above the sibling's background; a PDF page paints every
        // background before any text, so both agree.
        var pages = Layout("<div style='position:relative;top:8pt'>AAA</div><div style='background:#eee'>BBB</div>");
        Assert.That(Find(pages, "AAA").Baseline, Is.EqualTo(Find(Layout("<div>AAA</div>"), "AAA").Baseline - 8).Within(0.001));
    }

    [Test]
    public void APositionedBackgroundOverLaterTextFails()
    {
        // Chrome paints the moved background above the next box's text; the PDF page would paint the
        // text above it.
        var error = Fails("<div style='position:relative;top:15pt;background:#ddd'>AAA</div><div>BBB</div>", "FPDF1201");
        Assert.That(error.Message, Does.Contain("overlaps other content"));
    }

    [Test]
    public void APositionedBoxThatClearsTheNextBoxIsAccepted()
        => Moved("<div>AAA</div><div style='margin-top:30pt'>BBB</div>",
                "<div style='position:relative;top:15pt;background:#ddd'>AAA</div><div style='margin-top:30pt'>BBB</div>", 0, 15);

    [Test]
    public void ANegativeZIndexUnderAPaintedAncestorFails()
        => Fails("<div style='background:#eee;padding:10pt'><div style='position:relative;z-index:-1'>AAA</div></div>", "FPDF1201");

    [Test]
    public void ANegativeZIndexWithNothingBelowItIsAccepted()
        => Moved("<div>AAA</div>", "<div style='position:relative;z-index:-1;left:5pt'>AAA</div>", 5, 0);

    // ---------------------------------------------------------------- refusals

    [Test]
    public void ANonzeroOffsetOnABoxSpanningPagesFails()
    {
        var lines = string.Concat(Enumerable.Range(0, 30).Select(i => $"<p>Line {i}</p>"));
        var error = Fails($"<div style='position:relative;top:2pt'>{lines}</div>", "FPDF1201");
        Assert.That(error.Message, Does.Contain("must fit on one page"));
    }

    [TestCase("<div style='position:relative;left:-30pt'>AAA</div>")]
    [TestCase("<div style='position:relative;top:-20pt'>AAA</div>")]
    public void AnOffsetOutOfThePageAreaFails(string body)
        => Assert.That(Fails(body, "FPDF1201").Message, Does.Contain("outside the page area"));

    [TestCase("<div style='position:relative;top:10%'>AAA</div>")]
    [TestCase("<div style='position:relative;bottom:5%'>AAA</div>")]
    public void APercentageTopOrBottomFails(string body)
        => Assert.That(Fails(body, "FPDF1201").Message, Does.Contain("percentage top or bottom"));

    [TestCase("fixed", "position:fixed repeats the box on every printed page")]
    [TestCase("sticky", "position:sticky is not supported")]
    public void FixedAndStickyFail(string value, string message)
    {
        Assert.That(Fails($"<div style='position:{value}'>AAA</div>", "FPDF1202").Message, Does.Contain(message));
        // An unmatched rule is checked as strictly.
        Fails($"<style>.unused{{position:{value}}}</style><p>AAA</p>", "FPDF1202");
    }

    [Test]
    public void AnEmptyNonPaintingAbsoluteSpacerIsIgnoredButAbsoluteInkFails()
    {
        // SEC/Workiva exhibits place an empty absolute spacer at the bottom of a fixed-height relative panel.
        Assert.That(Pdf("<div style='height:20pt;position:relative'><div style='bottom:0;position:absolute'><div><br></div></div></div><p>After</p>"),
            Is.EqualTo(Pdf("<div style='height:20pt;position:relative'></div><p>After</p>")));
        Assert.That(Fails("<div style='position:absolute'>AAA</div>", "FPDF1202").Message,
            Does.Contain("position:absolute takes the box out of the flow"));
        // A stylesheet may paint what the empty box holds.
        Fails("<style>span{background:green}</style><div style='position:absolute'><span></span></div>", "FPDF1202");
        Fails("<style>div::before{content:'A'}</style><div style='position:absolute'></div>", "FPDF1202");
        // An unmatched declaration is valid CSS and its element never gets a box.
        Assert.DoesNotThrow(() => Pdf("<style>.unused{position:absolute}</style><p>AAA</p>"));
    }

    [Test]
    public void AnIgnoredAbsoluteSpacerIsNotAnAncestorOfWhatFollows()
    {
        const string rules = "<style>body>p{color:#c00000}div p{font-size:20pt}</style>";
        Assert.That(Pdf(rules + "<p>A</p><div style='position:absolute'><span></span></div><p>B</p>"),
            Is.EqualTo(Pdf(rules + "<p>A</p><p>B</p>")));
    }

    [Test]
    public void AnAbsoluteBottomChildOfAnEmptyFixedHeightRelativePanelSitsAtItsBottom()
    {
        const string fixedHeight = "<div style='height:61.2pt;position:relative;width:100%'>";
        var normal = Layout(fixedHeight + "<div style='width:100%'><div style='text-align:center'>2</div></div></div>");
        var absolute = Layout(fixedHeight + "<div style='bottom:0;position:absolute;width:100%'><div style='text-align:center'>2</div></div></div>");
        var normalRun = Find(normal, "2");
        var absoluteRun = Find(absolute, "2");
        // The 20pt line sits on the 61.2pt panel's bottom edge instead of its top: 41.2pt lower.
        Assert.That(normalRun.Baseline - absoluteRun.Baseline, Is.EqualTo(41.2).Within(0.01));
        Assert.That(absoluteRun.X, Is.EqualTo(normalRun.X).Within(0.01));
    }

    [Test]
    public void RelativeTopShiftsAnInlineBoxWithoutRelayout()
    {
        const string still = "<p>AAA <span style='color:#c00'>BBB</span></p>";
        Moved(still, "<p>AAA <span style='color:#c00;position:relative;top:2pt'>BBB</span></p>", 0, 2, "BBB");
        Moved(still, "<p>AAA <span style='color:#c00;position:relative;top:-3pt'>BBB</span></p>", 0, -3, "BBB");
        // Offsets without position:relative stay static and change nothing.
        Assert.That(Pdf("<p>AAA <span style='top:5pt'>BBB</span></p>"),
            Is.EqualTo(Pdf("<p>AAA <span>BBB</span></p>")));
    }

    [TestCase("<ul><li style='position:relative'>AAA</li></ul>")]
    [TestCase("<table><tr><td style='position:relative'>AAA</td></tr></table>")]
    [TestCase("<div style='display:flex'><div style='z-index:-1'>AAA</div></div>")]
    [TestCase("<div style='display:flex'><div style='position:relative;top:2pt'>AAA</div></div>")]
    [TestCase("<div style='display:flex'><div><div style='position:relative;left:2pt'>AAA</div></div></div>")]
    [TestCase("<div style='display:flex'><div><div style='position:relative;z-index:-1'>AAA</div></div></div>")]
    [TestCase("<div style='display:grid'><div><div style='position:relative;top:2pt'>AAA</div></div></div>")]
    // Inside a flex item, text that overflows the positioned box onto the next box's text.
    [TestCase("<div style='display:flex'><div><div style='position:relative;height:10pt;background:#eee'>AAA<br>CCC</div><p>BBB</p></div></div>")]
    [TestCase("<p>A <span style='position:relative;top:2pt;left:20px'>AAA</span></p>")]
    [TestCase("<p>A <span style='position:relative;right:5pt'>AAA</span></p>")]
    [TestCase("<ul><li><div style='position:relative;left:20px'>AAA</div></li></ul>")]
    [TestCase("<ul><li><div style='position:relative;z-index:-1'>AAA</div></li></ul>")]
    [TestCase("<table><tr><td><div style='top:3pt;position:relative'>AAA</div></td></tr></table>")]
    public void PositioningTheRendererCannotDrawFails(string body) => Fails(body, "FPDF1201");

    [TestCase("<div style='display:flex'><div{0}>AAA</div><div>BBB</div></div>")]
    [TestCase("<div style='display:flex'><div><div{0}>AAA</div><p>BBB</p></div></div>")]
    [TestCase("<div style='display:flex'><div><div style='display:flex'><div{0}>AAA</div></div></div></div>")]
    [TestCase("<div style='display:grid'><div><div{0}>AAA</div></div></div>")]
    public void ABoxThatDoesNotMoveStaysInFlowInAFlexOrGridItem(string body)
    {
        // Bootstrap's columns and alerts: position:relative without an offset changes nothing.
        var plain = Pdf(body.Replace("{0}", " style='background:#eee'"));
        Assert.That(Pdf(body.Replace("{0}", " style='background:#eee;position:relative'")), Is.EqualTo(plain));
        Assert.That(Pdf(body.Replace("{0}", " style='background:#eee;position:relative;z-index:2;top:0'")), Is.EqualTo(plain));
    }

    [TestCase("z-index:1.5")]
    [TestCase("z-index:2px")]
    [TestCase("z-index:auto 1")]
    [TestCase("top:none")]
    [TestCase("left:5")]
    [TestCase("inset:1pt 2pt 3pt 4pt 5pt")]
    [TestCase("inset-block:1pt 2pt 3pt")]
    [TestCase("inset:inherit 2pt")]
    [TestCase("clear:all")]
    [TestCase("position:relative static")]
    public void InvalidValuesFail(string declaration) => Fails($"<p style='{declaration}'>AAA</p>", "FPDF1202");

    // ---------------------------------------------------------------- Tagged PDF

    [Test]
    public void APositionedBoxKeepsItsPlaceInTheStructureTree()
    {
        var font = PdfFont.FromBytes(FontFixture.Create(listDigits: true, quotationMarks: true));
        var writer = FactsPDF.Pdf.Write().WithFonts(f => f.Regular(font).Bold(font).Italic(font).BoldItalic(font));
        var pdf = new PdfObjects(writer.ToBytes("<html lang=\"en\"><head><title>AB</title></head><body>" +
            "<p>AB</p><div style=\"position:relative;left:20pt;top:4pt\">WiB</div><p>AB</p></body></html>"));
        Assert.That(pdf.TreeText(), Is.EqualTo("Document(P(AB),Div(P(WiB)),P(AB))"));
    }
}
