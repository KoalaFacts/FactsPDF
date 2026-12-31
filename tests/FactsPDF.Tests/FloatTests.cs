using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// float and clear. A run of floated sibling boxes is placed by the float rules of CSS 2 section 9.5.1
/// where nothing flows beside it: the box after the run clears it, or the run ends a box that
/// contains its floats. The blank display:table box of a clearfix has no height and keeps the margins
/// on its two sides apart. Every layout here was compared with Chrome; text beside a float is refused.
/// </summary>
[TestFixture]
public sealed class FloatTests
{
    private const string Css = "<style>html,body{margin:0;padding:0}body{font-size:10pt;line-height:20pt}" +
        "p,div{margin:0;padding:0}.cf:before,.cf:after{display:table;content:\" \"}.cf:after{clear:both}" +
        ".l{float:left}.r{float:right}</style>";

    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 400, Margin = 20, Tagged = false };

    private static List<PlacedText> Runs(string body)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + body, Page, default), Page, default)
            .SelectMany(page => page.Runs).ToList();

    private static PlacedText Run(List<PlacedText> runs, string text) => runs.First(run => run.Text == text);

    private static double Below(List<PlacedText> runs, string upper, string lower)
        => Run(runs, upper).Baseline - Run(runs, lower).Baseline;

    private static string Places(string body) => string.Join('|', Runs(body)
        .Select(run => FormattableString.Invariant($"{run.Text}@{run.X:F2},{run.Baseline:F2}")));

    private const string Pair = "<div class='l' style='width:50%'>A</div><div class='l' style='width:50%'>B<br>B2</div>";

    // Compared with Chrome on 15 pages: a box that shows nothing of its own and ends with floats it does not
    // contain looks as if it contained them, as long as nothing follows before the containing box ends.
    [TestCase("<div style='overflow:hidden'><div>{0}</div></div><p>C</p>")]
    [TestCase("<div style='overflow:hidden'><div><div>{0}</div></div></div><p>C</p>")]
    [TestCase("<div style='overflow:hidden'><p>T</p><div>{0}</div></div><p>C</p>")]
    [TestCase("<div class='l' style='width:200pt'><div>{0}</div></div><p style='clear:both;padding-top:1px'>C</p>")]
    [TestCase("<div style='display:flex'><div style='flex:1'><div>{0}</div></div><div style='flex:1'>I</div></div><p>C</p>")]
    [TestCase("<table style='width:100%'><tr><td><div>{0}</div></td><td>D</td></tr></table><p>C</p>")]
    [TestCase("<div>{0}</div>")]
    public void FloatsThatReachBelowABoxWithNothingAfterItStandAsIfContained(string template)
        => Assert.That(Places(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, Pair)),
            Is.EqualTo(Places(string.Format(System.Globalization.CultureInfo.InvariantCulture, template.Replace("<div>{0}</div>", "<div style='overflow:hidden'>{0}</div>", StringComparison.Ordinal), Pair))));

    [TestCase("<div style='overflow:hidden'><div>{0}</div><p>beside</p></div>")]
    [TestCase("<div style='overflow:hidden'><div><div>{0}</div></div><p>beside</p></div>")]
    [TestCase("<div style='overflow:hidden'><div style='background:#eee'>{0}</div><p>beside</p></div>")]
    [TestCase("<div style='overflow:hidden'><div style='height:5px'>{0}</div></div>")]
    [TestCase("<div style='overflow:hidden'><div style='max-height:5px'>{0}</div></div>")]
    [TestCase("<table><tr><td><div>{0}</div><div>follows</div></td></tr></table>")]
    [TestCase("<div>{0}</div><p>beside</p>")]
    // The margin collapses through the box, and Chrome places the floats below it (WPT margin-collapse-143).
    [TestCase("<div style='overflow:hidden'><div style='margin-bottom:10pt'>{0}</div></div>")]
    [TestCase("<div style='overflow:hidden'><p>T</p><div style='margin-bottom:10pt'><div style='margin-bottom:10pt'>{0}</div></div></div>")]
    [TestCase("<div style='overflow:hidden'><div style='margin-top:10pt'><div>{0}</div></div></div>")]
    public void FloatsThatReachBelowABoxWithAHeightOrContentAfterItAreRefused(string template)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Runs(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, Pair)))!.Code,
            Is.EqualTo("FPDF1201"));

    // Compared with Chrome on 15 pages: a box that shows where it ends (paint, padding, a border, a minimum height or
    // a margin) ends as if its last floats were not there, 20pt below its line here. The floats start below that
    // line and are 40pt tall, and the box around them all ends below both.
    [TestCase("padding-bottom:60pt", 80)]
    [TestCase("padding-bottom:10pt", 60)]
    [TestCase("background:#eee", 60)]
    [TestCase("border-bottom:1pt solid", 60)]
    [TestCase("min-height:100pt", 100)]
    [TestCase("min-height:30pt", 60)]
    [TestCase("margin-bottom:10pt", 60)]
    [TestCase("margin-bottom:70pt", 90)]
    public void FloatsThatReachBelowABoxThatShowsWhereItEndsTakeNoRoomInIt(string holder, double next)
    {
        var runs = Runs("<div style='overflow:hidden'><div style='" + holder + "'><p>in</p><div>" + Pair + "</div></div></div><p>C</p>");
        Assert.That(Below(runs, "in", "A"), Is.EqualTo(20).Within(1e-9));
        Assert.That(Below(runs, "in", "B2"), Is.EqualTo(40).Within(1e-9));
        Assert.That(Below(runs, "in", "C"), Is.EqualTo(next).Within(1e-9));
    }

    // float is not inherited, so inherit takes the parent's own float, which is mostly none.
    [TestCase("<p>A <span style='float:inherit'>B</span></p>")]
    [TestCase("<ul><li style='float:inherit'>A</li></ul>")]
    [TestCase("<table><tr><td style='float:inherit'>A</td></tr></table>")]
    public void InheritingNoFloatChangesNothing(string body)
        => Assert.That(Places(body), Is.EqualTo(Places(body.Replace(" style='float:inherit'", "", StringComparison.Ordinal))));

    [Test]
    public void InheritingAFloatWhereNoneIsLaidOutIsRefused()
        => Assert.That(Assert.Throws<FactsPdfException>(() => Runs("<p class='l'>A <span style='float:inherit'>B</span></p>"))!.Code, Is.EqualTo("FPDF1201"));

    // Compared with Chrome on 8 pages: a table as wide as its container fits beside no float.
    [TestCase("<div style='display:table;width:100%'>T</div>", "<div style='display:table;width:100%;clear:both'>T</div>")]
    [TestCase("<table style='width:100%'><tr><td>T</td></tr></table>", "<table style='width:100%;clear:both'><tr><td>T</td></tr></table>")]
    public void ATableAsWideAsItsContainerStandsBelowTheFloats(string table, string cleared)
    {
        const string floats = "<div style='overflow:hidden'><div class='l' style='width:20%'>A<br>A2</div><div class='r' style='width:30%'>B</div>";
        Assert.That(Places(floats + table + "</div><p>C</p>"), Is.EqualTo(Places(floats + cleared + "</div><p>C</p>")));
        Assert.That(Below(Runs(floats + table + "</div>"), "A", "T"), Is.GreaterThanOrEqualTo(40));
    }

    [TestCase("<div style='display:table;width:50%'>T</div>")]
    [TestCase("<div style='display:table'>T</div>")]
    [TestCase("<div style='display:table;width:100%;margin-top:10px'>T</div>")]
    public void ANarrowerTableBesideFloatsIsRefused(string table)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Runs("<div style='overflow:hidden'><div class='l' style='width:20%'>A</div>" + table + "</div>"))!.Code,
            Is.EqualTo("FPDF1201"));

    // Compared with Chrome on 16 pages: boxes that hold only floats have no height, so their floats follow
    // one another as in one box.
    [TestCase("<div style='overflow:hidden'>{0}</div><p>C</p>")]
    [TestCase("<div class='l' style='width:150pt'>{0}</div><p style='clear:both;padding-top:1px'>C</p>")]
    public void BoxesOfFloatsAloneShareOneRunOfFloats(string template)
    {
        const string a = "<div class='l' style='width:40%'>A<br>A2</div><div class='l' style='width:60%'>B</div>";
        const string b = "<div class='l' style='width:40%'>E</div><div class='l' style='width:60%'>F</div>";
        string Page(string content) => string.Format(System.Globalization.CultureInfo.InvariantCulture, template, content);
        Assert.That(Places(Page("<div>" + a + "</div><div style='width:100%'>" + b + "</div>")), Is.EqualTo(Places(Page("<div style='overflow:hidden'>" + a + b + "</div>"))));
        // E does not fit beside B and stands below it, beside A, which is the taller one; F stands below both.
        var runs = Runs(Page("<div>" + a + "</div><div>" + b + "</div>"));
        Assert.That(Below(runs, "A", "E"), Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(runs, "E").X, Is.EqualTo(Run(runs, "B").X).Within(1e-9));
        Assert.That(Below(runs, "A", "F"), Is.EqualTo(40).Within(1e-9));
    }

    [Test]
    public void SizedFromItsContentTheRunIsAsWideAsItsWidestBox()
    {
        const string boxes = "<div><div class='l'>AAAA</div><div class='l'>BB</div></div><div><div class='l'>E</div><div class='l'>F</div></div>";
        var runs = Runs("<div class='l'>" + boxes + "</div><div class='l'>Z</div><p style='clear:both;padding-top:1px'>C</p>");
        // The outer float is as wide as AAAA and BB side by side, so E starts a second row and Z stands right of BB.
        Assert.That(Run(runs, "E").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Below(runs, "AAAA", "E"), Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(runs, "Z").X, Is.EqualTo(Run(runs, "BB").X + Run(runs, "BB").Width).Within(1e-6));
    }

    [TestCase("<div style='overflow:hidden'><div>{0}</div><div style='margin-left:20px'>{0}</div></div>")]
    [TestCase("<div style='overflow:hidden'><div>{0}</div><div style='width:50%'>{0}</div></div>")]
    [TestCase("<div style='overflow:hidden'><div>{0}</div><div>{0}</div><p>after</p></div>")]
    [TestCase("<div style='overflow:hidden'><div>{0}</div><div>text{0}</div></div>")]
    public void BoxesOfFloatsThatDifferOrHaveContentAfterThemAreRefused(string template)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Runs(string.Format(System.Globalization.CultureInfo.InvariantCulture, template, Pair)))!.Code,
            Is.EqualTo("FPDF1201"));

    // Chrome moves such a float below the earlier ones; the row of floats does not, and it was drawn beside them.
    [TestCase("<div class='l' style='width:40%'>A</div><div class='l' style='clear:left'>B</div>")]
    [TestCase("<div class='l' style='width:40%'>A</div><div class='r' style='clear:both'>B</div>")]
    [TestCase("<div><div class='l' style='width:40%'>A</div></div><div><div class='l' style='clear:left'>B</div></div>")]
    public void ClearOnAFloatAfterOtherFloatsIsRefused(string floats)
        => Assert.That(Assert.Throws<FactsPdfException>(() => Runs("<div style='overflow:hidden'>" + floats + "</div>"))!.Code, Is.EqualTo("FPDF1201"));

    [Test]
    public void ClearOnAFloatWithNoFloatOfThatSideBeforeItChangesNothing()
        => Assert.That(Places("<div style='overflow:hidden'><div class='l' style='width:40%;clear:left'>A</div><div class='l' style='clear:right'>B</div></div>"),
            Is.EqualTo(Places("<div style='overflow:hidden'><div class='l' style='width:40%'>A</div><div class='l'>B</div></div>")));

    [Test]
    public void FloatsStandSideBySideAndWhatClearsThemStandsBelow()
    {
        var runs = Runs("<div class='cf'><div class='l' style='width:50%'>A</div><div class='l' style='width:50%'>B<br>B2</div></div><p>C</p>");
        Assert.That(Run(runs, "A").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(runs, "B").X, Is.EqualTo(150).Within(1e-9));
        Assert.That(Below(runs, "A", "B"), Is.Zero.Within(1e-9));
        // The row is as tall as its tallest float.
        Assert.That(Below(runs, "A", "C"), Is.EqualTo(40).Within(1e-9));
    }

    [Test]
    public void AFloatThatDoesNotFitBesideTheOthersMovesDown()
    {
        var runs = Runs("<div class='cf'><div class='l' style='width:60%'>A</div><div class='l' style='width:60%'>B</div>" +
            "<div class='l' style='width:30%'>C</div></div>");
        Assert.That(Run(runs, "B").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Below(runs, "A", "B"), Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(runs, "C").X, Is.EqualTo(20 + 156).Within(1e-9));
        Assert.That(Below(runs, "B", "C"), Is.Zero.Within(1e-9));
    }

    [Test]
    public void AFloatMovesDownOnlyAsFarAsItMustBesideATallerOne()
    {
        var runs = Runs("<div class='cf'><div class='l' style='width:30%;height:60pt'>A</div><div class='l' style='width:50%'>B</div>" +
            "<div class='l' style='width:40%'>C</div><div class='l' style='width:80%'>D</div></div>");
        Assert.That(Run(runs, "C").X, Is.EqualTo(20 + 78).Within(1e-9));
        Assert.That(Below(runs, "B", "C"), Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(runs, "D").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Below(runs, "A", "D"), Is.EqualTo(60).Within(1e-9));
    }

    [Test]
    public void RightFloatsStackFromTheRightEdge()
    {
        var runs = Runs("<div class='cf'><div class='l'>A</div><div class='r' style='width:40pt'>B</div><div class='r' style='width:40pt'>C</div></div>");
        Assert.That(Run(runs, "A").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(runs, "B").X, Is.EqualTo(240).Within(1e-9));
        Assert.That(Run(runs, "C").X, Is.EqualTo(200).Within(1e-9));
        Assert.That(Below(runs, "B", "C"), Is.Zero.Within(1e-9));
    }

    [TestCase(12, "8.33333333%")]
    [TestCase(6, "16.66666667%")]
    [TestCase(3, "33.33333333%")]
    public void TheColumnsOfAGridFrameworkFitOneRow(int count, string width)
    {
        var columns = string.Concat(Enumerable.Range(0, count).Select(i => $"<div class='l' style='width:{width}'>c{i}</div>"));
        var runs = Runs($"<div class='cf'>{columns}</div>");
        Assert.That(Below(runs, "c0", $"c{count - 1}"), Is.Zero.Within(1e-9));
        Assert.That(Run(runs, $"c{count - 1}").X, Is.EqualTo(20 + 260d * (count - 1) / count).Within(1e-4));
    }

    [Test]
    public void AFloatWithoutAWidthShrinksToItsContent()
    {
        var runs = Runs("<div class='cf'><div class='l'>AAAA</div><div class='l'>B</div></div>");
        Assert.That(Run(runs, "B").X, Is.EqualTo(20 + Run(runs, "AAAA").Width).Within(1e-9));
        Assert.That(Below(runs, "AAAA", "B"), Is.Zero.Within(1e-9));
    }

    [Test]
    public void TheBlankTableOfAClearfixKeepsMarginsApart()
    {
        const string paragraphs = "<p style='margin:20pt 0'>A</p></div><div{0}><p style='margin:20pt 0'>B</p></div>";
        var plain = Runs("<div>" + paragraphs.Replace("{0}", ""));
        var clearfix = Runs("<div class='cf'>" + paragraphs.Replace("{0}", " class='cf'"));
        Assert.That(Below(plain, "A", "B"), Is.EqualTo(20 + 20).Within(1e-9));
        Assert.That(Below(clearfix, "A", "B"), Is.EqualTo(20 + 40).Within(1e-9));
        // The first margin no longer collapses out through the top of the box either.
        Assert.That(Run(plain, "A").Baseline - Run(clearfix, "A").Baseline, Is.Zero.Within(1e-9));
        var nested = Runs("<div style='margin-top:30pt'><p style='margin:20pt 0'>A</p></div>");
        var nestedClearfix = Runs("<div class='cf' style='margin-top:30pt'><p style='margin:20pt 0'>A</p></div>");
        Assert.That(Run(nested, "A").Baseline - Run(nestedClearfix, "A").Baseline, Is.EqualTo(20).Within(1e-9));
    }

    [TestCase("<div style='overflow:hidden'><div class='l'>A</div></div><p>B</p>", Description = "a box that hides its overflow")]
    [TestCase("<div class='cf'><div class='l' style='width:100%'><div class='l'>A</div></div></div><p>B</p>", Description = "a float")]
    [TestCase("<div style='display:flex'><div style='width:100%'><div class='l'>A</div></div></div><p>B</p>", Description = "a flex item")]
    [TestCase("<div><div class='l'>A</div><div style='clear:both'></div></div><p>B</p>", Description = "an empty clearing box")]
    [TestCase("<div><div class='l'>A</div><div style='clear:left;padding-top:0.01pt'><p>B</p></div></div>", Description = "a clearing box with padding")]
    [TestCase("<div><div class='l'>A</div><div class='cf'></div><p>B</p></div>", Description = "an empty box with a clearfix")]
    [TestCase("<div><div class='l'>A</div><div class='cf'></div><div class='l'>B</div><div class='cf'></div></div>", Description = "empty clearfix boxes between rows")]
    public void ABoxThatContainsOrClearsItsFloatsIsAsTallAsThey(string body)
    {
        var runs = Runs(body);
        Assert.That(Below(runs, "A", "B"), Is.EqualTo(20).Within(0.011));
    }

    [Test]
    public void FloatDoesNothingOnAFlexItem()
    {
        var runs = Runs("<div style='display:flex'><div class='r'>A</div><div class='l'>B</div></div>");
        Assert.That(Run(runs, "A").X, Is.EqualTo(20).Within(1e-9));
        Assert.That(Run(runs, "B").X, Is.EqualTo(20 + Run(runs, "A").Width).Within(1e-9));
    }

    [TestCase("<div><div class='l'>A</div><p>B</p></div>", "beside a float", Description = "a paragraph beside the float")]
    [TestCase("<div><div class='l'>A</div>text</div>", "beside a float", Description = "text beside the float")]
    [TestCase("<div>text<div class='l'>A</div></div>", "after text", Description = "a float on a line of text")]
    [TestCase("<div><div class='l'>A</div></div><p>B</p>", "does not contain", Description = "floats their box does not contain")]
    [TestCase("<div><div class='l'>A</div><div style='clear:right'></div></div>", "beside a float", Description = "clear on the other side")]
    [TestCase("<div><div class='l'>A</div><div style='clear:both;margin-top:5pt'>B</div></div>", "no top margin", Description = "clearance with a margin")]
    [TestCase("<div><div class='l'>A</div><div style='clear:both'><p style='margin-top:5pt'>B</p></div></div>", "no top margin", Description = "a margin that collapses through the clearing box")]
    [TestCase("<div><div class='l'>A</div><div class='cf' style='background:red'></div></div>", "no top margin", Description = "an empty clearfix box that paints")]
    [TestCase("<p><span class='l'>A</span>B</p>", "float is supported on", Description = "an inline element")]
    [TestCase("<ul><li class='l'>A</li></ul>", "float is supported on", Description = "a list item")]
    [TestCase("<table><tr><td><div class='l'>A</div></td></tr></table>", "directly in a table cell", Description = "a box in a cell")]
    [TestCase("<style>p::before{content:'x';float:left}</style><p>A</p>", "float is supported on", Description = "a pseudo-element")]
    [TestCase("<style>.t::before{display:table;content:'x'}</style><div class='t'>A</div>", "blank box of a clearfix", Description = "a table pseudo-element with text")]
    public void WhatWouldFlowBesideAFloatIsRefused(string body, string message)
    {
        var error = Assert.Throws<FactsPdfException>(() => Runs(body))!;
        Assert.That(error.Code, Is.EqualTo("FPDF1201"));
        Assert.That(error.Message, Does.Contain(message));
    }

    [Test]
    public void ClearWithoutFloatsBeforeItChangesNothing()
    {
        var plain = Runs("<p>A</p><div><p>B</p></div>");
        var cleared = Runs("<p>A</p><div style='clear:both'><p style='clear:left'>B</p></div>");
        Assert.That(Below(cleared, "A", "B"), Is.EqualTo(Below(plain, "A", "B")).Within(1e-9));
    }

    [Test]
    public void ABorderBoxHeightOfAFlexItemOrFloatIncludesItsPadding()
    {
        const string item = "<div{0} style='box-sizing:border-box;height:40pt;padding:10pt;width:100pt'>A</div>";
        var flex = Runs("<div style='display:flex;align-items:flex-start'>" + item.Replace("{0}", "") + "</div><p>B</p>");
        var floated = Runs("<div class='cf'>" + item.Replace("{0}", " class='l'") + "</div><p>B</p>");
        Assert.That(Below(flex, "A", "B"), Is.EqualTo(30).Within(1e-9));
        Assert.That(Below(floated, "A", "B"), Is.EqualTo(30).Within(1e-9));
    }

    private static string PagePlaces(string body) => string.Join(" / ",
        TextLayout.Layout(HtmlDocumentReader.ReadTree(Css + body, Page, default), Page, default)
            .Select(page => string.Join('|', page.Runs.Select(run => FormattableString.Invariant($"{run.Text}@{run.X:F0}")))));

    [Test]
    public void AFloatWhoseBottomMarginDoesNotFitThePageMovesToTheNext()
    {
        // As Chrome prints css-break/float-with-large-margin-bottom-cross-page-002-print.html.
        Assert.That(PagePlaces("<div style='height:320pt'></div><div class='l' style='margin-bottom:60pt'>A</div>"), Is.EqualTo(" / A@20"));
        Assert.That(PagePlaces("<div style='height:320pt'></div><div class='l' style='margin-bottom:10pt'>A</div>"), Is.EqualTo("A@20"));
        Assert.That(PagePlaces("<div style='height:320pt'></div><div class='l' style='width:50%'>A</div><div class='l' style='width:50%;margin-bottom:60pt'>B</div>"),
            Is.EqualTo("A@20 / B@20"));
    }

    // Compared with Chrome on 11 pages: floats that do not fit the rest of the page together are placed one by
    // one. One that fits stays, one that does not moves to the next page (and none starts above an earlier one),
    // and on each page the floats that are there go to their side afresh. The page area is 260pt wide and holds
    // 18 lines; the floats start on line 18, or on line 17 where the height says 320pt.
    [TestCase("<div class='l' style='width:50%'>A</div><div class='l' style='width:50%'>B<br>B2</div>", 340, "A@20 / B@20|B2@20|after@20")]
    [TestCase("<div class='r' style='width:50%'>A</div><div class='r' style='width:50%'>B<br>B2</div>", 340, "A@150 / B@150|B2@150|after@20")]
    [TestCase("<div class='l' style='width:50%'>A</div><div class='r' style='width:50%'>B<br>B2</div>", 340, "A@20 / B@150|B2@150|after@20")]
    [TestCase("<div class='l' style='width:50%'>A<br>A2</div><div class='l' style='width:50%'>B</div>", 340, " / A@20|A2@20|B@150|after@20")]
    [TestCase("<div class='l' style='width:30%'>A</div><div class='l' style='width:30%'>B<br>B2</div><div class='l' style='width:30%'>C</div>", 340,
        "A@20 / B@20|B2@20|C@98|after@20")]
    [TestCase("<div class='l' style='width:50%'>A</div><div class='l' style='width:50%'>B<br>B2<br>B3<br>B4</div>", 320, "A@20|B@150|B2@150 / B3@20|B4@20|after@20")]
    public void FloatsThatDoNotFitThePageTogetherArePlacedOneByOne(string floats, int above, string expected)
    {
        Assert.That(PagePlaces($"<div style='height:{above}pt'></div>" + floats + "<p style='clear:both'>after</p>"), Is.EqualTo(expected));
    }
}
