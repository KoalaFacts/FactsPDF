using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Atomic inline boxes (display:inline-block, inline-flex and inline-grid), pinned to the Chrome 158
/// reference pack of wave C6 (ib-* and inline-flex* cases): the box sits in its line like an inline
/// image, its automatic width is shrink-to-fit, an inline-block's baseline is its last line box's (its
/// bottom margin edge when it has none), an inline-flex box's is its first item's, its vertical margins
/// grow the line, its content's margins stay inside it, and the decorations of the text around it do not
/// reach its content. The fixture font has 600-unit A and B, 300-unit spaces and an 800/-200
/// ascent and descent: at 10pt a line is 14px (10.5pt) with an 11px (8.25pt) ascent, so every number
/// below is exact arithmetic.
/// </summary>
[TestFixture]
public sealed class InlineBlockTests
{
    private static readonly PdfFont Font = PdfFont.FromBytes(FontFixture.Create());
    private static readonly PdfOptions Page = new()
    {
        PageWidth = 300, PageHeight = 400, Margin = 20, FontSize = 10, Fonts = [Font],
    };
    private const string Reset = "<style>body{margin:0}p{margin:0}</style>";
    private const string Ib = "display:inline-block";
    private const double Line = 10.5, Ascent = 8.25;

    private static List<LayoutPage> Layout(string html, PdfOptions? options = null)
    {
        options ??= Page;
        return TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, options, default), options, default);
    }

    private static PlacedText[] Runs(LayoutPage page) => page.Runs.OrderBy(r => -r.Baseline).ThenBy(r => r.X).ToArray();

    private static PlacedImage[] Paint(LayoutPage page) => page.Images.Where(i => i.Image is null && i.Decoration is not null).ToArray();

    // The baseline of a line whose top is `top` points below the page top and whose ascent is `ascent`.
    private static double Baseline(double top, double ascent = Ascent) => 400 - (top + ascent);

    private static void Reject(string html, string code)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Reset + html, output, Page))!;
        Assert.That(error.Code, Is.EqualTo(code), error.Message);
        Assert.That(output.Length, Is.Zero);
    }

    [Test]
    public void AnInlineBlockSitsInTheLineAfterTheTextBeforeIt()
    {
        // ib-basic: the box starts after "Ab " at the line top, one line box tall, on the shared baseline.
        var page = Layout($"<p>A <span style='{Ib};background:#ff0'>B</span> A</p>")[0];
        var runs = Runs(page);
        // The spaces travel with the text: "A " and " A" (which starts right after the box).
        Assert.That(runs.Select(r => r.Text), Is.EqualTo(new[] { "A ", "B", " A" }));
        Assert.That(runs.Select(r => r.X), Is.EqualTo(new[] { 20d, 29, 35 }).Within(1e-9));
        Assert.That(runs.Select(r => r.Baseline), Has.All.EqualTo(Baseline(20)).Within(1e-9));
        var box = Paint(page).Single();
        Assert.That((box.X, box.Top, box.Width, box.Height), Is.EqualTo((29d, 20d, 6d, Line)));
    }

    [Test]
    public void WidthHeightPaddingBorderAndMarginsSizeTheBoxAndItsLine()
    {
        // ib-sized: margin 6 | border 1.5 | padding 3 | width 30 | padding 3 | border 1.5 | margin 6.
        var page = Layout($"<p>A <span style='{Ib};width:30pt;height:15pt;padding:3pt;border:1.5pt solid #00f;margin:0 6pt;background:#ff0'>B</span> A</p>")[0];
        var runs = Runs(page);
        Assert.That(runs.Select(r => r.X), Is.EqualTo(new[] { 20d, 39.5, 80 }).Within(1e-9));
        // The box's baseline is its line's: border, padding and the 8.25pt ascent below its top.
        Assert.That(runs.Select(r => r.Baseline), Has.All.EqualTo(Baseline(20, 1.5 + 3 + Ascent)).Within(1e-9));
        var box = Paint(page).Single();
        Assert.That((box.X, box.Top, box.Width, box.Height), Is.EqualTo((35d, 20d, 39d, 24d)));
    }

    [Test]
    public void VerticalMarginsGrowTheLineBox()
    {
        // ib-margin-vertical: the 8pt top margin pushes the line's baseline down, the 5pt bottom margin the next line.
        var page = Layout($"<p>A <span style='{Ib};margin:8pt 0 5pt'>B</span></p><p>W</p>")[0];
        var runs = Runs(page);
        Assert.That(runs[0].Baseline, Is.EqualTo(Baseline(20, 8 + Ascent)).Within(1e-9));
        Assert.That(runs[^1].Text, Is.EqualTo("W"));
        Assert.That(runs[^1].Baseline, Is.EqualTo(Baseline(20 + 8 + Line + 5)).Within(1e-9));
    }

    [Test]
    public void TheBaselineIsTheLastLineBoxs()
    {
        // ib-baseline-lines: "Three" shares the baseline of the text around the box.
        var page = Layout($"<p>A <span style='{Ib}'>B<br>B<br>B</span> A</p><p>W</p>")[0];
        var runs = Runs(page);
        Assert.That(runs.Select(r => r.Baseline).Distinct().Count(), Is.EqualTo(4));
        var last = Baseline(20, 2 * Line + Ascent);
        Assert.That(runs.Where(r => r.Text.Trim() == "A").Select(r => r.Baseline), Has.All.EqualTo(last).Within(1e-9));
        Assert.That(runs.Single(r => r.Text == "W").Baseline, Is.EqualTo(Baseline(20 + 3 * Line)).Within(1e-9));
    }

    [Test]
    public void ABoxWithoutALineBoxStandsOnItsBottomMarginEdge()
    {
        // ib-baseline-empty: the border box ends 4pt (its bottom margin) above the baseline.
        var page = Layout($"<p>A <span style='{Ib};width:20pt;height:15pt;margin-bottom:4pt;background:#ff0'></span> A</p>")[0];
        Assert.That(Runs(page).Select(r => r.Baseline), Has.All.EqualTo(Baseline(20, 19)).Within(1e-9));
        var box = Paint(page).Single();
        Assert.That((box.Top, box.Height), Is.EqualTo((20d, 15d)));
    }

    [Test]
    public void TheLastLineBoxOfANestedBlockGivesTheBaseline()
    {
        // ib-baseline-block-child: the baseline is the nested block's line, not the box bottom (padding below it).
        // A div wraps the line: a div start tag closes an open p (HTML parsing), which would end the p before the box's content.
        var page = Layout($"<div>A <span style='{Ib}'><div>B</div><div style='padding-bottom:6pt'>B</div></span> A</div>")[0];
        var runs = Runs(page);
        Assert.That(runs.Where(r => r.Text.Trim() == "A").Select(r => r.Baseline), Has.All.EqualTo(Baseline(20, Line + Ascent)).Within(1e-9));
    }

    [Test]
    public void MiddleCentresTheBoxOnHalfTheParentXHeight()
    {
        // ib-va-middle: (21 + 5) / 2 = 13pt of the two-line box stands above the baseline.
        var page = Layout($"<p>A <span style='{Ib};vertical-align:middle'>B<br>B</span> A</p>")[0];
        var runs = Runs(page);
        Assert.That(runs.Single(r => r.Text.Trim() == "A" && r.X < 25).Baseline, Is.EqualTo(Baseline(20, 13)).Within(1e-9));
        Assert.That(runs.First(r => r.Text == "B").Baseline, Is.EqualTo(Baseline(20)).Within(1e-9));
    }

    [Test]
    public void TopAndBottomAlignTheBoxToTheLineBox()
    {
        // ib-va-top / ib-va-bottom: a two-line box beside one line: top keeps the text's baseline at the
        // first line, bottom puts it on the box's last line.
        var top = Runs(Layout($"<p>A <span style='{Ib};vertical-align:top'>B<br>B</span></p>")[0]);
        Assert.That(top.Single(r => r.Text.Trim() == "A").Baseline, Is.EqualTo(Baseline(20)).Within(1e-9));
        var bottom = Runs(Layout($"<p>A <span style='{Ib};vertical-align:bottom'>B<br>B</span></p>")[0]);
        Assert.That(bottom.Single(r => r.Text.Trim() == "A").Baseline, Is.EqualTo(Baseline(20, Line + Ascent)).Within(1e-9));
    }

    [Test]
    public void LengthsRaiseAndLowerTheBoxBaseline()
    {
        // ib-va-length: 6pt up.
        var runs = Runs(Layout($"<p>A <span style='{Ib};vertical-align:6pt'>B</span></p>")[0]);
        var a = runs.Single(r => r.Text.Trim() == "A");
        var b = runs.Single(r => r.Text == "B");
        Assert.That(b.Baseline - a.Baseline, Is.EqualTo(6).Within(1e-9));
    }

    [Test]
    public void SubAndSuperShiftTheBoxAsTheyShiftText()
    {
        // ib-va-sub-super: Blink lowers by a fifth and raises by a third of the parent size plus a pixel,
        // in 1/64 px: 10pt is 853/64 px, so sub is (170 + 64) / 64 px and super (284 + 64) / 64 px.
        var sub = Runs(Layout($"<p>A <span style='{Ib};vertical-align:sub'>B</span></p>")[0]);
        Assert.That(sub.Single(r => r.Text.Trim() == "A").Baseline - sub.Single(r => r.Text == "B").Baseline,
            Is.EqualTo(234d / 64 * 0.75).Within(1e-9));
        var super = Runs(Layout($"<p>A <span style='{Ib};vertical-align:super'>B</span></p>")[0]);
        Assert.That(super.Single(r => r.Text == "B").Baseline - super.Single(r => r.Text.Trim() == "A").Baseline,
            Is.EqualTo(348d / 64 * 0.75).Within(1e-9));
    }

    [Test]
    public void ContentMarginsStayInsideTheBox()
    {
        // ib-block-children: the box is a block formatting context, so its blocks' margins never collapse
        // through its edges, with or without padding. A div wraps the line (a div start tag would close a p).
        var padded = Layout($"<div>A <span style='{Ib};padding:3pt;background:#ff0'><div style='margin:6pt 0'>B</div></span> A</div>")[0];
        Assert.That(Paint(padded).Single().Height, Is.EqualTo(3 + 6 + Line + 6 + 3).Within(1e-9));
        Assert.That(Runs(padded).Select(r => r.Baseline), Has.All.EqualTo(Baseline(20, 3 + 6 + Ascent)).Within(1e-9));
        var bare = Layout($"<div>A <span style='{Ib};background:#ff0'><div style='margin:6pt 0'>B</div></span> A</div>")[0];
        Assert.That(Paint(bare).Single().Height, Is.EqualTo(6 + Line + 6).Within(1e-9));
        Assert.That(Runs(bare).Select(r => r.Baseline), Has.All.EqualTo(Baseline(20, 6 + Ascent)).Within(1e-9));
    }

    [Test]
    public void AnAutomaticWidthShrinksToTheAvailableWidth()
    {
        // ib-shrink-to-fit: wider max-content than the 100pt line: the box is 100pt wide, on its own line.
        var page = Layout($"<div style='width:100pt'>A <span style='{Ib};background:#ff0'>BBBB BBBB BBBB BBBB BBBB</span></div>")[0];
        var box = Paint(page).Single();
        Assert.That((box.X, box.Top, box.Width, box.Height), Is.EqualTo((20d, 20 + Line, 100d, 2 * Line)));
    }

    [Test]
    public void AnAutomaticWidthNeverShrinksBelowTheMinContent()
    {
        // ib-shrink-min-content: the longest word (24pt) is wider than the 20pt line.
        var page = Layout($"<div style='width:20pt'>A <span style='{Ib};background:#ff0'>BBBB BBBB</span></div>")[0];
        Assert.That(Paint(page).Single().Width, Is.EqualTo(24).Within(1e-9));
    }

    [Test]
    public void ABoxWiderThanTheLineStandsAloneAndOverflows()
    {
        // ib-wider-than-line: the 150pt box takes line 2 by itself and the text after it line 3.
        var page = Layout($"<div style='width:100pt'>A <span style='{Ib};width:150pt;background:#ff0'>B</span> A</div>")[0];
        var box = Paint(page).Single();
        Assert.That((box.X, box.Top, box.Width), Is.EqualTo((20d, 20 + Line, 150d)));
        Assert.That(Runs(page)[^1].Baseline, Is.EqualTo(Baseline(20 + 2 * Line)).Within(1e-9));
    }

    [Test]
    public void PercentagesResolveAgainstTheContainingBlock()
    {
        // ib-percent: 50% of 200pt plus 5% padding on both sides.
        var page = Layout($"<div style='width:200pt'>A <span style='{Ib};width:50%;padding:0 5%;background:#ff0'>B</span></div>")[0];
        Assert.That(Paint(page).Single().Width, Is.EqualTo(120).Within(1e-9));
    }

    [Test]
    public void BorderBoxSizingIncludesPaddingAndBorders()
    {
        // ib-border-box: the border box is exactly 60 by 30.
        var page = Layout($"<p>A <span style='{Ib};box-sizing:border-box;width:60pt;height:30pt;padding:4.5pt;border:1.5pt solid #00f;background:#ff0'>B</span></p>")[0];
        var box = Paint(page).Single();
        Assert.That((box.Width, box.Height), Is.EqualTo((60d, 30d)));
    }

    [Test]
    public void DecorationsOfTheTextAroundDoNotReachTheBoxContent()
    {
        // ib-underline: the u's underline skips the inline-block; one declared inside it still draws.
        var runs = Runs(Layout($"<p><u>A <span style='{Ib}'>B</span> A <span style='{Ib};text-decoration:underline'>B</span></u></p>")[0]);
        Assert.That(runs.Where(r => r.Text.Trim() == "A").Select(r => r.Style.Decoration), Has.All.EqualTo(TextDecoration.Underline));
        var boxes = runs.Where(r => r.Text == "B").ToArray();
        Assert.That(boxes[0].Style.Decoration, Is.EqualTo(TextDecoration.None));
        Assert.That(boxes[1].Style.Decoration, Is.EqualTo(TextDecoration.Underline));
    }

    [Test]
    public void ALinkAroundTheBoxLinksItsText()
    {
        var runs = Runs(Layout($"<p>A <a href='https://example.com/'><span style='{Ib}'>B<br>B</span></a> A</p>")[0]);
        Assert.That(runs.Where(r => r.Text == "B").Select(r => r.Style.LinkUri), Has.All.EqualTo("https://example.com/"));
    }

    [Test]
    public void ReportPanelsAndCustomElementsBecomeAtomicInlineBoxes()
    {
        // ib-div-row and ib-custom-element: three divs side by side, separated by the collapsed spaces.
        var page = Layout($"<div><div style='{Ib};width:50pt'>A</div> <div style='{Ib};width:50pt'>B</div> <x-card style='{Ib};width:50pt'>A</x-card></div>")[0];
        var text = Runs(page).Where(r => r.Text.Trim().Length > 0).ToArray();
        Assert.That(text.Select(r => r.X), Is.EqualTo(new[] { 20d, 73, 126 }).Within(1e-9));
        Assert.That(text.Select(r => r.Baseline), Has.All.EqualTo(Baseline(20)).Within(1e-9));
    }

    [Test]
    public void AnInlineBlockInsideAnInlineBackgroundPaintsAboveIt()
    {
        // ib-in-span-bg: the span's fragment is painted first, the inline-block's box after it.
        var page = Layout($"<p><span style='background:#00f'>A <span style='{Ib};background:#ff0'>B</span> A</span></p>")[0];
        var paint = Paint(page);
        Assert.That(paint, Has.Length.EqualTo(2));
        Assert.That(paint[0].Decoration!.Style.BackgroundColor, Is.EqualTo(new Rgb(0, 0, 1)));
        Assert.That(paint[1].Decoration!.Style.BackgroundColor, Is.EqualTo(new Rgb(1, 1, 0)));
    }

    [Test]
    public void NestedInlineBlocksAlignOnTheInnerLastLine()
    {
        // ib-nested: the inner box's last line is the outer box's last line, which the outer line aligns to.
        var runs = Runs(Layout($"<p>A <span style='{Ib}'>A <span style='{Ib}'>B<br>B</span> A</span> A</p>")[0]);
        var last = Baseline(20, Line + Ascent);
        Assert.That(runs.Where(r => r.Text.Trim() == "A").Select(r => r.Baseline), Has.All.EqualTo(last).Within(1e-9));
    }

    [Test]
    public void AListInsideAnInlineBlockKeepsItsMarker()
    {
        var page = Layout($"<p>A <span style='{Ib}'><ul style='margin:0'><li>B</li></ul></span></p>")[0];
        Assert.That(page.Discs, Has.Count.EqualTo(1));
    }

    [Test]
    public void AnInlineBlockInATableCellIsPlaced()
    {
        var page = Layout($"<table><tr><td>A <span style='{Ib};background:#ff0'>B</span></td></tr></table>")[0];
        Assert.That(page.Runs.Select(r => r.Text), Has.Member("B"));
        Assert.That(Paint(page), Has.Length.EqualTo(1));
    }

    [Test]
    public void InlineFlexTakesItsFirstItemsBaseline()
    {
        // inline-flex and inline-flex-column: the first item's baseline, not the last.
        var row = Runs(Layout("<p>A <span style='display:inline-flex'><span>B</span><span style='font-size:20pt'>B</span></span> A</p>")[0]);
        Assert.That(row.First(r => r.Text == "B").Baseline, Is.EqualTo(row.First(r => r.Text.Trim() == "A").Baseline).Within(1e-9));
        var column = Runs(Layout("<p>A <span style='display:inline-flex;flex-direction:column'><span>B</span><span>B</span></span> A</p>")[0]);
        Assert.That(column.First(r => r.Text == "B").Baseline, Is.EqualTo(column.First(r => r.Text.Trim() == "A").Baseline).Within(1e-9));
        // inline-flex-empty: without items the bottom margin edge stands on the baseline.
        var empty = Layout("<p>A <span style='display:inline-flex;width:20pt;height:15pt;background:#ff0'></span></p>")[0];
        Assert.That(Runs(empty).Single().Baseline, Is.EqualTo(Baseline(20, 15)).Within(1e-9));
    }

    [Test]
    public void InlineFlexTakesTheBaselineOfItsFirstBaselineAlignedItem()
    {
        const string open = "<div>A <div style='display:inline-flex;height:40pt'>";
        // The second item is baseline aligned and the first is not: the box stands on the second's baseline.
        var aligned = Runs(Layout(open + "<div style='align-self:flex-end'>B</div><div style='align-self:baseline;font-size:20pt'>W</div></div></div>")[0]);
        Assert.That(aligned.First(r => r.Text == "W").Baseline, Is.EqualTo(aligned.First(r => r.Text.Trim() == "A").Baseline).Within(1e-9));
        // No item is baseline aligned: the first item's baseline, although the second item's text is higher.
        var first = Runs(Layout(open + "<div style='align-self:flex-end'>B</div><div style='align-self:flex-start'>W</div></div></div>")[0]);
        Assert.That(first.First(r => r.Text == "B").Baseline, Is.EqualTo(first.First(r => r.Text.Trim() == "A").Baseline).Within(1e-9));
        Assert.That(first.First(r => r.Text == "W").Baseline, Is.GreaterThan(first.First(r => r.Text == "B").Baseline));
        // A first item without text gives the bottom of its border box, 15pt below the top of the box;
        // the text of the second item starts at that top, one ascent below it.
        var empty = Runs(Layout(open + "<div style='align-self:flex-start;width:5pt;height:15pt'></div><div style='align-self:flex-start'>B</div></div></div>")[0]);
        Assert.That(empty.First(r => r.Text == "B").Baseline - empty.First(r => r.Text.Trim() == "A").Baseline, Is.EqualTo(15 - Ascent).Within(1e-9));
    }

    [Test]
    public void InlineFlexCountsHiddenTextAndTheLineAtTheCrossStart()
    {
        // A first item whose text is hidden still gives the baseline (its text leaves no run).
        const string open = "<div>A <div style='display:inline-flex;flex-direction:column'>";
        var hidden = Runs(Layout(open + "<div style='visibility:hidden'>W</div><div>B</div></div></div>")[0]);
        var shown = Runs(Layout(open + "<div>W</div><div>B</div></div></div>")[0]);
        Assert.That(hidden.First(r => r.Text == "B").Baseline, Is.EqualTo(shown.First(r => r.Text == "B").Baseline).Within(1e-9));
        Assert.That(hidden.First(r => r.Text.Trim() == "A").Baseline, Is.EqualTo(shown.First(r => r.Text.Trim() == "A").Baseline).Within(1e-9));
        // wrap-reverse puts the last line at the cross start, and that line gives the baseline: the
        // second item, alone on the top line, stands on the baseline of the text around the box.
        var reversed = Runs(Layout("<div>A <div style='display:inline-flex;flex-wrap:wrap-reverse;width:10pt'>" +
            "<div style='width:10pt'>B</div><div style='width:10pt;font-size:20pt'>W</div></div></div>")[0]);
        Assert.That(reversed.First(r => r.Text == "W").Baseline, Is.EqualTo(reversed.First(r => r.Text.Trim() == "A").Baseline).Within(1e-9));
    }

    [Test]
    public void InlineGridTakesItsFirstRowsBaseline()
    {
        var runs = Runs(Layout("<p>A <span style='display:inline-grid;grid-template-columns:20pt 20pt'><span>B</span><span>B</span><span>W</span><span>W</span></span></p>")[0]);
        Assert.That(runs.First(r => r.Text == "B").Baseline, Is.EqualTo(runs.First(r => r.Text.Trim() == "A").Baseline).Within(1e-9));
    }

    [TestCase("opacity:0.5")]
    [TestCase("translate:8pt 4pt")]
    [TestCase("scale:1.08")]
    [TestCase("opacity:0.5;translate:8pt 4pt;scale:1.08")]
    public void OpacityAndTransformsOnTheAtomicBoxPaintOnTheOuterPage(string declaration)
    {
        var html = $"<p>A <span style='{Ib};width:40pt;height:16pt;padding:2pt;background:#eef;{declaration}'>B</span> B</p>";
        var page = Layout(html)[0];
        var effect = page.Effects.Single();
        Assert.That(effect.SourceOffset, Is.GreaterThan(0));
        Assert.That(effect.RunStart, Is.LessThan(effect.RunEnd));
        Assert.That(effect.ImageStart, Is.LessThan(effect.ImageEnd));
        if (declaration.Contains("opacity")) Assert.That(effect.Alpha, Is.EqualTo(128));
        else Assert.That(effect.Alpha, Is.EqualTo(255));
        if (declaration.Contains("translate") || declaration.Contains("scale")) Assert.That(effect.Transform, Is.Not.Null);
        else Assert.That(effect.Transform, Is.Null);
        using var output = new MemoryStream();
        PdfConverter.Convert(Reset + html, output, Page);
        Assert.That(output.Length, Is.GreaterThan(0));
    }

    [Test]
    public void AnInlineBlockChildOfAFlexContainerIsABlockifiedItem()
        => Assert.DoesNotThrow(() => Layout($"<div style='display:flex'><span style='{Ib};padding:2pt'>B</span><div style='{Ib}'>A</div></div>"));

    [TestCase("<p>A <span style='display:inline-block;overflow:hidden'>B</span></p>", "FPDF1201")]
    [TestCase("<p>A <span style='display:inline-block;position:relative;top:2pt'>B</span></p>", "FPDF1201")]
    [TestCase("<table><tr><td>A <span style='display:inline-block'><ul><li>B</li></ul></span></td></tr></table>", "FPDF1201")]
    [TestCase("<table><tr><td>A <span style='display:inline-block;width:50%'>B</span></td></tr></table>", "FPDF1302")]
    [TestCase("<p style='display:inline-block'>A</p>", "FPDF1202")]
    [TestCase("<ul><li style='display:inline-block'>A</li></ul>", "FPDF1202")]
    [TestCase("<style>.x{display:inline-block}</style><ul><li class='x'>A</li></ul>", "FPDF1202")]
    [TestCase("<style>span{--d:inline-block;display:var(--d)}</style><p>A<span>B</span></p>", "FPDF1202")]
    [TestCase("<table><tr><td><span style='display:inline-flex'>A</span></td></tr></table>", "FPDF1201")]
    public void WhatTheLineCannotPlaceFailsExplicitly(string html, string code) => Reject(html, code);

    [Test]
    public void InlineBlockEndingWithAnImageOnlyLineAlignsOnThatLineBoxBaseline()
    {
        var options = Page with
        {
            Images = new Dictionary<string, PdfImage> { ["pic"] = PdfImage.FromBytes(JpegResourceTests.Bytes("rgb-420")) },
        };
        var page = Layout($"<p>A <span style='{Ib}'>B<br><img src='pic' style='width:20pt;height:20pt'></span> A</p>", options)[0];
        var runs = Runs(page);
        var aRuns = runs.Where(r => r.Text.Trim() == "A").ToArray();
        var bRun = runs.Single(r => r.Text == "B");
        Assert.That(aRuns, Has.Length.EqualTo(2));
        Assert.That(aRuns.Select(r => r.Baseline), Has.All.EqualTo(Baseline(20, Line + 20)).Within(1e-9));
        Assert.That(bRun.Baseline - aRuns[0].Baseline, Is.EqualTo(Line + 20 - Ascent).Within(1e-9));
    }

    [Test]
    public void VerticalAlignOnAChildSpanDoesNotSkewInlineBlockBaseline()
    {
        var page = Layout($"<p>A <span style='{Ib}'><span style='vertical-align:6pt'>B</span></span> A</p>")[0];
        var runs = Runs(page);
        Assert.That(runs.Where(r => r.Text.Trim() == "A").Select(r => r.Baseline), Has.All.EqualTo(Baseline(20, Ascent + 6)).Within(1e-9));
        Assert.That(runs.Single(r => r.Text == "B").Baseline, Is.EqualTo(Baseline(20)).Within(1e-9));
    }
}
