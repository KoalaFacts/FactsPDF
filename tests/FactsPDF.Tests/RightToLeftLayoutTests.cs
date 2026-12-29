using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Right-to-left paragraphs, blocks and tables (dir="rtl" and direction:rtl). The page area is 360pt wide and starts
/// at 20pt; every expected position was compared with Chrome's printed PDF.
/// </summary>
[TestFixture]
public sealed class RightToLeftLayoutTests
{
    private const string Sheet = "<style>html,body{margin:0}p{margin:0}table{border-spacing:0}td,th{padding:0}</style>";
    private const double Left = 20, Right = 380;
    private static readonly PdfFont Arabic = PdfFont.FromBytes(KerningFontFixture.CreateArabic());

    private static PdfOptions Options => new() { Tagged = false, Fonts = [Arabic], PageWidth = 400, PageHeight = 300, Margin = 20 };

    private static LayoutPage Page(string body) => TableLayoutTests.Layout(Sheet + body, Options).Single();

    private static string Painted(string body) => string.Concat(Page(body).Runs.OrderBy(run => run.X)
        .Select(run => Bidi.IsRightToLeft(run.Text) ? Bidi.Visual(run.Text) : run.Text));

    private static (double Left, double Right) Line(string body)
    {
        var runs = Page(body).Runs;
        return (runs.Min(run => run.X), runs.Max(run => run.X + run.Width));
    }

    // Hebrew letters stand in for right-to-left letters.
    [TestCase("a b.", ".a b")]
    [TestCase("\u05D0\u05D1 a b", "a b \u05D1\u05D0")]
    [TestCase("a, \u05D0 (b)", "(b) \u05D0 ,a")]
    [TestCase("1 2", "2 1", TestName = "numbers alone follow the paragraph")]
    [TestCase("a 1 2", "a 1 2", TestName = "numbers after a letter follow the letter")]
    [TestCase("$ 1.2", "1.2 $")]
    public void AParagraphIsOrderedFromTheRight(string text, string painted) => Assert.That(Painted($"<p dir=rtl>{text}</p>"), Is.EqualTo(painted));

    [TestCase("", false)]
    [TestCase("text-align:start", false)]
    [TestCase("text-align:right", false)]
    [TestCase("text-align:end", true)]
    [TestCase("text-align:left", true)]
    [TestCase("text-align:justify", false)]
    public void TheLineStartsAtTheRight(string style, bool atLeft)
    {
        var (left, right) = Line($"<div dir=rtl><p style='{style}'>a b</p></div>");
        Assert.That(atLeft ? left : right, Is.EqualTo(atLeft ? Left : Right).Within(1e-6));
    }

    [Test]
    public void TextIndentIsOnTheRight() => Assert.That(Line("<p dir=rtl style='text-indent:30pt'>a</p>").Right, Is.EqualTo(Right - 30).Within(1e-6));

    [Test]
    public void LeftToRightContentInsideStartsAtTheLeftAgain()
        => Assert.That(Line("<div dir=rtl><p dir=ltr>a b.</p></div>").Left, Is.EqualTo(Left).Within(1e-6));

    [Test]
    public void DirIsBelowEveryAuthorDeclaration()
        => Assert.That(Line("<style>p{direction:ltr}</style><p dir=rtl>a</p>").Left, Is.EqualTo(Left).Within(1e-6));

    [TestCase("", 280, 380)]
    [TestCase("margin-left:50pt", 280, 380, TestName = "the left margin gives way")]
    [TestCase("margin-right:50pt", 230, 330)]
    [TestCase("margin:0 auto", 150, 250)]
    [TestCase("margin-right:auto", 20, 120)]
    public void ABlockStandsAtTheRight(string style, double left, double right)
    {
        var box = Page($"<div dir=rtl><div style='width:100pt;height:10pt;background:#abc;{style}'></div></div>").PaintBoxes.Single();
        Assert.That((box.X, box.X + box.Width), Is.EqualTo((left, right)));
    }

