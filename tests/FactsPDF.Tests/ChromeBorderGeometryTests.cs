using System.Text;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Border and outline geometry measured in Chrome 158's print output (the C10 reference pack): border and
/// outline widths snapped to whole CSS pixels, outline offsets, fitted dashes, mitred sides of different
/// colours, outline styles and font-relative corner radii.
/// </summary>
/// <remarks>
/// The test box is a div at the page content corner, so its border box starts at x 20 and, in PDF
/// coordinates, its top is at y 220. 1px is 0.75pt.
/// </remarks>
[TestFixture]
public sealed class ChromeBorderGeometryTests
{
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 300, PageHeight = 240, Margin = 20 };
    private const string Reset = "<style>html,body{margin:0}p,h2{margin:0;font-weight:normal}</style>";

    private static string Content(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Reset + html, output, Page);
        return Encoding.Latin1.GetString(output.ToArray());
    }

    private static List<LayoutPage> Layout(string html)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, Page, default), Page, default);

    private static BoxStyle Box(string html) => ((BlockNode)HtmlDocumentReader.ReadTree(Reset + html, Page, default).Children.Single()).BoxStyle;

    // The filled border polygons of a content stream, in paint order.
    private static string[] Bands(string content)
        => content.Split('\n').Where(line => line.EndsWith(" l h f Q", StringComparison.Ordinal)).ToArray();

    // width-snap-solid / width-snap-left: a width between 0 and 1px is 1px, any other is floored to whole
    // pixels, in layout and in paint.
    [TestCase("0.1px", 0.75)]
    [TestCase("0.5px", 0.75)]
    [TestCase("0.9px", 0.75)]
    [TestCase("1px", 0.75)]
    [TestCase("1.25px", 0.75)]
    [TestCase("1.75px", 0.75)]
    [TestCase("2.5px", 1.5)]
    [TestCase("1pt", 0.75)]
    [TestCase("2pt", 1.5)]
    [TestCase("3pt", 3)]
    [TestCase("3.4px", 2.25)]
    [TestCase("thin", 0.75)]
    [TestCase("medium", 2.25)]
    [TestCase("thick", 3.75)]
    [TestCase("calc(1px + 1pt)", 1.5)]
    [TestCase("0.75pt", 0.75)]
    public void BorderWidthsSnapToWholeCssPixels(string width, double points)
        => Assert.That(Box("<div style='border-top:" + width + " solid red'>A</div>").BorderTop.EffectiveWidth,
            Is.EqualTo(points).Within(1e-9));

    [Test]
    public void TheSnappedWidthMovesTheContent()
    {
        // width-snap-left: 'Ab' after a 1pt left border starts 1px (0.75pt) into the box.
        var run = Layout("<div style='border-left:1pt solid red'>Ab</div>").Single().Runs.Single();
        Assert.That(run.X, Is.EqualTo(20.75).Within(1e-9));
    }

    [Test]
    public void OutlineWidthAndOffsetSnapToWholeCssPixels()
    {
        // width-snap-outline: a 2px outline at 2.5px offset is stroked 2px (1.5pt) wide at 2px (1.5pt).
        var content = Content("<div style='height:15pt;outline:2px solid red;outline-offset:2.5px'></div>");
        Assert.That(content, Does.Contain(
            "q 1 0 0 RG 1.5 w 0 j 17.75 202.75 m 17.75 222.25 l 282.25 222.25 l 282.25 202.75 l h S Q"));
        Assert.That(Content("<div style='height:15pt;outline:2.5px solid red'></div>"), Does.Contain("q 1 0 0 RG 1.5 w 0 j "));
    }

    [Test]
    public void AWideOutlineIsPainted()
        => Assert.That(Content("<div style='height:15pt;outline:20px solid red'></div>"), Does.Contain("q 1 0 0 RG 15 w 0 j "));

    [Test]
    public void ANegativeOutlineOffsetStopsAtTheBoxCentreOnEachAxis()
    {
        // outline-offset: -15px on a 150x20px box insets the 3px outline 15px horizontally and 10px
        // vertically (half the height): the stroke centre is 13.5px and 8.5px inside.
        var content = Content("<div style='width:112.5pt;height:15pt;outline:3px solid red;outline-offset:-15px'></div>");
        Assert.That(content, Does.Contain(
            "q 1 0 0 RG 2.25 w 0 j 30.125 211.375 m 30.125 213.625 l 122.375 213.625 l 122.375 211.375 l h S Q"));
    }

    [Test]
    public void ADashedOutlineIsFittedDashesOnEachSideOfTheOutlineBox()
    {
        // outline-offset: 2pt (2px) dashed at -4px on a 150x20px box: the outline box is 146x16px; the top
        // has 15 dashes of 6px with 4px gaps, each side 2 dashes.
        var content = Content("<div style='width:112.5pt;height:15pt;outline:2pt dashed red;outline-offset:-4px'></div>");
        Assert.That(content, Does.Contain(
            "q 1 0 0 rg 21.5 218.5 m 131 218.5 l 129.5 217 l 23 217 l h W n 21.5 217 4.5 1.5 re 29 217 4.5 1.5 re "));
        Assert.That(content, Does.Contain(" 126.5 217 4.5 1.5 re f Q"));
        Assert.That(content, Does.Contain(" l h W n 21.5 214 1.5 4.5 re 21.5 206.5 1.5 4.5 re f Q"));
    }

    [Test]
    public void DashedBordersFitTheGapSoEverySideStartsAndEndsWithADash()
    {
        // dashed-lengths: 3px dashes are 6px with a 3px gap stretched to 3.09px over the 206px top side;
        // the 26px sides have three dashes with 4px gaps.
        var content = Content("<div style='width:150pt;height:15pt;border:3px dashed #c00'></div>");
        Assert.That(content, Does.Contain(
            "q 0.8 0 0 rg 20 220 m 174.5 220 l 172.25 217.75 l 22.25 217.75 l h W n 20 217.75 4.5 2.25 re 26.818 217.75 4.5 2.25 re "));
        Assert.That(content, Does.Contain(" l h W n 20 215.5 2.25 4.5 re 20 208 2.25 4.5 re 20 200.5 2.25 4.5 re f Q"));
    }

    [Test]
    public void AOnePixelDashedBorderTakesTheDashCountWhoseGapIsNearestTwoWidths()
    {
        // dashed-lengths: 1px dashes are 3px; the 202px side takes 41 dashes with 1.975px gaps.
        var content = Content("<div style='width:150pt;height:15pt;border:1px dashed #c00'></div>");
        Assert.That(content, Does.Contain(" l h W n 20 219.25 2.25 0.75 re 23.731 219.25 2.25 0.75 re "));
    }

    [Test]
    public void SolidSidesOfDifferentColoursMeetAlongTheCornerDiagonals()
    {
        // solid-mitre: Chrome mitres each side into the corners.
        var bands = Bands(Content("<div style='height:30pt;border:7.5pt solid;border-color:#c00 #0a0 #00c #c80'></div>"));
        Assert.That(bands, Has.Length.EqualTo(4));
        Assert.That(bands, Has.One.EqualTo("q 0.8 0.533 0 rg 20 220 m 27.5 212.5 l 27.5 182.5 l 20 175 l h f Q"));
        // The over-correction boundary: one colour keeps the legacy rectangles.
        Assert.That(Bands(Content("<div style='height:30pt;border:7.5pt solid #c00'></div>")), Is.Empty);
    }

    [Test]
    public void ADashedSideSharesABoxWithBandedSides()
    {
        var content = Content("<div style='height:30pt;border:3px double #000;border-left-style:dashed'></div>");
        Assert.That(Bands(content), Has.Length.EqualTo(6));
        Assert.That(content, Does.Contain(" l h W n "));
    }

    [Test]
    public void OutlineStylesArePaintedAsTheBordersOfTheOutlineBox()
    {
        // outline-styles: a 6px #6699cc groove outline is #3c5a78 outside and #7fbfff inside.
        const string html = "<div style='height:15pt;outline:6px groove #6699cc'></div>";
        var bands = Bands(Content(html));
        Assert.That(bands, Has.Length.EqualTo(8));
        Assert.That(bands[0], Does.StartWith("q 0.235 0.353 0.471 rg "));
        Assert.That(bands[1], Does.StartWith("q 0.498 0.749 1 rg "));
        Assert.That(Layout(html).Sum(page => page.PaintBoxes.Sum(box => box.CommandCount)), Is.EqualTo(8));
        // A 6px double outline is two 2px stripes per side.
        Assert.That(Bands(Content("<div style='height:15pt;outline:6px double red'></div>")), Has.Length.EqualTo(8));
    }

    [TestCase("<p style='outline:2px solid red'>A</p>")]
    [TestCase("<h2 style='outline:2px solid red'>A</h2>")]
    [TestCase("<pre style='outline:2px solid red'>A</pre>")]
    public void ParagraphsHeadingsAndPreTakeOutlines(string html)
        => Assert.That(Content(html), Does.Contain("q 1 0 0 RG 1.5 w 0 j "));

    [TestCase("1em", "12pt")]
    [TestCase("2rem", "24pt")]
    public void CornerRadiiTakeEmAndRem(string relative, string physical)
        => Assert.That(Content("<div style='background:#abc;border-radius:" + relative + "'>A</div>"),
            Is.EqualTo(Content("<div style='background:#abc;border-radius:" + physical + "'>A</div>")));

    [TestCase("<style>div{font-size:12pt;border-radius:0.1em;border:1pt solid #000}</style><div>A</div>", "<div style='font-size:12pt;border-radius:1.2pt;border:1pt solid #000'>A</div>")]
    [TestCase("<style>html{font-size:12pt}div{border-radius:0.1rem;border:1pt solid #000}</style><div>A</div>", "<style>html{font-size:12pt}</style><div style='border-radius:1.2pt;border:1pt solid #000'>A</div>")]
    [TestCase("<div style='font-size:6pt;border-radius:10em;border:1pt solid #000'>A</div>", "<div style='font-size:6pt;border-radius:60pt;border:1pt solid #000'>A</div>")]
    public void FontRelativeCornerRadiiValidatePhysicalBoundsAfterResolution(string relative, string physical)
        => Assert.That(Content(relative), Is.EqualTo(Content(physical)));

    [Test]
    public void OutlinePaintsAfterSiblingBoxBackgrounds()
    {
        var content = Content("<div style='outline:2pt solid #224466;background:#e8eef8'>A</div><div style='background:#dddddd;height:10pt'>B</div>");
        var siblingFill = content.IndexOf("0.867 0.867 0.867 rg", StringComparison.Ordinal);
        var outlineStroke = content.IndexOf("0.133 0.267 0.4 RG", StringComparison.Ordinal);
        Assert.That(siblingFill, Is.GreaterThanOrEqualTo(0));
        Assert.That(outlineStroke, Is.GreaterThan(siblingFill));
    }

    [TestCase("<div style='font-size:12pt;border-radius:0.01em;border:1pt solid #000'>A</div>")]
    [TestCase("<div style='font-size:12pt;border-radius:10em;border:1pt solid #000'>A</div>")]
    public void OutOfRangeResolvedFontRelativeCornerRadiiFail(string html)
    {
        var error = Assert.Throws<FactsPdfException>(() => Content(html));
        Assert.That(error!.Code, Is.EqualTo("FPDF1202"));
    }
}
