using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// position:absolute and position:fixed (CSS 2.1 sections 10.3.7 and 10.6.4), with positions read from Chrome. The page
/// area starts at 20pt and is 199.5pt by 259.5pt for these boxes (whole CSS pixels); the panel is 100pt by 60pt with 6pt borders and 10pt padding, at 20pt.
/// </summary>
[TestFixture]
public sealed class AbsolutePositionTests
{
    private const string Sheet = "<style>body{margin:0}.p{position:relative;width:100pt;height:60pt;padding:10pt;border:6pt solid #333}"
        + ".a{position:absolute;background:#abc}</style>";
    // Strict mode refuses vertical auto margins on every block.
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 240, PageHeight = 300, Margin = 20, Strict = false };

    private static List<LayoutPage> Layout(string body) => TableLayoutTests.Layout(Sheet + body, Page);

    // The painted box of the one absolutely positioned element on a page.
    private static PaintedBox Box(LayoutPage page)
    {
        var region = page.Effects.Single(effect => effect.Absolute is not null);
        return page.PaintBoxes[region.BoxEnd - 1];
    }

    private static void Refused(string body, string message, string code = "FPDF1202") =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Layout(body))!, Has.Property("Code").EqualTo(code).And.Message.Contains(message));

    // The padding box of the panel starts at (26, 26) and is 120pt by 80pt.
    [TestCase("top:5pt;left:7pt;width:20pt;height:10pt", 33, 31, 20, 10)]
    [TestCase("bottom:5pt;right:7pt;width:20pt;height:10pt", 119, 91, 20, 10)]
    [TestCase("top:0;bottom:10pt;left:0;right:20pt", 26, 26, 100, 70, TestName = "opposite offsets stretch the box")]
    [TestCase("top:50%;left:25%;width:50%;height:25%", 56, 66, 60, 20, TestName = "percentages refer to the padding box")]
    [TestCase("top:0;bottom:0;left:0;right:0;width:20pt;height:10pt;margin:auto", 76, 61, 20, 10, TestName = "auto margins centre it")]
    [TestCase("top:0;bottom:0;left:0;height:10pt;width:20pt;margin-top:auto", 26, 96, 20, 10, TestName = "one auto margin takes the free height")]
    [TestCase("top:0;left:0;right:0;width:150pt;margin:0 auto;height:10pt", 26, 26, 150, 10, TestName = "a box without room keeps its left edge")]
    [TestCase("top:-10pt;left:-15pt;width:20pt;height:10pt", 11, 16, 20, 10)]
    [TestCase("top:5pt;width:20pt;height:10pt", 36, 31, 20, 10, TestName = "without left and right it starts where the content does")]
    [TestCase("top:5pt;left:0;width:20pt;height:10pt;padding:2pt;border:1.5pt solid", 26, 31, 27, 17)]
    [TestCase("top:5pt;left:0;width:20pt;height:10pt;padding:2pt;border:1.5pt solid;box-sizing:border-box", 26, 31, 20, 10)]
    [TestCase("top:5pt;left:0;width:20pt;max-width:15pt;height:10pt;min-height:12pt", 26, 31, 15, 12)]
    public void ABoxIsPlacedInThePaddingBoxOfItsContainingBlock(string style, double x, double top, double width, double height)
    {
        var box = Box(Layout($"<div class=p><div class=a style='{style}'></div></div>").Single());
        Assert.That(new[] { box.X, box.Top, box.Width, box.Height }, Is.EqualTo(new[] { x, top, width, height }).Within(0.001));
    }

    [Test]
    public void AnAutomaticWidthShrinksToTheContent()
    {
        var page = Layout("<div class=p><div class=a style='top:0;right:0'>A</div></div>").Single();
        var (box, run) = (Box(page), page.Runs.Single());
        Assert.That(box.Width, Is.EqualTo(run.Width).Within(0.02));
        Assert.That(box.X + box.Width, Is.EqualTo(146).Within(0.001));
    }

    [Test]
    public void TheFlowIsAsIfTheBoxWereAbsent()
    {
        var with = Layout("<p>A</p><div class=p>A<div class=a style='top:0;left:50pt'>C</div> B</div><p>D</p>").Single();
        var without = Layout("<p>A</p><div class=p>A B</div><p>D</p>").Single();
        Assert.That(with.Runs.Where(run => run.Text != "C").Select(run => (run.Text, run.X, run.Baseline)),
            Is.EqualTo(without.Runs.Select(run => (run.Text, run.X, run.Baseline))));
    }

    [TestCase("<table class=a style='bottom:0;right:0;width:40pt;height:20pt'><tr><td></table>", 179.5, 259.5)]
    [TestCase("<ul class=a style='bottom:0;right:0;width:40pt;height:20pt;padding:0;margin:0'></ul>", 179.5, 259.5)]
    [TestCase("<div style='margin:0 30pt'><table class=a style='top:0;width:180pt;height:20pt;margin:0 -20pt'><tr><td></table></div>", 30, 20)]
    [TestCase("<div style='width:50pt;transform:rotate(0)'><p>A</p></div><div class=a style='bottom:0;right:0;width:40pt;height:20pt'></div>", 179.5, 259.5)]
    public void WithoutAPositionedAncestorThePageAreaPlacesIt(string body, double x, double top)
    {
        var box = Box(Layout(body).Single());
        Assert.That((box.X, box.Top), Is.EqualTo((x, top)));
    }

    [Test]
    public void AnAbsoluteBoxIsOnTheFirstPageAndAFixedOneOnEvery()
    {
        const string flow = "<p style='height:200pt'>A</p><p style='height:200pt'>B</p>";
        var absolute = Layout("<p style='height:200pt'>A</p><p style='height:200pt'>B</p><div class=a style='bottom:0;left:0;width:9pt;height:9pt'></div>");
        Assert.That(absolute.Select(page => page.PaintBoxes.Count), Is.EqualTo(new[] { 1, 0 }));
        var pinned = Layout("<div class=a style='position:fixed;bottom:0;left:0;width:9pt;height:9pt'></div>" + flow);
        Assert.That(pinned.Select(page => Box(page).Top), Is.EqualTo(new[] { 270.5, 270.5 }));
    }

    [Test]
    public void BoxesArePaintedByZIndexAndThenInDocumentOrder()
    {
        var page = Layout("<div class=p>" + string.Concat(new[] { "2", "0", "auto", "1" }.Select((z, i) =>
            $"<div class=a style='top:0;left:0;width:{i + 1}pt;height:9pt;z-index:{z}'></div>")) + "</div>").Single();
        Assert.That(page.Effects.OrderBy(effect => effect.Order).Select(effect => page.PaintBoxes[effect.BoxStart].Width),
            Is.EqualTo(new[] { 2d, 3d, 4d, 1d }));
    }

    [Test]
    public void AClippingContainingBlockClipsItAndAClippingBoxBetweenDoesNot()
    {
        const string box = "<div class=a style='top:0;left:0;width:9pt;height:9pt'></div>";
        Assert.That(Box(Layout($"<div class=p style='overflow:hidden'>{box}</div>").Single()).Clip, Is.GreaterThan(0));
        Assert.That(Box(Layout($"<div class=p><div style='overflow:hidden;height:20pt'>A{box}</div></div>").Single()).Clip, Is.Zero);
    }

    [Test]
    public void ItsOwnOpacityAndTransformApplyToTheWholeBox()
    {
        var region = Layout("<div class=p><div class=a style='top:50%;left:50%;width:20pt;height:10pt;opacity:.5;transform:translate(-50%,-50%)'>A</div></div>")
            .Single().Effects.Single();
        Assert.That(region.Alpha, Is.EqualTo(128));
        Assert.That((region.Transform!.Value.E, region.Transform.Value.F), Is.EqualTo((-10d, 5d)));
    }

    // The reader never sees the position of these boxes: printing them in the flow would be silently wrong.
    [TestCase("<ul><li style='position:{0}'>A</li></ul>")]
    [TestCase("<table><tr><td style='position:{0}'>A</td></tr></table>")]
    public void AListItemOrCellOutOfTheFlowIsRefused(string body)
        => Assert.Multiple(() =>
        {
            foreach (var position in new[] { "absolute", "fixed" })
                Assert.That(Assert.Throws<FactsPdfException>(() => Layout(body.Replace("{0}", position, StringComparison.Ordinal)))!.Code, Is.EqualTo("FPDF1202"), position);
        });

    [Test]
    public void HiddenContentIsNeverPlaced([Values] bool strict, [Values(
        "<div style='display:none'>{0}</div>",
        "<div style='display:none;position:relative;height:50pt'>A{0}</div>",
        "<div class=p><div style='display:none'>{0}</div></div>",
        "<div class=p><span style='display:none'>{0}</span></div>",
        "<div hidden><table class=a style='top:0'><tr><td>HID</table></div>",
        "<table><tr style='display:none'><td><div class=a style='top:0;position:fixed'>HID</div></table>",
        "<details><summary>S</summary>{0}</details>",
        "<details>{0}<summary>S</summary></details>",
        "<details>{0}</details>",
        "<details><summary>S</summary><details open><summary>T</summary>{0}</details></details>")] string body)
    {
        var pages = TableLayoutTests.Layout("<!doctype html>" + Sheet
            + string.Format(System.Globalization.CultureInfo.InvariantCulture, body, "<div class=a style='top:0'>HID</div>") + "<p>B</p>", Page with { Strict = strict });
        Assert.That(string.Concat(pages.SelectMany(page => page.Runs).Select(run => run.Text)), Does.Contain("B").And.Not.Contain("HID"));
        Assert.That(pages.SelectMany(page => page.Effects), Is.Empty);
    }

    [TestCase("<details open><summary>S</summary>{0}</details>")]
    [TestCase("<details><summary>S{0}</summary>B</details>")]
    public void WhatDetailsShowIsPlaced(string body) =>
        Assert.That(Layout(string.Format(System.Globalization.CultureInfo.InvariantCulture, body, "<div class=a style='top:0'>HID</div>"))
            .Single().Runs.Select(run => run.Text), Does.Contain("HID"));

    // Its empty border boxes paint nothing, but every page keeps them.
    [Test]
    public void ARepeatedBoxCountsAgainstTheDisplayCommandLimitOnEveryPage()
    {
        var body = "<div class=a style='position:fixed;top:0'>" + string.Concat(Enumerable.Repeat("<div style='border-top:1pt solid transparent'></div>", 50)) + "</div>"
            + string.Concat(Enumerable.Repeat("<p style='break-after:page'>A</p>", 20));
        Assert.DoesNotThrow(() => Layout(body));
        Assert.That(Assert.Throws<FactsPdfException>(() => TableLayoutTests.Layout(Sheet + body, Page with { MaxDisplayCommands = 400 }))!.Code, Is.EqualTo("FPDF1401"));
    }

    // Chrome paints the later positioned box above the absolute one, which this page order cannot show.
    [TestCase("position:relative", 120, true)]
    [TestCase("opacity:.5", 120, true)]
    [TestCase("transform:rotate(0)", 120, true)]
    [TestCase("position:static", 120, false)]
    [TestCase("position:relative", 75, false)]
    public void ALaterLayerMustNotCoverIt(string later, double height, bool refused)
    {
        var body = $"<div class=p><div class=a style='top:0;left:0;width:90pt;height:{height}pt'></div></div><div style='{later};height:50pt;background:#eee'>B</div>";
        if (refused) Refused(body, "covers", "FPDF1201");
        else Assert.DoesNotThrow(() => Layout(body));
    }

    // Chrome places such a box in the grid area its lines name, not in the padding box of the grid.
    [TestCase("grid-column:2")]
    [TestCase("grid-row:1 / 2")]
    [TestCase("grid-area:1 / 1 / 2 / 2")]
    public void APositionedBoxPlacedInAGridAreaIsRefused(string placement)
    {
        const string grid = "<div style='display:grid;grid-template-columns:30pt 60pt;position:relative'><div>A{0}</div></div>";
        var item = $"<div class=a style='top:0;left:0;{placement}'>B</div>";
        Refused(grid.Replace("{0}", item, StringComparison.Ordinal), "grid area");
        Refused(grid.Replace("<div>A{0}</div>", "<div>A</div>" + item, StringComparison.Ordinal), "grid area");
        // In a box that is not a grid, and with a panel between it and the grid, the lines mean nothing.
        Assert.DoesNotThrow(() => Layout($"<div class=p>{item}</div>"));
        Assert.DoesNotThrow(() => Layout(grid.Replace("<div>A{0}</div>", $"<div class=p>A{item}</div>", StringComparison.Ordinal)));
    }

    private const string Badge = "<div class=a style='top:5pt;left:7pt;width:20pt;height:10pt'></div>";

    [TestCase("<div style='display:flex'><div class=p style='flex:none'>A" + Badge + "</div></div>", 33, 31)]
    [TestCase("<div style='display:flex'><div style='flex:none;width:30pt'>A</div><div class=p style='flex:none'>A" + Badge + "</div></div>", 63, 31)]
    [TestCase("<div style='display:grid;grid-template-columns:30pt 132pt'><div>A</div><div class=p>A" + Badge + "</div></div>", 63, 31)]
    [TestCase("<div style='display:flex'><div style='padding:8pt'><div class=p>A" + Badge + "</div></div></div>", 41, 39, TestName = "the panel lies in an item")]
    [TestCase("<div style='display:flex'><div style='display:flex;padding:3pt'><div class=p style='flex:none'>A" + Badge + "</div></div></div>", 36, 34, TestName = "a row in a row")]
    [TestCase("<div style='overflow:hidden'><div class=p style='float:left'>A" + Badge + "</div></div>", 33, 31, TestName = "a float")]
    public void ABoxInAnItemOrAFloatIsPlacedWhereThePanelLands(string body, double x, double top)
    {
        var box = Box(Layout(body).Single());
        Assert.That((box.X, box.Top, box.Width, box.Height), Is.EqualTo((x, top, 20d, 10d)).Within(0.01));
    }

    [Test]
    public void ABoxDoesNotChangeTheRowItIsIn()
    {
        static string Row(string badge) => $"<div style='display:flex;align-items:last baseline'><div style='position:relative'>A{badge}</div><div>B<br>C</div></div><p>D</p>";
        var plain = Layout(Row("")).Single();
        var badged = Layout(Row("<div class=a style='top:0;left:40pt;font-size:40pt'>X</div>")).Single();
        Assert.That(badged.Runs.Where(run => run.Text != "X").Select(run => (run.Text, run.X, run.Baseline)),
            Is.EqualTo(plain.Runs.Select(run => (run.Text, run.X, run.Baseline))));
    }

    [Test]
    public void ABoxInABoxIsPlacedInItAndPaintedAboveIt()
    {
        var page = Layout("<div class=p><div class=a style='top:10pt;left:10pt;width:60pt;height:40pt'><div class=a style='right:0;bottom:0;width:5pt;height:5pt'></div></div></div>").Single();
        var regions = page.Effects.Where(effect => effect.Absolute is not null).OrderBy(effect => effect.Order).ToArray();
        Assert.That(regions.Select(region => page.PaintBoxes[region.BoxEnd - 1]).Select(box => (box.X, box.Top)), Is.EqualTo(new[] { (36d, 36d), (91d, 71d) }).Within(0.01));
    }

    [Test]
    public void TheClipsAroundABoxInAnItemMoveWithTheItem()
    {
        const string box = "<div class=a style='top:0;left:0;width:300pt;height:9pt'></div>";
        var page = Layout($"<div style='display:flex'><div style='flex:none;width:30pt'>A</div><div class=p style='flex:none;overflow:hidden'>{box}</div></div>").Single();
        var clip = page.Clips[Box(page).Clip - 1];
        Assert.That((clip.X, clip.Top, clip.Width, clip.Height), Is.EqualTo((56d, 26d, 120d, 80d)).Within(0.01));
        // That clip is not around a box whose containing block is the page area: it reaches past the right edge.
        Assert.That(Layout($"<div style='display:flex'><div style='overflow:hidden'><div style='position:relative'>A</div>{box}</div></div>").Single().LayoutRight, Is.EqualTo(320).Within(0.01));
    }

    [Test]
    public void ARowThatMovesToTheNextPageTakesItsBoxesAlongOnce()
    {
        var pages = Layout($"<div style='height:200pt'>A</div><div style='break-inside:avoid'><p>B</p><div style='display:flex'><div class=p>C{Badge}</div></div></div>");
        Assert.That(pages.Select(page => page.Effects.Count(effect => effect.Absolute is not null)), Is.EqualTo(new[] { 0, 1 }));
    }

    // Chrome paints the later card above the box of an earlier one unless a z-index lifts the box.
    [TestCase("left:50pt", true)]
    [TestCase("left:50pt;z-index:1", false)]
    [TestCase("left:0", false)]
    public void ALaterItemInALayerOfItsOwnMustNotCoverIt(string style, bool refused)
    {
        const string card = "position:relative;flex:none;width:60pt;background:#eee";
        var body = $"<div style='display:flex'><div style='{card}'>A<div class=a style='top:0;width:40pt;height:9pt;{style}'></div></div><div style='{card}'>B</div></div>";
        if (refused) Refused(body, "covers", "FPDF1201");
        else Assert.DoesNotThrow(() => Layout(body));
    }

    [TestCase("<p>B</p><div class=a>A</div>", "without top or bottom")]
    [TestCase("<div class=p><div class=a style='left:0'>A</div></div>", "without top or bottom")]
    [TestCase("<div class=a style='top:0;z-index:-1'>A</div>", "negative z-index")]
    [TestCase("<p>A <span class=a style='top:0'>B</span></p>", "not on span")]
    [TestCase("<div class=p>A <span class=a style='top:0'>B</span></div>", "not on span")]
    [TestCase("<table><tr><td><div class=a style='top:0'>B</div></table>", "position:absolute")]
    [TestCase("<p>A <span style='position:relative'>B</span></p><span style='position:relative'><div class=a style='top:0'>B</div></span>", "", "FPDF1201")]
    [TestCase("<div style='columns:2'><div class=p><div class=a style='top:0'>B</div></div></div>", "columns")]
    [TestCase("<div class=p><div class=a style='top:0;opacity:.5'><div class=a style='top:0'>B</div></div></div>", "translucent")]
    [TestCase("<div style='height:220pt'></div><div style='display:flex'><div style='position:relative'>A<br>B<br>C<br>D<br>E<br>F<div class=a style='top:0;left:0'>B</div></div></div>", "pages")]
    [TestCase("<div class=p><div class=a style='top:0;left:0'><div class=a style='top:0;left:0'>B</div><div style='position:relative'>C</div></div></div>", "inside another one", "FPDF1201")]
    [TestCase("<div class=p><div style='opacity:.5'><div class=a style='top:0'>B</div></div></div>", "translucent")]
    [TestCase("<div class=a style='top:255pt;left:0;width:20pt;height:9pt'></div>", "bottom edge", "FPDF1302")]
    [TestCase("<div style='position:relative'><div class=a style='top:0;left:0'>B</div></div><p>A</p>", "empty containing block")]
    [TestCase("<div style='position:relative'><p style='height:200pt'>A</p><p style='height:200pt'>B</p><div class=a style='top:0;left:0'>B</div></div>", "spans pages")]
    public void WhatCannotBePlacedLikeChromeFails(string body, string message, string code = "FPDF1202") => Refused(body, message, code);

    // Read from Chrome: with no top and no bottom the first box of its containing block starts at the top of the content box.
    [TestCase("width:20pt;height:10pt", 36, 36)]
    [TestCase("width:20pt;height:10pt;margin-top:4pt", 36, 40)]
    public void ABoxWithoutTopAndBottomThatIsFirstInItsContainingBlockStartsWhereItsContentDoes(string style, double x, double top)
    {
        var box = Box(Layout($"<div class=p><div class=a style='{style}'></div>text</div>").Single());
        Assert.That(new[] { box.X, box.Top }, Is.EqualTo(new[] { x, top }).Within(0.001));
    }

    // ::before and ::after with position:absolute are block boxes placed like any other (compared with Chrome).
    [TestCase("before", "content:'';top:5pt;left:7pt;width:20pt;height:10pt", 33, 31, 20, 10)]
    [TestCase("after", "content:'';bottom:5pt;right:7pt;width:20pt;height:10pt", 119, 91, 20, 10)]
    [TestCase("before", "content:'';top:0;left:15pt;right:0;height:10pt", 41, 26, 105, 10, TestName = "a generated box stretched by left and right")]
    public void AGeneratedBoxIsPlacedInThePaddingBoxOfItsElement(string pseudo, string style, double x, double top, double width, double height)
    {
        var box = Box(Layout($"<style>.p::{pseudo}{{position:absolute;background:#abc;{style}}}</style><div class=p>text</div>").Single());
        Assert.That(new[] { box.X, box.Top, box.Width, box.Height }, Is.EqualTo(new[] { x, top, width, height }).Within(0.001));
    }

    [Test]
    public void AGeneratedBoxTakesItsTextAndLeavesTheFlowAsItWas()
    {
        var with = Layout("<style>.p::after{content:'note';position:absolute;right:0;bottom:0}</style><div class=p>text</div><p>after</p>").Single();
        var without = Layout("<div class=p>text</div><p>after</p>").Single();
        Assert.That(with.Runs.Select(run => run.Text), Is.EquivalentTo(new[] { "text", "after", "note" }));
        Assert.That(with.Runs.Single(run => run.Text == "after").Baseline, Is.EqualTo(without.Runs.Single(run => run.Text == "after").Baseline));
    }

    [TestCase("<style>.p::before{content:'';position:relative;top:2pt;display:block}</style><div class=p>x</div>", "FPDF1201")]
    [TestCase("<style>.p::before{content:'';display:block;opacity:.5;height:5pt}</style><div class=p>x</div>", "FPDF1201")]
    [TestCase("<style>span::before{content:'';position:absolute;top:0}</style><div class=p><span>x</span></div>", "FPDF1201")]
    [TestCase("<style>.p::after{content:'';position:absolute;top:0;display:inline}</style><div class=p>x</div>", "FPDF1202")]
    public void AGeneratedBoxThatIsNotLaidOutFails(string body, string code) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Layout(body))!.Code, Is.EqualTo(code));

    // A box past the right edge of the page area is layout overflow like any block's, which shrinks the page as
    // Chrome does (compared with Chrome on a template whose boxes are wider than the page).
    [TestCase("<div class=a style='top:0;left:190pt;width:20pt;height:9pt'></div>", 230)]
    [TestCase("<div style='display:flex'><div class=p><div class=a style='top:0;left:190pt;width:20pt;height:9pt'></div></div></div>", 236)]
    public void ABoxPastTheRightEdgeOfThePageAreaWidensTheLayout(string body, double right) =>
        Assert.That(Layout(body).Single().LayoutRight, Is.EqualTo(right).Within(0.01));

    [Test]
    public void AnInlineElementIsPlacedAsABlock()
    {
        var page = Layout("<div class=p><span class=a style='bottom:0;right:0;width:20pt;height:10pt'>x</span>text</div>").Single();
        var box = Box(page);
        Assert.That(new[] { box.X, box.Top, box.Width, box.Height }, Is.EqualTo(new[] { 126d, 96, 20, 10 }).Within(0.001));
    }
}
