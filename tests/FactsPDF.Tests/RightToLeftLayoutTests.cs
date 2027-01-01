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
        Assert.That(cells.Select(cell => cell.Groups[1].Value), Is.EqualTo(new[] { "0", "1" }));
    }

    // Chrome writes the cells in source order wherever they stand, so copied text reads as the source does.
    [TestCase("<tr><td>a<td>b<td>c", "abc", "cba")]
    [TestCase("<tr><td colspan=2>a<td>b<tr><td>c<td colspan=2>d", "abcd", "badc")]
    [TestCase("<tr><td rowspan=2>a<td>b<td>c<tr><td>d<td>e", "abcde", "cbaed")]
    [TestCase("<tr><td>a<td rowspan=2>b<td>c<tr><td>d<td>e", "abcde", "cbaed")]
    public void AMirroredRowIsWrittenInSourceOrder(string rows, string written, string fromTheLeft)
    {
        // The test font has only these letters, so c, d and e are words.
        string[] words = ["a", "b", "aa", "bb", "ab"];
        var html = string.Concat(rows.Select((letter, i) => i > 0 && rows[i - 1] == '>' && letter != '<' ? words[letter - 'a'] : letter.ToString()));
        var firstRow = rows.Split("<tr>")[1].Split("<td").Length - 1;
        foreach (var style in new[] { "", "border-collapse:collapse;border:1px solid", "table-layout:fixed;width:200pt" })
        {
            var cells = Page($"<table dir=rtl style='{style}'>{html}</table>").Runs
                .Select(run => (Letter: (char)('a' + Array.IndexOf(words, run.Text)), run.X)).ToList();
            Assert.That(string.Concat(cells.Select(cell => cell.Letter)), Is.EqualTo(written));
            Assert.That(string.Concat(cells.OrderBy(cell => cell.Letter - 'a' >= firstRow).ThenBy(cell => cell.X).Select(cell => cell.Letter)),
                Is.EqualTo(fromTheLeft));
        }
    }

    // A width in the first row belongs to the column its cell stands in, which is counted from the right.
    [Test]
    public void AFixedMirroredTableTakesItsWidthsFromTheFirstRow()
    {
        var page = Page("<table dir=rtl style='table-layout:fixed;width:200pt;border-spacing:0'>"
            + "<tr><td style='width:50pt;padding:0;background:#a00'>a<td style='padding:0;background:#0a0'>b</table>");
        Assert.That(page.PaintBoxes.Select(box => (box.X - Left, box.Width)), Is.EqualTo(new[] { (150d, 50d), (0d, 150d) }));
    }

    // A4 is 793.70px wide, and without margins Chrome lays it out 794px wide: 210mm (793.69px) in right-to-left
    // content stands at the right of that, 0.3px in, which can carry a left edge over to the next whole pixel.
    [Test]
    public void APageAreaWithoutMarginsReachesPastThePaper()
    {
        var html = "<!doctype html><html><style>@page{size:210mm 297mm;margin:0}html,body{width:210mm}body{margin:0;direction:rtl}"
            + "div{width:189.4px;height:20px;background:#00f}</style><body><div></div></body></html>";
        var pdf = System.Text.Encoding.Latin1.GetString(TableLayoutTests.Pdf(html, new() { Tagged = false }));
        Assert.That(pdf, Does.Contain($"{605 * 0.75:0.##} ".Replace(',', '.')));
        Assert.That(pdf, Does.Not.Contain("re W n"));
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

    // The first item stands at the main start, which is the right; left and right stay sides of the page.
    [TestCase("", "ba", 280, 380)]
    [TestCase("justify-content:flex-end", "ba", 20, 120)]
    [TestCase("justify-content:end", "ba", 20, 120)]
    [TestCase("justify-content:left", "ba", 20, 120)]
    [TestCase("justify-content:right", "ba", 280, 380)]
    [TestCase("justify-content:center", "ba", 150, 250)]
    [TestCase("justify-content:space-between", "ba", 20, 380)]
    [TestCase("flex-direction:row-reverse", "ab", 20, 120)]
    [TestCase("flex-direction:row-reverse;justify-content:start", "ab", 280, 380)]
    [TestCase("flex-direction:row-reverse;justify-content:left", "ab", 20, 120)]
    public void AFlexRowRunsFromTheRight(string style, string fromTheLeft, double left, double right)
    {
        var page = Page($"<div dir=rtl style='display:flex;{style}'><div style='width:40pt;height:10pt;background:#abc'>a</div><div style='width:60pt;height:10pt;background:#abc'>b</div></div>");
        Assert.That(string.Concat(page.Runs.OrderBy(run => run.X).Select(run => run.Text)), Is.EqualTo(fromTheLeft));
        Assert.That((page.PaintBoxes.Min(box => box.X), page.PaintBoxes.Max(box => box.X + box.Width)), Is.EqualTo((left, right)));
    }

    [Test]
    public void AnAutoMarginAndAWrappedLineFollowTheRowFromTheRight()
    {
        static string Item(string style) => $"<div style='height:10pt;background:#abc;{style}'></div>";
        var pushed = Page($"<div dir=rtl style='display:flex'>{Item("width:40pt")}{Item("width:60pt;margin-right:auto")}</div>").PaintBoxes;
        Assert.That(pushed.Select(box => box.X).Order(), Is.EqualTo(new[] { 20d, 340d }));
        var wrapped = Page($"<div dir=rtl style='display:flex;flex-wrap:wrap'>{Item("width:200pt")}{Item("width:200pt")}</div>").PaintBoxes;
        Assert.That(wrapped.Select(box => (box.X, box.Top)), Is.EqualTo(new[] { (180d, 20d), (180d, 30d) }));
    }

    private const string Boxed = "<span style='background:#ff0;border:0 solid red;border-left-width:4.5pt;padding:0 12pt 0 3pt;margin:0 6pt 0 9pt'>";

    [Test]
    public void AnInlineBoxSurroundsItsTextAndKeepsItsOwnSides()
    {
        var page = Page($"<p dir=rtl>\u05D0 {Boxed}\u05D1</span> \u05D0\u05D0</p>");
        var box = page.Images.Single();
        var texts = page.Runs.Where(run => run.Text.Trim().Length > 0).OrderBy(run => run.X).ToArray();
        Assert.That(texts.Select(run => run.Text.Trim()), Is.EqualTo(new[] { "\u05D0\u05D0", "\u05D1", "\u05D0" }));
        Assert.That(box.X + 7.5, Is.EqualTo(texts[1].X).Within(1e-6), "the border and the padding on the left");
        Assert.That(box.X + box.Width - 12, Is.EqualTo(texts[1].X + texts[1].Width).Within(1e-6), "the padding on the right");
        Assert.That(texts[2].X + texts[2].Width, Is.EqualTo(Right).Within(1e-6));
        Assert.That(box.X + box.Width + 6, Is.EqualTo(texts[2].X).Within(1e-6), "the margin on the right");
        Assert.That(box.X - 9, Is.EqualTo(texts[0].X + texts[0].Width).Within(1e-6), "the margin on the left");
    }

    [Test]
    public void AnInlineBoxThatWrapsIsOpenAtTheLeftOfItsFirstLine()
    {
        var pieces = Page($"<p dir=rtl>\u05D0 {Boxed}\u05D1<br>\u05D0\u05D0</span></p>").Images;
        Assert.That(pieces.Select(piece => (piece.Decoration!.OmitLeftEdge, piece.Decoration.OmitRightEdge)),
            Is.EqualTo(new[] { (true, false), (false, true) }));
        Assert.That(pieces[1].X + pieces[1].Width, Is.EqualTo(Right).Within(1e-6));
    }

    [Test]
    public void AnInlineBoxOfRightToLeftWordsInALeftToRightLineOpensAtTheLeft()
    {
        var page = Page($"<p>a {Boxed}\u05D0 \u05D1</span> \u05D0\u05D0 b</p>");
        var box = page.Images.Single();
        // The word after the box is painted before it.
        Assert.That(page.Runs.Single(run => run.Text.Contains("\u05D0\u05D0")).X, Is.LessThan(box.X));
        var pieces = Page($"<p>a {Boxed}\u05D0<br>\u05D1</span></p>").Images;
        Assert.That(pieces.Select(piece => (piece.Decoration!.OmitLeftEdge, piece.Decoration.OmitRightEdge)),
            Is.EqualTo(new[] { (false, true), (true, false) }));
    }

    [Test]
    public void NestedAndEmptyInlineBoxesStandInReadingOrderFromTheRight()
    {
        static string Box(string colour, string text) => $"<span style='background:{colour};padding:0 3pt'>{text}</span>";
        var boxes = Page($"<p dir=rtl>\u05D0 {Box("#111", "\u05D1 " + Box("#222", "\u05D0\u05D0"))}{Box("#333", "")}{Box("#444", "")} \u05D1\u05D1</p>").Images
            .OrderBy(box => box.SourceOffset).ToArray();
        var (outer, inner, first, second) = (boxes[0], boxes[1], boxes[2], boxes[3]);
        Assert.That(inner.X, Is.EqualTo(outer.X + 3).Within(1e-6));
        Assert.That(first.X + 6, Is.EqualTo(outer.X).Within(1e-6));
        Assert.That(second.X + 6, Is.EqualTo(first.X).Within(1e-6));
    }

    // What Chrome draws and FactsPDF cannot yet fails, never silently.
    [TestCase("<p>a <span dir=rtl>b</span></p>")]
    [TestCase("<p dir=rtl>a <bdi>b</bdi></p>")]
    [TestCase("<p dir=rtl>a <span style='padding:2px'>b \u05D0</span></p>", TestName = "a box whose text the writing direction takes apart, right to left")]
    [TestCase("<ul dir=rtl><li>a</ul>")]
    [TestCase("<div dir=rtl style='display:flex;flex-direction:column'><p>a</p></div>")]
    [TestCase("<div dir=rtl style='display:grid'><p>a</p></div>")]
    [TestCase("<div dir=rtl style='columns:2'><p>a</p></div>")]
    [TestCase("<div dir=rtl><div style='float:left'>a</div>b</div>", TestName = "text beside a float, as in left-to-right content")]
    [TestCase("<style>div::after{content:'a';display:block;direction:ltr}</style><div dir=rtl>a</div>")]
    [TestCase("<div dir=rtl><p style='margin-inline-start:5px'>a</p></div>")]
    [TestCase("<div dir=rtl><p style='border-start-start-radius:5px'>a</p></div>")]
    [TestCase("<div dir=rtl><p style='margin-inline-start:5px;margin-left:3px'>a</p></div>", TestName = "a logical side that names the other side in right-to-left text")]
    [TestCase("<div dir=rtl><p style='justify-self:center;width:50px'>a</p></div>")]
    [TestCase("<pre dir=rtl>a  b</pre>")]
    [TestCase("<div dir=rtl style='width:20pt'><table style='width:50pt'><tr><td>a</table></div>")]
    public void WhatIsNotImplementedFails(string body) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => Page(body))!.Code, Is.AnyOf("FPDF1201", "FPDF1305"));

    [TestCase("<html dir=rtl><body><div style='width:500pt;height:9pt;background:red'></div></body></html>")]
    [TestCase("<html dir=rtl><style>@page{@top-center{content:'a'}}</style><body><p>a</p></body></html>")]
    public void ARightToLeftRootThatWouldScaleOrHoldMarginBoxesFails(string html) =>
        Assert.That(Assert.Throws<FactsPdfException>(() => TableLayoutTests.Pdf(html, Options))!.Code, Is.EqualTo("FPDF1201"));
}
