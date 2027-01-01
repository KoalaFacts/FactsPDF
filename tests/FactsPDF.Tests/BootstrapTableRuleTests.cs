using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Rules Bootstrap 5 and the templates on it set on tables and images: a shadow on the table header, text-align that
/// follows the parent, margins on a paragraph directly in a cell, and an image pulled over its line. Compared with
/// Chrome 159.
/// </summary>
[TestFixture]
public sealed class BootstrapTableRuleTests
{
    private static readonly PdfOptions Page = new() { Tagged = false, PageWidth = 240, PageHeight = 200, Margin = 20 };
    private const string Sheet = "<style>body{margin:0}table{border-spacing:0}td,th{padding:4pt;font-weight:400}p{margin:0}</style>";

    private static List<LayoutPage> Layout(string html) => TableLayoutTests.Layout(Sheet + html, Page);

    private static FactsPdfException Refusal(string html) => Assert.Throws<FactsPdfException>(() => Layout(html))!;

    private static PaintedBox[] Shadows(LayoutPage page) => [.. page.PaintBoxes.Where(box => box.Style.Effects.Shadows is not null)];

    [Test]
    public void AHeaderShadowSurroundsAllHeaderRowsBelowTheCells()
    {
        var page = Layout("<table><thead style='box-shadow:0 3px 3px #000;background:#080'><tr><th>A<th>B<tr><th>A<th>B</thead><tr><td>A<td>B</table>").Single();
        var shadow = Shadows(page).Single();
        var cells = page.PaintBoxes.Where(box => box.Style.BackgroundColor is not null).ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(cells, Has.Length.EqualTo(4));
            Assert.That((shadow.X, shadow.Top), Is.EqualTo((cells[0].X, cells[0].Top)));
            Assert.That(shadow.X + shadow.Width, Is.EqualTo(cells[3].X + cells[3].Width).Within(1e-6));
            Assert.That(shadow.Top + shadow.Height, Is.EqualTo(cells[3].Top + cells[3].Height).Within(1e-6));
            Assert.That(shadow.Order, Is.LessThan(cells.Min(box => box.Order)));
        });
    }

    [Test]
    public void TheShadowFollowsTheRadiusOfTheHeader() =>
        Assert.That(Shadows(Layout("<table><thead style='box-shadow:0 3px 3px #000;border-radius:4px'><tr><th>A</thead><tr><td>B</table>").Single())
            .Single().Style.HasRoundedCorners, Is.True);

    [Test]
    public void TheShadowRepeatsWithTheHeader()
    {
        var pages = Layout("<table><thead style='box-shadow:0 3px 0 red'><tr><th>A</thead>" + string.Concat(Enumerable.Repeat("<tr><td>B", 12)) + "</table>");
        Assert.That(pages, Has.Count.GreaterThan(1));
        Assert.That(pages.Select(page => Shadows(page).Length), Is.All.EqualTo(1));
    }

    [TestCase("<table><thead style='box-shadow:inset 0 3px 3px #000'><tr><th>A</thead><tr><td>B</table>")]
    [TestCase("<table><thead><tr><td>A</thead><thead style='box-shadow:0 3px 3px #000'><tr><th>A</thead><tr><td>B</table>")]
    [TestCase("<table><tbody style='box-shadow:0 3px 3px #000'><tr><td>B</table>")]
    [TestCase("<table><tr style='box-shadow:0 3px 3px #000'><td>B</table>")]
    public void OtherShadowsOnTablePartsFail(string html) => Assert.That(Refusal(html).Code, Is.EqualTo("FPDF1201"));

    private static double Left(string html) => Layout(html).Single().Runs.Single().X;

    [TestCase("<table width=200><tr align=right><th>A</table>", "text-align:right")]
    [TestCase("<table width=200><tr><th>A</table>", "text-align:left")]
    [TestCase("<table width=200><tr dir=rtl><th dir=ltr>A</table>", "text-align:right", TestName = "start is the parent's start")]
    public void MatchParentTakesTheSideOfTheParent(string html, string expected) =>
        Assert.That(Left("<style>th{text-align:inherit;text-align:-webkit-match-parent}</style>" + html),
            Is.EqualTo(Left("<style>th{" + expected + "}</style>" + html)).Within(1e-6));

    [Test]
    public void AParagraphInACellTakesRelativeAndHorizontalMargins()
    {
        const string Inset = "margin:0 1em 1rem 1.5rem;padding:0 2pt;font-size:10pt";
        Assert.That(Describe("<td><p style='" + Inset + "'>A B</p>"), Is.EqualTo(Describe("<td><div><p style='" + Inset + "'>A B</p></div>")));
        Assert.That(Refusal("<table><tr><td><p style='margin-left:10%'>A</p></table>").Code, Is.EqualTo("FPDF1201"));

        static string Describe(string cell)
        {
            var page = Layout("<table border=1><tr>" + cell + "</table>").Single();
            return string.Join("; ", page.Runs.Select(run => FormattableString.Invariant($"{run.Text} {run.X:0.###} {run.Baseline:0.###}"))
                .Concat(page.PaintBoxes.Select(box => FormattableString.Invariant($"{box.X:0.###} {box.Top:0.###} {box.Width:0.###} {box.Height:0.###}"))));
        }
    }

    // The same paragraph outside a cell keeps its margin outside its background.
    [Test]
    public void TheMarginOfAParagraphElsewhereStaysAMargin()
    {
        var page = Layout("<style>p{margin-left:30pt}</style><table><tr><td><p>A</p></table><p style='background:#eee'>A</p>").Single();
        Assert.That(page.PaintBoxes.Single(box => box.Style.BackgroundColor is not null).X, Is.EqualTo(50).Within(1e-6));
    }

    [Test]
    public void ABlockImageInACellTakesMargins()
    {
        double X(string margin) => Layout("<table width=200><tr><td>" + Image.Replace("MARGIN", "display:block;" + margin) + "</table>").Single().Images.Single().X;
        // The cell is 150pt wide with 4pt of padding: 142pt for an image of 30pt.
        Assert.That(X("margin:0 auto"), Is.EqualTo(20 + 4 + 56).Within(1e-6));
        Assert.That(X("margin-left:10pt"), Is.EqualTo(20 + 4 + 10).Within(1e-6));
    }

    private const string Image = "<img alt='' style='width:30pt;height:20pt;MARGIN' src='data:image/gif;base64,R0lGODlhAQABAPAAAP8AAAAAACH5BAAAAAAALAAAAAABAAEAAAICRAEAOw=='>";

    [Test]
    public void ANegativeBottomMarginLetsAnInlineImageHangBelowItsLine()
    {
        double Overhang(string margin)
        {
            var page = Layout("<div>A" + Image.Replace("MARGIN", margin) + "</div>").Single();
            return page.Images.Single().Top + 20 - (Page.PageHeight - page.Runs[0].Baseline);
        }
        Assert.That(Overhang("margin-bottom:-8pt"), Is.EqualTo(8).Within(1e-6));
        Assert.That(Overhang("margin-bottom:0"), Is.EqualTo(0).Within(1e-6));
    }

    [TestCase("display:block;margin-bottom:-8pt")]
    [TestCase("margin-bottom:-40pt")]
    public void OtherNegativeImageMarginsFail(string style) =>
        Assert.That(Refusal("<div>A" + Image.Replace("MARGIN", style) + "</div>").Code, Is.EqualTo("FPDF1201"));
}