    // The direction that places a box is the one of the block around it.
    [Test]
    public void ABlocksOwnDirectionDoesNotMoveIt()
    {
        var box = Page("<div dir=rtl style='width:100pt;height:10pt;background:#abc'></div>").PaintBoxes.Single();
        Assert.That(box.X, Is.EqualTo(Left));
    }

    [Test]
    public void ATableRunsFromTheRightAndKeepsItsColumns()
    {
        var page = Page("<div dir=rtl><table style='table-layout:fixed;width:150pt'><col style='width:50pt'><col style='width:100pt'>"
            + "<tr><td style='background:#a00'>a<td style='background:#0a0'>b<tr><td colspan=2 style='background:#00a'>b</table></div>");
        Assert.That(page.PaintBoxes.Select(box => (box.X, box.Width)).Order(),
            Is.EqualTo(new[] { (230d, 100d), (230d, 150d), (330d, 50d) }));
        Assert.That(page.Runs.Single(run => run.Text == "a").X, Is.GreaterThan(330));
    }

    // The table's own direction orders its columns; the direction around it places it.
    [Test]
    public void ARightToLeftTableInLeftToRightContentStaysAtTheLeft()
    {
        var page = Page("<table dir=rtl><tr><td>a<td>b</table>");
        Assert.That(page.Runs.OrderBy(run => run.X).Select(run => run.Text), Is.EqualTo(new[] { "b", "a" }));
        Assert.That(page.Runs.Min(run => run.X), Is.EqualTo(Left).Within(1));
    }

    [Test]
    public void AMirroredRowIsTaggedInReadingOrder()
    {
        var pdf = System.Text.Encoding.Latin1.GetString(TableLayoutTests.Pdf(
            Sheet + "<table dir=rtl><tr><td>a<td>b</table>", Options with { Tagged = true }));
        var cells = System.Text.RegularExpressions.Regex.Matches(pdf, @"/S\s*/TD\b.*?/K\s*\[?\s*(\d+)", System.Text.RegularExpressions.RegexOptions.Singleline);
        // The first cell in the source is painted last, at the right.
        Assert.That(cells.Select(cell => cell.Groups[1].Value), Is.EqualTo(new[] { "1", "0" }));
    }

