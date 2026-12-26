using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// border-radius beyond one uniform ring: percentages and elliptical corners, borders whose sides differ,
/// patterned borders, and rounded tables, cells, lists and inline boxes. The expected geometry was measured
/// in Chrome's print output.
/// </summary>
[TestFixture]
public sealed class RoundedBorderTests
{
    private static readonly PdfOptions Page = new() { PageWidth = 300, PageHeight = 240, Margin = 20 };
    private const string Reset = "<!DOCTYPE html><style>html,body,p,ul{margin:0;padding:0}td,th{padding:0}</style>";
    private const string Box = "width:120pt;height:60pt;box-sizing:border-box";

    private static List<LayoutPage> Layout(string html) =>
        [.. TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, Page, default), Page, default)];

    // The paint operators of the page's boxes, inline boxes included.
    private static string Paint(string html)
    {
        var page = Layout(html).Single();
        var output = new StringBuilder();
        var alpha = new PdfAlphaStates();
        PdfPaintSerializer.Append(output, [.. page.PaintBoxes, .. page.Images.Where(i => i.Decoration is not null).Select(i => i.Decoration!)],
            Page.PageHeight, 100_000, default, ref alpha);
        return output.ToString();
    }

    private static string Failure(string html) =>
        Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Reset + html, new MemoryStream(), Page))!.Code;

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    [TestCase("50%", "60pt / 30pt")]
    [TestCase("10% 20pt", "12pt 20pt / 6pt 20pt")]
    [TestCase("calc(10% + 3pt)", "15pt / 9pt")]
    [TestCase("10pt 20pt / 5pt", "10pt 20pt 10pt 20pt / 5pt 5pt 5pt 5pt")]
    // Radii too large for the box shrink together until they fit it.
    [TestCase("999pt", "30pt")]
    [TestCase("100%", "60pt / 30pt")]
    public void RadiiResolveAgainstTheBorderBoxAndFitIt(string radius, string same)
    {
        string Draw(string value) => Paint($"<div style='{Box};background:#abc;border:3pt solid #000;border-radius:{value}'></div>");
        Assert.That(Draw(radius), Is.EqualTo(Draw(same)));
        Assert.That(Count(Draw(radius), " c "), Is.EqualTo(12), "background, outer and inner edge");
    }

    [Test]
    public void ACornerLonghandTakesAHorizontalAndAVerticalRadius()
    {
        string Draw(string css) => Paint($"<div style='{Box};background:#abc;{css}'></div>");
        Assert.That(Draw("border-top-left-radius:20pt 10%"), Is.EqualTo(Draw("border-radius:20pt 0 0 0 / 6pt 0 0 0")));
        // The legacy spelling of a / b, which Chrome keeps for the prefixed shorthand only.
        Assert.That(Draw("-webkit-border-radius:20pt 6pt"), Is.EqualTo(Draw("border-radius:20pt / 6pt")));
        Assert.That(Draw("border-radius:20pt 0"), Does.Contain(" c "));
        Assert.That(Draw("border-radius:20pt / 0"), Does.Not.Contain(" c "), "a radius of zero on one axis is a square corner");
    }

    [TestCase("4pt /")]
    [TestCase("/ 4pt")]
    [TestCase("4pt / 1pt 2pt 3pt 4pt 5pt")]
    [TestCase("4pt / inherit")]
    [TestCase("4pt / -1pt")]
    [TestCase("-10%")]
    [TestCase("4pt / 2pt / 1pt")]
    public void MalformedRadiiFail(string radius) =>
        Assert.That(Failure($"<div style='border-radius:{radius}'>A</div>"), Is.EqualTo("FPDF1202"));

    // One operation paints the whole ring while the painted sides share a style and colour; otherwise every
    // side paints inside its own polygon.
    [TestCase("border:2pt solid red", 1)]
    [TestCase("border:solid red;border-width:2pt 8pt 4pt 0", 1)]
    [TestCase("border-left:4pt solid red", 1)]
    [TestCase("border:2pt solid red;border-bottom:2pt solid transparent", 3)]
    [TestCase("border:4pt solid;border-color:red lime blue black", 4)]
    [TestCase("border:2pt dashed red", 1)]
    [TestCase("border:2pt dashed red;border-left-width:5pt", 4)]
    [TestCase("border:6pt double red", 2)]
    [TestCase("border:6pt groove red", 8)]
    public void TheCommandBudgetCountsWhatIsPainted(string border, int operations)
    {
        var html = $"<div style='{Box};border-radius:12pt;{border}'></div>";
        Assert.That(Layout(html).Single().PaintBoxes.Single().CommandCount, Is.EqualTo(operations));
        Assert.That(Count(Paint(html), "Q\n"), Is.EqualTo(operations));
    }

    // Chrome mitres a side from the outer corner through the inner corner to the chord of the inner curve:
    // with a 12pt radius and 3pt sides that is 7.5pt in from both edges.
    [Test]
    public void ASideOfItsOwnColourEndsAtTheMitreOfTheRoundedCorner()
    {
        var paint = Paint($"<div style='{Box};border-radius:12pt;border:3pt solid;border-color:red lime blue black'></div>");
        Assert.That(paint, Does.Contain("1 0 0 rg 20 220 m 27.5 212.5 l 132.5 212.5 l 140 220 l h W n "));
    }

    [Test]
    public void ASideBesideAMissingOneKeepsTheWholeCornerCurve()
    {
        // The bottom side has no neighbours, so its region is a rectangle as deep as the corner radius.
        var paint = Paint($"<div style='{Box};border-radius:12pt;border-bottom:3pt solid blue;border-top:3pt solid red'></div>");
        Assert.That(paint, Does.Contain("0 0 1 rg 20 160 m 20 172 l 140 172 l 140 160 l h W n "));
    }

    // Measured: a 160 by 80px box with a 16px radius and a 3px dashed border has 50 dashes of 6px whose gap
    // fits the 445px middle path; 1px dots are not fitted.
    [TestCase("3px dashed", "9", 4.5, 2.25)]
    [TestCase("1px dotted", "", 0.75, 0.75)]
    public void ADashedRingFitsItsGapToTheWholePath(string border, string _, double dash, double gap)
    {
        var paint = Paint($"<div style='width:120pt;height:60pt;box-sizing:border-box;border-radius:16px;border:{border} red'></div>");
        var pattern = Regex.Match(paint, @"\[([\d.]+) ([\d.]+)\] 0 d ");
        Assert.That(double.Parse(pattern.Groups[1].Value, CultureInfo.InvariantCulture), Is.EqualTo(dash).Within(0.03));
        Assert.That(double.Parse(pattern.Groups[2].Value, CultureInfo.InvariantCulture), Is.EqualTo(gap).Within(0.1));
        Assert.That(paint, Does.Contain("W* n "), "the stroke is clipped to the ring");
    }

    [TestCase("<table style='background:#abc;border:1pt solid red;border-radius:6pt'><tr><td>A</table>")]
    [TestCase("<table><tr><td style='background:#abc;border-radius:6pt'>A</table>")]
    [TestCase("<table><tr><th style='border:1pt solid red;border-radius:50%'>A</table>")]
    [TestCase("<table><caption style='background:#abc;border-radius:6pt'>A</caption><tr><td>B</table>")]
    [TestCase("<ul style='background:#abc;border-radius:6pt'><li>A</ul>")]
    [TestCase("<ul><li style='background:#abc;border-radius:6pt'>A</ul>")]
    [TestCase("<p>A <span style='background:#abc;border-radius:3pt'>B</span></p>")]
    public void TablesListsAndInlineBoxesRoundTheirPaint(string html)
    {
        html = html.Replace("<th style='", "<th style='font-weight:400;", StringComparison.Ordinal);
        Assert.That(Paint(html), Does.Contain(" c "));
        Assert.That(Paint(Regex.Replace(html, "border-radius:[^;']+", "border-radius:0")), Does.Not.Contain(" c "));
    }

    [Test]
    public void ARowRadiusDoesNothingAndACollapsedBorderStaysSquare()
    {
        const string rows = "<tr style='background:#abc;{0}'><td>A<td>B</table>";
        Assert.That(Paint("<table>" + rows.Replace("{0}", "border-radius:6pt")), Is.EqualTo(Paint("<table>" + rows.Replace("{0}", ""))));
        var collapsed = Paint("<table style='border-collapse:collapse;border:2pt solid red;border-radius:6pt'><tr><td>A</table>");
        Assert.That(collapsed, Does.Contain("1 0 0 rg").And.Not.Contain(" c "));
    }

    [Test]
    public void AWrappedInlineBoxRoundsOnlyItsOwnEnds()
    {
        var paint = Paint("<p style='width:60pt'><span style='background:#abc;border-radius:3pt'>one two three four five six seven</span></p>");
        var fragments = paint.Split("Q\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.That(fragments, Has.Length.GreaterThan(2));
        Assert.That(fragments.Select(f => Count(f, " c ")), Is.EqualTo(fragments.Select((_, i) => i == 0 || i == fragments.Length - 1 ? 2 : 0)));
    }

    [Test]
    public void APercentageRadiusOnABoxThatSpansPagesFails()
    {
        var lines = string.Concat(Enumerable.Repeat("line<br>", 40));
        Assert.That(Failure($"<div style='background:#abc;border-radius:10%'>{lines}</div>"), Is.EqualTo("FPDF1302"));
    }

    [Test]
    public void AnInnerRadiusLongerThanItsSideEndsOnTheOppositeOne()
    {
        // The border box is 75pt square with one 75pt corner, so the 45pt padding box is cut by the ellipse of
        // radius 60pt about (95, 145): Chrome keeps that radius instead of shrinking it to 45pt.
        var paint = Paint("<div style='width:60px;height:60px;border:20px solid transparent;border-radius:100px 0 0 0;background:#abc;background-clip:padding-box'></div>");
        // The curve crosses the bottom edge at 95 - sqrt(60^2 - 15^2) and the right edge at 145 plus the same root.
        Assert.That(paint, Does.Contain("80 160 m 36.905 160 l "));
        Assert.That(paint, Does.Contain(" 80 203.095 c h f"));
        Assert.That(Count(paint, " l "), Is.EqualTo(1), "only the square corner between the ends of the curve");
    }

    [Test]
    public void ACornerThatReachesPastTheBoxInsideTheBorderHidesItsBackground()
    {
        var paint = Paint("<div style='width:10pt;height:10pt;border:40pt solid red;border-radius:90pt 0 0 0;background:#abc'></div>");
        Assert.That(Count(paint, " c "), Is.EqualTo(2), "the background and the border fill the same outer edge");
        Assert.That(paint, Does.Not.Contain("f*"));
        var gradient = Paint("<div style='width:10pt;height:10pt;border:40pt solid red;border-radius:90pt 0 0 0;background:linear-gradient(red,blue);background-clip:padding-box'></div>");
        Assert.That(gradient, Does.Contain("q 0 0 m h W n "), "nothing of the gradient shows");
    }

    // A circle stays one however far its shadow spreads; a small radius on a larger box grows by less.
    [TestCase(2, 1, 149, ExpectedResult = 150)]
    [TestCase(40, 5, 30, ExpectedResult = 17.91)]
    [TestCase(40, 0, 30, ExpectedResult = 0)]
    public double ASpreadShadowRadiusDependsOnHowMuchOfTheBoxTheCornerCovers(double side, double radius, double spread) =>
        Math.Round(CornerRadii.Uniform(radius).Grow(spread, side, side).TopLeftX, 2);

    [Test]
    public void ADashedBorderThickerThanItsCurveAllowsFails() =>
        Assert.That(Failure("<div style='width:40pt;height:40pt;border:20pt dashed red;border-radius:80pt 0 0 0'></div>"), Is.EqualTo("FPDF1302"));

    [TestCase("<table style='border-radius:6pt;overflow:hidden'><tr><td>A</table>")]
    [TestCase("<table style='border-radius:6pt;overflow:clip;border-collapse:collapse'><tr><td>A</table>")]
    [TestCase("<table><tr><td style='border-radius:6pt;overflow:hidden'>A</table>")]
    [TestCase("<hr style='border-radius:4pt'>")]
    [TestCase("<body style='border-radius:4pt'>A</body>")]
    public void BoxesThatDoNotRoundTheirCornersFail(string html) => Assert.That(Failure(html), Is.EqualTo("FPDF1201"));
}
