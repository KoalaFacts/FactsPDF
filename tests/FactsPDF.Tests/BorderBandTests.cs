using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// The double, groove, ridge, inset and outset border styles, painted as Chrome paints them: every side
/// of the box a filled polygon mitred at the corners, in one band or two (BorderBands).
/// </summary>
/// <remarks>
/// The test box is an empty div 30pt high at the page content corner, so its border box spans x 20 to
/// 280 and, in PDF coordinates, y 220 (top) down to 220 - 30 - 2 * width.
/// </remarks>
[TestFixture]
public sealed class BorderBandTests
{
    private static readonly PdfOptions Page = new() { SnapToPixels = false, Tagged = false, PageWidth = 300, PageHeight = 240, Margin = 20 };
    private const string Reset = "<style>html,body{margin:0}p{margin:0}ul,ol{margin:0;padding:0}</style>";

    private static string Box(string border) => Reset + "<div style='height:30pt;" + border + "'></div>";

    private static string Content(string html, PdfOptions? options = null)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(html, output, options ?? Page);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    private static List<LayoutPage> Layout(string html)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(html, Page, default), Page, default);

    // The filled border polygons of a content stream, in paint order.
    private static string[] Bands(string content)
        => content.Split('\n').Where(line => line.EndsWith(" l h f Q", StringComparison.Ordinal)).ToArray();

    private static void Fails(string html, string code)
    {
        using var output = new MemoryStream();
        output.Write("ORIGINAL"u8);
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(html, output, Page));
        Assert.That(error!.Code, Is.EqualTo(code), error.Message);
        Assert.That(output.ToArray(), Is.EqualTo("ORIGINAL"u8.ToArray()));
    }

    [Test]
    public void ADoubleBorderIsTwoStripesOfAThirdAtTheOuterAndInnerEdge()
    {
        // 6px: stripes of round(6 / 3) = 2px (1.5pt) at depths 0-1.5pt and 3-4.5pt, mitred at the corners.
        var bands = Bands(Content(Box("border:6px double #000")));
        Assert.That(bands, Has.Length.EqualTo(8));
        Assert.That(bands[0], Is.EqualTo("q 0 0 0 rg 20 220 m 280 220 l 278.5 218.5 l 21.5 218.5 l h f Q"));
        Assert.That(bands[1], Is.EqualTo("q 0 0 0 rg 23 217 m 277 217 l 275.5 215.5 l 24.5 215.5 l h f Q"));
        // The bottom edge is at 220 - 30 - 9 = 181; the left side runs between the top and bottom mitres.
        Assert.That(bands[2], Is.EqualTo("q 0 0 0 rg 20 181 m 280 181 l 278.5 182.5 l 21.5 182.5 l h f Q"));
        Assert.That(bands[4], Is.EqualTo("q 0 0 0 rg 20 220 m 21.5 218.5 l 21.5 182.5 l 20 181 l h f Q"));
    }

    [TestCase("4px", "22.25 217.75 m 277.75 217.75 l 277 217 l 23 217")]
    [TestCase("5px", "22.25 217.75 m 277.75 217.75 l 276.25 216.25 l 23.75 216.25")]
    public void DoubleStripesRoundAThirdOfTheWidthToWholePixels(string width, string innerTop)
    {
        // 4px: stripes of round(1.33) = 1px with a 2px gap; 5px: round(1.67) = 2px stripes, a 1px gap.
        var bands = Bands(Content(Box("border:" + width + " double #000")));
        Assert.That(bands, Has.Length.EqualTo(8));
        Assert.That(bands[1], Is.EqualTo("q 0 0 0 rg " + innerTop + " l h f Q"));
    }

    [Test]
    public void ADoubleBorderNarrowerThanThreePixelsIsSolid()
    {
        var two = Bands(Content(Box("border:2px double #000")));
        Assert.That(two, Has.Length.EqualTo(4));
        Assert.That(two[0], Is.EqualTo("q 0 0 0 rg 20 220 m 280 220 l 278.5 218.5 l 21.5 218.5 l h f Q"));
        // The over-correction boundary: exactly 3px (medium) is two 1px stripes.
        Assert.That(Bands(Content(Box("border:3px double #000"))), Has.Length.EqualTo(8));
        Assert.That(Bands(Content(Box("border-style:double"))), Has.Length.EqualTo(8));
    }

    [Test]
    public void AnInsetBorderIsDarkOnTheTopAndLeftAndLitOnTheBottomAndRight()
    {
        // Chrome 158 prints a black inset border as #545454 (Color::Light of black, too dark to darken)
        // and #a8a8a8 (Light of that), measured in the C10 reference pack (shade-inset).
        var bands = Bands(Content(Box("border:3px inset #000")));
        Assert.That(bands, Has.Length.EqualTo(4));
        Assert.That(bands[0], Is.EqualTo("q 0.329 0.329 0.329 rg 20 220 m 280 220 l 277.75 217.75 l 22.25 217.75 l h f Q"));
        Assert.That(bands[1], Is.EqualTo("q 0.659 0.659 0.659 rg 20 185.5 m 280 185.5 l 277.75 187.75 l 22.25 187.75 l h f Q"));
        Assert.That(bands[2], Does.StartWith("q 0.329 0.329 0.329 rg "));
        Assert.That(bands[3], Does.StartWith("q 0.659 0.659 0.659 rg "));
    }

    [Test]
    public void AnOutsetBorderIsTheReverseOfInset()
    {
        var bands = Bands(Content(Box("border:3px outset #000")));
        Assert.That(bands.Select(band => band[..24]), Is.EqualTo(new[]
        {
            "q 0.659 0.659 0.659 rg 2", "q 0.329 0.329 0.329 rg 2", "q 0.659 0.659 0.659 rg 2", "q 0.329 0.329 0.329 rg 2"
        }));
    }

    // Dark and lit shades measured in Chrome 158 (C10 reference pack, shade-inset): the dark one is
    // Color::Dark(), except that a colour no further from black than #202020 is lightened first and is
    // its own dark shade; the lit one is Color::Light() unless the colour is within #ececec of white.
    [TestCase("#808080", "0.173 0.173 0.173", "0.831 0.831 0.831")]
    [TestCase("#ff0000", "0.671 0 0", "1 0 0")]
    [TestCase("#336699", "0.09 0.18 0.271", "0.31 0.62 0.933")]
    [TestCase("#202020", "0.455 0.455 0.455", "0.784 0.784 0.784")]
    [TestCase("#212121", "0 0 0", "0.459 0.459 0.459")]
    [TestCase("#545454", "0 0 0", "0.659 0.659 0.659")]
    [TestCase("#c0c0c0", "0.424 0.424 0.424", "1 1 1")]
    [TestCase("#ebebeb", "0.592 0.592 0.592", "1 1 1")]
    [TestCase("#ececec", "0.596 0.596 0.596", "0.925 0.925 0.925")]
    [TestCase("#ffffff", "0.671 0.671 0.671", "1 1 1")]
    public void TwoToneShadesFollowChromesFormulaForEveryColour(string color, string dark, string lit)
    {
        var bands = Bands(Content(Box("border:3px inset " + color)));
        Assert.That(bands[0], Does.StartWith("q " + dark + " rg "));
        Assert.That(bands[1], Does.StartWith("q " + lit + " rg "));
    }

    [Test]
    public void ACurrentColorTwoToneBorderPrintsEeeeeeWhateverTheTextColour()
    {
        // WebKit's legacy rule, measured: an inset border with no colour is #9a9a9a over #eeeeee.
        var bands = Bands(Content(Box("border:3px inset;color:#cc3300")));
        Assert.That(bands[0], Does.StartWith("q 0.604 0.604 0.604 rg "));
        Assert.That(bands[1], Does.StartWith("q 0.933 0.933 0.933 rg "));
        // The over-correction boundary: a solid currentcolor side keeps the text colour.
        Assert.That(Content(Box("border:3px solid;color:#cc3300")), Does.Contain("0.8 0.2 0 rg"));
    }

    [Test]
    public void ATranslucentTwoToneBorderShadesItsColourAndKeepsItsAlpha()
    {
        var bands = Bands(Content(Box("border:3px inset rgba(255,0,0,0.5)")));
        Assert.That(bands[0], Does.Contain("0.671 0 0 rg "));
        Assert.That(bands[1], Does.Contain("1 0 0 rg "));
        Assert.That(bands[0], Does.Contain(" gs "));
    }

    [Test]
    public void AGrooveIsAnInsetOuterHalfAndAnOutsetInnerHalf()
    {
        // #f0f0f0 as the fieldset: lit #f0f0f0, dark #9c9c9c. 4px: two 2px halves.
        var bands = Bands(Content(Box("border:4px groove #f0f0f0")));
        Assert.That(bands, Has.Length.EqualTo(8));
        Assert.That(bands[0], Is.EqualTo("q 0.612 0.612 0.612 rg 20 220 m 280 220 l 278.5 218.5 l 21.5 218.5 l h f Q"));
        Assert.That(bands[1], Is.EqualTo("q 0.941 0.941 0.941 rg 21.5 218.5 m 278.5 218.5 l 277 217 l 23 217 l h f Q"));
        // The bottom side: lit outside, dark inside.
        Assert.That(bands[2], Does.StartWith("q 0.941 0.941 0.941 rg "));
        Assert.That(bands[3], Does.StartWith("q 0.612 0.612 0.612 rg "));
    }

    [Test]
    public void ARidgeIsTheReverseOfAGroove()
    {
        var bands = Bands(Content(Box("border:4px ridge #f0f0f0")));
        Assert.That(bands[0], Does.StartWith("q 0.941 0.941 0.941 rg "));
        Assert.That(bands[1], Does.StartWith("q 0.612 0.612 0.612 rg "));
        Assert.That(bands[2], Does.StartWith("q 0.612 0.612 0.612 rg "));
        Assert.That(bands[3], Does.StartWith("q 0.941 0.941 0.941 rg "));
    }

    [Test]
    public void AnOddGrooveGivesTheOuterHalfTheExtraPixel()
    {
        // 3px: outer (3 + 1) / 2 = 2px (1.5pt), inner 1px.
        var bands = Bands(Content(Box("border:3px groove #fff")));
        Assert.That(bands[0], Does.EndWith(" 20 220 m 280 220 l 278.5 218.5 l 21.5 218.5 l h f Q"));
        Assert.That(bands[1], Does.EndWith(" 21.5 218.5 m 278.5 218.5 l 277.75 217.75 l 22.25 217.75 l h f Q"));
        // 1px: the whole width is the outer half.
        Assert.That(Bands(Content(Box("border:1px groove #fff"))), Has.Length.EqualTo(4));
    }

    [Test]
    public void SidesOfOtherStylesInTheSameBoxAreMitredBandsToo()
    {
        var bands = Bands(Content(Box("border:3px solid #000;border-top-style:double")));
        Assert.That(bands, Has.Length.EqualTo(5));
        // The solid left side meets the double top at its outer corner and its inner corner.
        Assert.That(bands[3], Is.EqualTo("q 0 0 0 rg 20 220 m 22.25 217.75 l 22.25 187.75 l 20 185.5 l h f Q"));
        Assert.That(Content(Box("border:3px solid #000")), Does.Not.Contain(" l h f Q"));
    }

    [Test]
    public void ATransparentSideKeepsItsWidthAndMitreButPaintsNothing()
    {
        var bands = Bands(Content(Box("border:3px inset #000;border-right-color:transparent")));
        Assert.That(bands, Has.Length.EqualTo(3));
        Assert.That(bands[0], Is.EqualTo("q 0.329 0.329 0.329 rg 20 220 m 280 220 l 277.75 217.75 l 22.25 217.75 l h f Q"));
    }

    [Test]
    public void TheDisplayCommandCountMatchesThePaintedBands()
    {
        foreach (var border in new[] { "border:6px double #000", "border:3px inset #000;border-right-color:transparent",
            "border:3px groove #fff", "border:1px groove #fff", "border:2px double #000;background-color:#eee" })
        {
            var html = Box(border);
            var commands = Layout(html).Sum(page => page.PaintBoxes.Sum(box => box.CommandCount));
            var background = border.Contains("background", StringComparison.Ordinal) ? 1 : 0;
            Assert.That(commands, Is.EqualTo(Bands(Content(html)).Length + background), border);
        }
    }

    [Test]
    public void AContinuedBoxHasNoTopOrBottomBandsOnItsMiddlePages()
    {
        var html = Reset + "<div style='border:6px double #000'>" + string.Concat(Enumerable.Repeat("<p>line</p>", 60)) + "</div>";
        var pages = Layout(html);
        Assert.That(pages.Count, Is.GreaterThan(2));
        var middle = pages[1].PaintBoxes.Single();
        // Only the left and right sides, two stripes each, ending square at the page edges.
        Assert.That(middle.CommandCount, Is.EqualTo(4));
        Assert.That(pages.Sum(page => page.PaintBoxes.Sum(box => box.CommandCount)),
            Is.EqualTo(Bands(Content(html)).Length));
    }

    [Test]
    public void InlineBoxesListItemsAndCellsTakeTheNewStyles()
    {
        Assert.That(Bands(Content(Reset + "<p>A <span style='border:3px double #000'>B</span> C</p>")), Has.Length.EqualTo(8));
        Assert.That(Bands(Content(Reset + "<ul><li style='border:3px inset #000'>A</li></ul>")), Has.Length.EqualTo(4));
        Assert.That(Bands(Content(Reset + "<table><tr><td style='border:4px ridge #fff'>A</td></tr></table>")), Has.Length.EqualTo(8));
    }

    [Test]
    public void BandsAreArtifactsInTaggedPdf()
    {
        var content = Content(Box("border:3px double #000"), Page with { Tagged = true });
        Assert.That(content, Does.Contain("/Artifact BMC\nq 0 0 0 rg 20 220 m "));
    }

    // Border widths snap to whole CSS pixels before the bands split them (measured, width-snap-double
    // and width-snap-groove): 2pt (2.67px) is 2px, a solid double; 1pt is 1px, one groove band; 0.3em at
    // 12pt is 4.8px, 4px, two 2px halves.
    [TestCase("border:2pt double #000", 4)]
    [TestCase("border:1pt groove #fff", 4)]
    [TestCase("border:0.3em ridge #fff", 8)]
    [TestCase("border:7.5px double #000", 8)]
    public void ADoubleGrooveOrRidgeSplitsItsSnappedWidth(string border, int bands)
        => Assert.That(Bands(Content(Box(border))), Has.Length.EqualTo(bands));

    [Test]
    public void InsetAndOutsetTakeAnyWidth()
        => Assert.That(Bands(Content(Box("border:2pt inset #000"))), Has.Length.EqualTo(4));

    // Chrome's square dots along a side, in pixels: a dot at each end, and between them dots two widths apart
    // whose first gap depends on the length: the first dot's length, the start and number of the middle ones,
    // the last dot's length.
    [TestCase(1, 7, "1 2x2 1")]
    [TestCase(1, 8, "2 3x2 1")]
    [TestCase(2, 12, "2 3x2 2")]
    [TestCase(2, 13, "2 3x2 2")]
    [TestCase(2, 14, "2 4x2 2")]
    [TestCase(2, 15, "2 5x2 2")]
    [TestCase(3, 18, "4 7x1 4")]
    [TestCase(3, 20, "3 5x2 3")]
    [TestCase(3, 23, "3 7x2 3")]
    [TestCase(2, 3, "2 0x0 0")]
    public void ANarrowDottedSideHasChromesSquareDots(int width, int length, string dots)
    {
        var (first, last, start, count) = BorderBands.SquareDots(width * 0.75, length * 0.75);
        Assert.That($"{first / 0.75:0.##} {start / 0.75:0.##}x{count} {last / 0.75:0.##}", Is.EqualTo(dots));
    }

    // 310px of 5px dots: 32 of them, 4.839px apart.
    [TestCase(5, 310, 9.829, 305)]
    [TestCase(4, 7, 0, 0)]
    [TestCase(4, 8, 0, 4)]
    [TestCase(4, 9, 4.99, 5)]
    public void AWideDottedSideHasFittedRoundDots(int width, int length, double step, double span)
    {
        var dots = BorderBands.RoundDotSteps(width * 0.75, length * 0.75);
        Assert.That(dots.Step / 0.75, Is.EqualTo(step).Within(0.001));
        Assert.That(dots.Span / 0.75, Is.EqualTo(span).Within(0.001));
    }

    // Chrome 159, a 6px side: solid up to 24px, two shrunk dashes up to 30px.
    [TestCase(24, 12, 6, 0)]
    [TestCase(25, 10, 5, 2)]
    [TestCase(28, 11.2, 5.6, 2)]
    [TestCase(30, 12, 6, 2)]
    public void AShortDashedSideShrinksItsDashes(int length, double dash, double gap, int count)
    {
        var dashes = BorderBands.Dashes(4.5, length * 0.75);
        Assert.That(dashes.Dash / 0.75, Is.EqualTo(dash).Within(0.001));
        Assert.That(dashes.Gap / 0.75, Is.EqualTo(gap).Within(0.001));
        Assert.That(dashes.Count, Is.EqualTo(count));
    }

    [Test]
    public void ADottedSideJoinsOtherStyles()
    {
        var content = Content(Box("border:6px double #000;border-top:3px dotted #000"));
        Assert.That(Bands(content), Has.Length.EqualTo(6), "Two bands on each of the three double sides.");
        Assert.That(content, Does.Contain("q 0 0 0 rg 20 220 m 280 220 l 275.5 217.75 l 24.5 217.75 l h W n 20 217.75 2.25 2.25 re "));
    }

    [TestCase("<section style='outline:3px hidden #000'>A</section>", "FPDF1202")]
    [TestCase("<div style='border-style:wavy'></div>", "FPDF1202")]
    public void UnsupportedCombinationsFail(string html, string code)
        => Fails(Reset + html, code);

    [Test]
    public void CollapsedTableDoubleBorderIsPaintedWithTwoBands()
    {
        var bands = Bands(Content(Box("border:3px double #000")));
        Assert.That(bands, Has.Length.EqualTo(8));
        Assert.DoesNotThrow(() => Content(Reset + "<table style='border-collapse:collapse'><tr><td style='border:3px double #000'>A</td></tr></table>"));
    }

    // Chrome gives a joint of collapsed borders to the widest one: the lines of a narrower double border stop at it,
    // and the wide border crosses the whole joint (WPT css/CSS2/tables/border-conflict-width-023.xht).
    [Test]
    public void AWideDoubleBorderKeepsItsJointsInACollapsedTable()
    {
        const string Cell = "<td style='border:4px double #000'>A</td>", Wide = "<td style='border:12px double #000'>A</td>";
        var options = new PdfOptions { PageWidth = 300, PageHeight = 240, Margin = 20, Tagged = false };
        var boxes = TableLayoutTests.Layout(Reset + "<table style='border-collapse:collapse'><tr>" + Cell + Cell + Cell + "</tr><tr>"
            + Cell + Wide + Cell + "</tr><tr>" + Cell + Cell + Cell + "</tr></table>", options).Single().PaintBoxes;
        var wide = boxes.Where(box => box.Style.BorderLeft.Width == 9).OrderBy(box => box.X).ToArray();
        var lines = boxes.Where(box => box.Style.BorderTop.Width == 9).OrderBy(box => box.Top).ToArray();
        Assert.That((wide.Length, lines.Length), Is.EqualTo((2, 2)));
        Assert.That(wide.Select(box => (box.Top, box.Top + box.Height)), Is.All.EqualTo((lines[0].Top, lines[1].Top + 9)).Within(1e-6));
        var narrow = boxes.Where(box => box.Style.BorderTop.Width == 3 && box.Top > lines[0].Top && box.Top < lines[1].Top + 9).ToArray();
        Assert.That(narrow, Has.Length.EqualTo(4));
        Assert.That(narrow.All(box => box.X + box.Width <= wide[0].X + 1e-6 || box.X >= wide[1].X + 9 - 1e-6), Is.True);
    }
}