    // Chrome measures the page area of a right-to-left root from its right edge: 500pt less two 20pt margins is
    // 613.33px, laid out 614px wide and ending at a whole pixel from the right edge of the paper.
    [TestCase("<html dir=rtl><body>", 500 - 27 * 0.75)]
    [TestCase("<html><body dir=rtl>", 27 * 0.75 + 614 * 0.75)]
    public void ARightToLeftRootMeasuresThePageFromTheRight(string open, double right)
    {
        var html = $"<!doctype html>{open}<style>@page{{size:500pt 300pt;margin:20pt}}body{{margin:0}}div{{width:75pt;height:15pt;background:#00f}}</style><div></div></body></html>";
        var pdf = System.Text.Encoding.Latin1.GetString(TableLayoutTests.Pdf(html, new() { Tagged = false }));
        var box = System.Text.RegularExpressions.Regex.Match(pdf, @"([\d.]+) [\d.]+ 75 15 re");
        Assert.That(double.Parse(box.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + 75, Is.EqualTo(right).Within(1e-3));
    }

    [Test]
    public void TheDirPseudoClassReadsTheNearestDirAttribute()
    {
        var page = Page("<style>p:dir(rtl){color:#f00}</style><div dir=rtl><p>a</p><p dir=ltr>b</p></div><p style='direction:rtl'>a b</p>");
        Assert.That(page.Runs.Select(run => run.Style.Color == new Rgb(1, 0, 0) || run.Style.Color == new Rgb(255, 0, 0)), Is.EqualTo(new[] { true, false, false }));
    }

    // Resets written for both sides replace the logical ones in either direction.
    [Test]
    public void ALogicalSideThatALaterDeclarationReplacesChangesNothing()
        => Assert.That(Line("<div dir=rtl><p style='padding-inline-start:40px;padding:0'>a</p></div>").Right, Is.EqualTo(Right).Within(1e-6));

    // left and right name sides of the page, whatever the direction; only the text inside starts at the right.
    [TestCase("<div style='clear:both'></div>")]
    [TestCase("", "display:block")]
    [TestCase("", "display:table")]
    public void FloatsKeepTheirSides(string clearing, string? after = null)
    {
        var css = after is null ? "" : $"<style>.c::after{{content:'';clear:both;{after}}}</style>";
        var page = Page($"{css}<div dir=rtl class=c><div style='float:left;width:100pt;height:10pt;background:#abc'>a</div>"
            + $"<div style='float:right;width:60pt;height:10pt;background:#abc'>b</div>{clearing}</div>");
        Assert.That(page.PaintBoxes.Select(box => (box.X, box.Width)).Order(), Is.EqualTo(new[] { (Left, 100d), (Right - 60, 60d) }));
        Assert.That(page.Runs.Select(run => run.X + run.Width).Order(), Is.EqualTo(new[] { Left + 100, Right }).Within(1e-6));
    }

    [Test]
    public void ABlockBeforeOrAfterBoxStandsAtTheRight()
    {
        var page = Page("<style>div::before{content:'a';display:block}div::after{content:'';display:block;width:50pt;height:5pt;background:#abc}</style><div dir=rtl>b</div>");
        Assert.That(page.Runs.Select(run => run.X + run.Width), Is.EqualTo(new[] { Right, Right }).Within(1e-6));
        Assert.That(page.PaintBoxes.Single().X, Is.EqualTo(Right - 50).Within(1e-6));
    }

    // What Chrome draws and FactsPDF cannot yet fails, never silently.
    [TestCase("<p>a <span dir=rtl>b</span></p>")]
    [TestCase("<p dir=rtl>a <bdi>b</bdi></p>")]
    [TestCase("<p dir=rtl>a <span style='padding:2px'>b</span></p>")]
    [TestCase("<ul dir=rtl><li>a</ul>")]
    [TestCase("<div dir=rtl style='display:flex'><p>a</p></div>")]
    [TestCase("<div dir=rtl><div style='float:left'>a</div>b</div>", TestName = "text beside a float, as in left-to-right content")]
    [TestCase("<style>div::after{content:'a';display:block;direction:ltr}</style><div dir=rtl>a</div>")]
    [TestCase("<div dir=rtl><p style='margin-inline-start:5px'>a</p></div>")]
    [TestCase("<div dir=rtl><p style='border-start-start-radius:5px'>a</p></div>")]
    [TestCase("<div dir=rtl><p style='margin-inline-start:5px;margin-left:3px'>a</p></div>", TestName = "a logical side that names the other side in right-to-left text")]
    [TestCase("<div dir=rtl><p style='justify-self:center;width:50px'>a</p></div>")]
    [TestCase("<pre dir=rtl>a  b</pre>")]
    [TestCase("<p dir=rtl style='width:5pt'>aaaaaaaa</p>")]
    [TestCase("<div dir=rtl style='width:20pt'><table style='width:50pt'><tr><td>a</table></div>")]
    public void WhatIsNotImplementedFails(string body) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Page(body))!.Code, Is.AnyOf("FPDF1201", "FPDF1305"));

    [TestCase("<html dir=rtl><body><div style='width:500pt;height:9pt;background:red'></div></body></html>")]
    [TestCase("<html dir=rtl><style>@page{@top-center{content:'a'}}</style><body><p>a</p></body></html>")]
    public void ARightToLeftRootThatWouldScaleOrHoldMarginBoxesFails(string html) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => TableLayoutTests.Pdf(html, Options))!.Code, Is.EqualTo("FPDF1201"));
}
