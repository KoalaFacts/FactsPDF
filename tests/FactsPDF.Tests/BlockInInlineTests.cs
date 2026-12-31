using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// Blocks inside inline elements (CSS 2.1 section 9.2.1.1), pinned to the Chrome 158 reference pack of
/// wave C6 (bii-* cases): the inline box is broken around the block, the part before it keeps only the
/// start edge and the part after it only the end edge, an empty part makes a line box only when its edge
/// takes room (CSS 2.1 section 9.4.2) and otherwise lets the block's margins collapse through it, and the
/// block inherits the inline's text style, link and decorations. The fixture font has 600-unit A and B,
/// 300-unit spaces and lines of 10.5pt with an 8.25pt ascent at 10pt.
/// </summary>
[TestFixture]
public sealed class BlockInInlineTests
{
    private static readonly PdfFont Font = PdfFont.FromBytes(FontFixture.Create());
    private static readonly PdfOptions Page = new()
    {
        PageWidth = 300, PageHeight = 400, Margin = 20, FontSize = 10, Fonts = [Font],
    };
    private const string Reset = "<style>body{margin:0}p{margin:0}</style>";
    private const string Edges = "border:1.5pt solid #00f;padding:0 3pt";
    private const double Line = 10.5, Ascent = 8.25;
    private static readonly string Picture = "<img alt='' style='display:block;width:40pt;height:30pt;margin:0 auto' src='data:image/png;base64,"
        + Convert.ToBase64String(PngFixture.Image([0, 255, 0, 0, 255, 0, 0, 255, 255])) + "'>";

    private static List<LayoutPage> Layout(string html)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, Page, default), Page, default);

    // Untagged: these comparisons are about layout and paint, and a tagged PDF's structure tree records the
    // element nesting (a div inside a div) that the flatter oracle lacks.
    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Reset + html, output, Page with { Tagged = false });
        return output.ToArray();
    }

    private static PlacedText[] Runs(LayoutPage page) => page.Runs.OrderBy(r => -r.Baseline).ThenBy(r => r.X).ToArray();

    private static PaintedBox[] Fragments(LayoutPage page)
        => page.Images.Where(i => i.Image is null && i.Decoration is not null)
            .Select(i => i.Decoration! with { X = i.X + i.Decoration!.X, Top = i.Top + i.Decoration.Top }).ToArray();

    // The baseline of the line whose top is `top` points below the page top.
    private static double Baseline(double top) => 400 - (top + Ascent);

    private static void Reject(string html, string code)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Reset + html, output, Page))!;
        Assert.That(error.Code, Is.EqualTo(code), error.Message);
        Assert.That(output.Length, Is.Zero);
    }

    [Test]
    public void TheInlineIsBrokenAroundTheBlock()
    {
        // bii-basic: A | B | A on three lines; the first part has the left edge only, the last the right edge only,
        // and no part of the span paints behind the block.
        var page = Layout($"<div><span style='background:#ff0;{Edges}'>A<div>B</div>A</span></div>")[0];
        var runs = Runs(page);
        Assert.That(runs.Select(r => r.Text), Is.EqualTo(new[] { "A", "B", "A" }));
        Assert.That(runs.Select(r => r.X), Is.EqualTo(new[] { 20 + 1.5 + 3, 20, 20 }).Within(1e-9));
        Assert.That(runs.Select(r => r.Baseline), Is.EqualTo(new[] { Baseline(20), Baseline(20 + Line), Baseline(20 + 2 * Line) }).Within(1e-9));
        var parts = Fragments(page);
        Assert.That(parts, Has.Length.EqualTo(2));
        Assert.That((parts[0].X, parts[0].Width, parts[0].OmitLeftEdge, parts[0].OmitRightEdge), Is.EqualTo((20d, 1.5 + 3 + 6, false, true)));
        Assert.That((parts[1].X, parts[1].Width, parts[1].OmitLeftEdge, parts[1].OmitRightEdge), Is.EqualTo((20d, 6 + 3 + 1.5, true, false)));
    }

    [Test]
    public void HorizontalMarginsBelongToTheFirstAndLastPartsOnly()
    {
        // bii-horizontal-edges: the 10pt margins and 8pt padding move the first text and the text after the span.
        var runs = Runs(Layout("<div><span style='border:1.5pt solid #00f;padding:0 8pt;margin:0 10pt'>A<div>B</div>A</span> B</div>")[0]);
        Assert.That(runs[0].X, Is.EqualTo(20 + 10 + 1.5 + 8).Within(1e-9));
        Assert.That(runs[1].X, Is.EqualTo(20).Within(1e-9));
        Assert.That(runs[2].X, Is.EqualTo(20).Within(1e-9));
        // " B" starts with its space, after the span's end edge.
        Assert.That(runs[3].X, Is.EqualTo(20 + 6 + 8 + 1.5 + 10).Within(1e-9));
    }

    [Test]
    public void AnEmptyPartWithAHorizontalEdgeMakesALine()
    {
        // bii-empty-before / bii-empty-after / bii-empty-both: the 4.5pt edge part takes a line of its own.
        var before = Layout($"<div><span style='{Edges}'><div>B</div>A</span></div>")[0];
        Assert.That(Runs(before).Select(r => r.Baseline), Is.EqualTo(new[] { Baseline(20 + Line), Baseline(20 + 2 * Line) }).Within(1e-9));
        Assert.That(Fragments(before).Select(f => (f.Width, f.OmitLeftEdge, f.OmitRightEdge)),
            Is.EqualTo(new[] { (4.5, false, true), (6 + 4.5, true, false) }));
        var after = Layout($"<div><span style='{Edges}'>A<div>B</div></span></div><div>A</div>")[0];
        Assert.That(Runs(after)[^1].Baseline, Is.EqualTo(Baseline(20 + 3 * Line)).Within(1e-9));
        Assert.That(Fragments(after).Select(f => (f.Width, f.OmitLeftEdge, f.OmitRightEdge)),
            Is.EqualTo(new[] { (4.5 + 6, false, true), (4.5, true, false) }));
        var both = Layout($"<div><span style='{Edges}'><div>B</div></span></div>")[0];
        Assert.That(Runs(both).Single().Baseline, Is.EqualTo(Baseline(20 + Line)).Within(1e-9));
        Assert.That(Fragments(both), Has.Length.EqualTo(2));
    }

    [Test]
    public void AnEmptyPartWithoutAHorizontalEdgeMakesNoLine()
    {
        // bii-empty-vertical-only and bii-empty-bg-only: vertical edges or a background alone add no line.
        var vertical = Layout("<div><span style='border-top:1.5pt solid #00f;border-bottom:1.5pt solid #00f;padding:3pt 0'><div>B</div></span></div>")[0];
        Assert.That(Runs(vertical).Single().Baseline, Is.EqualTo(Baseline(20)).Within(1e-9));
        Assert.That(Fragments(vertical), Is.Empty);
        Assert.That(Pdf("<div>A</div><div><span style='background:#ff0'> <div>B</div> </span></div><div>A</div>"),
            Is.EqualTo(Pdf("<div>A</div><div>B</div><div>A</div>")));
    }

    [Test]
    public void ConsecutiveBlocksAddNoLineBetweenThem()
    {
        // bii-two-blocks and bii-whitespace-between: A, B, B, A on four lines.
        foreach (var html in new[] { "<div><span style='border:1.5pt solid #00f'>A<div>B</div><div>B</div>A</span></div>",
                     "<div><span style='border:1.5pt solid #00f'>A <div>B</div> <div>B</div> A</span></div>" })
        {
            var runs = Runs(Layout(html)[0]);
            Assert.That(runs.Select(r => r.Baseline), Is.EqualTo(Enumerable.Range(0, 4).Select(i => Baseline(20 + i * Line))).Within(1e-9), html);
        }
    }

    [Test]
    public void TheFirstPartWrapsWithItsEdgeOnItsFirstLineOnly()
    {
        // bii-wrap-before: two lines before the block; only the first has the left edge and neither the right.
        var page = Layout($"<div style='width:60pt'><span style='{Edges}'>AAAA BBBB AAAA BBBB<div>W</div>A</span></div>")[0];
        var parts = Fragments(page);
        Assert.That(parts.Select(p => (p.OmitLeftEdge, p.OmitRightEdge)).ToArray(),
            Is.EqualTo(new[] { (false, true), (true, true), (true, false) }));
    }

    [Test]
    public void BlockMarginsCollapseThroughEmptyAnonymousParts()
    {
        // bii-margins-collapse: the p's 20pt margins collapse with the 10pt and 15pt ones beside the span.
        var runs = Runs(Layout("<div style='margin-bottom:10pt'>A</div><span><p style='margin:20pt 0'>B</p></span><div style='margin-top:15pt'>A</div>")[0]);
        Assert.That(runs.Select(r => r.Baseline), Is.EqualTo(new[] { Baseline(20), Baseline(20 + Line + 20), Baseline(20 + 2 * Line + 40) }).Within(1e-9));
    }

    [Test]
    public void EmptyPartsWithEdgesStopTheCollapsing()
    {
        // bii-margins-collapse-edges: each 3pt-padded empty part is a line box between the margins.
        var runs = Runs(Layout("<div style='margin-bottom:10pt'>A</div><span style='padding:0 3pt'><p style='margin:20pt 0'>B</p></span><div style='margin-top:15pt'>A</div>")[0]);
        var p = 20 + Line + 10 + Line + 20;
        Assert.That(runs.Select(r => r.Baseline), Is.EqualTo(new[] { Baseline(20), Baseline(p), Baseline(p + Line + 20 + Line + 15) }).Within(1e-9));
    }

    [Test]
    public void TheBlockInheritsTheLinkAndTheDecorations()
    {
        // bii-link and bii-underline: the block's text is linked and underlined like the parts around it.
        var link = Runs(Layout("<div><a href='https://example.com/'>A<div>B</div>A</a></div>")[0]);
        Assert.That(link.Select(r => r.Style.LinkUri), Has.All.EqualTo("https://example.com/"));
        var underline = Runs(Layout("<div><u>A<div>B</div>A</u></div>")[0]);
        Assert.That(underline.Select(r => r.Style.Decoration), Has.All.EqualTo(TextDecoration.Underline));
    }

    [Test]
    public void NestedInlinesAreBrokenTogether()
    {
        // bii-nested: both spans end before the block and carry on after it.
        var page = Layout("<div><span style='border:1.5pt solid #00f'>A<span style='border:0.75pt solid #f00'>B<div>W</div>A</span>B</span></div>")[0];
        var parts = Fragments(page);
        Assert.That(parts.Count(p => p.OmitRightEdge && !p.OmitLeftEdge), Is.EqualTo(2), "two first parts end at the block");
        Assert.That(parts.Count(p => p.OmitLeftEdge), Is.EqualTo(2), "two last parts carry on after it");
    }

    [Test]
    public void DisplayBlockMakesAnInlineElementABlock()
    {
        // bii-span-display-block and bii-a-display-block: a block between the lines around it; a link keeps its target.
        var page = Layout("<div>A <span style='display:block;background:#ff0'>B</span> A</div>")[0];
        Assert.That(Runs(page).Select(r => r.Baseline), Is.EqualTo(new[] { Baseline(20), Baseline(20 + Line), Baseline(20 + 2 * Line) }).Within(1e-9));
        var box = page.PaintBoxes.Single();
        Assert.That((box.X, box.Top, box.Width, box.Height), Is.EqualTo((20d, 20 + Line, 260d, Line)));
        var link = Runs(Layout("<div><a href='https://example.com/' style='display:block'>B</a></div>")[0]);
        Assert.That(link.Single().Style.LinkUri, Is.EqualTo("https://example.com/"));
    }

    [Test]
    public void ListsRulesTablesAndBlockImagesSplitInlinesToo()
    {
        Assert.DoesNotThrow(() => Layout("<div><span style='background:#ff0'>A<ul><li>B</li></ul>A</span></div>"));
        Assert.DoesNotThrow(() => Layout("<div><span style='background:#ff0'>A<hr>B</span></div>"));
        Assert.DoesNotThrow(() => Layout("<div><span style='background:#ff0'>A<table><tr><td>B</td></tr></table>A</span></div>"));
        Assert.DoesNotThrow(() => Layout("<div><span>A<svg width='20' height='10' style='display:block'></svg>A</span></div>"));
        Assert.DoesNotThrow(() => Layout("<ul><li><span style='border:1.5pt solid #00f'>A<div>B</div>A</span></li></ul>"));
        Assert.DoesNotThrow(() => Layout("<table><tr><td><span style='background:#ff0'>A<div>B</div>A</span></td></tr></table>"));
    }

    [Test]
    public void ABlockInsideAHiddenInlineIsRemovedWithIt()
        => Assert.That(Pdf("<div><span style='display:none'>A<div>B</div></span>A</div>"), Is.EqualTo(Pdf("<div>A</div>")));

    // The centred picture of rich text editors: the paragraph's text goes on above and below it.
    [Test]
    public void ABlockImageSplitsTheParagraphAroundIt()
    {
        var page = Layout($"<p style='margin:10pt 0'>A {Picture} B</p><p>A</p>")[0];
        var picture = page.Images.Single(image => image.Image is not null);
        Assert.That((picture.X, picture.Top), Is.EqualTo((130d, 30 + Line)));
        Assert.That(Runs(page).Select(r => r.Baseline),
            Is.EqualTo(new[] { Baseline(30), Baseline(30 + Line + 30), Baseline(30 + Line + 30 + Line + 10) }).Within(1e-9));
    }

    // Nothing but the picture: the spaces around it make no line.
    [Test]
    public void AParagraphOfOneBlockImageIsAsTallAsTheImage()
    {
        var page = Layout($"<p style='margin:10pt 0'>\n <a href='https://example.com/'>{Picture}</a> </p><p>A</p>")[0];
        Assert.That(page.Images.Single(image => image.Image is not null).Top, Is.EqualTo(30));
        Assert.That(Runs(page).Single().Baseline, Is.EqualTo(Baseline(30 + 30 + 10)).Within(1e-9));
    }

    // Only the first line of a block is indented, not the text after a block in it. Each text between flex items is a block.
    [TestCase("<div style='text-indent:15pt'>A<div style='text-indent:0'>B</div>A</div>", new[] { 35d, 20, 20 })]
    [TestCase("<p style='text-indent:15pt'>A{0}A</p>", new[] { 35d, 20 })]
    [TestCase("<table><tr><td style='padding:0;text-indent:15pt'>A<div style='text-indent:0'>B</div>A</td></tr></table>", new[] { 16.5d, 1.5, 1.5 })]
    [TestCase("<div style='display:flex;flex-direction:column;text-indent:15pt'>A<div>B</div>A</div>", new[] { 35d, 35, 35 })]
    public void TextAfterABlockIsNotIndented(string html, double[] starts)
    {
        var page = Layout(html.Replace("{0}", Picture))[0];
        var left = html.StartsWith("<table", StringComparison.Ordinal) ? Runs(page).Min(r => r.X) - 1.5 : 0;
        Assert.That(Runs(page).Select(r => r.X - left), Is.EqualTo(starts).Within(1e-9));
    }

    [TestCase("<p style='position:relative'>A{0}</p>")]
    [TestCase("<style>p::first-line{color:red}</style><p>A{0}</p>")]
    [TestCase("<h2>{0}</h2>")]
    public void ABlockImageInOtherParagraphsStillFails(string html) => Reject(html.Replace("{0}", Picture), "FPDF1101");

    [TestCase("<h2>A<div>B</div>A</h2>", "FPDF1101")]
    [TestCase("<pre style='font-size:10pt'>A<div>B</div>A</pre>", "FPDF1101")]
    [TestCase("<h3><span>A<div>B</div></span></h3>", "FPDF1101")]
    [TestCase("<div style='display:flex'><b>A<div>B</div></b></div>", "FPDF1101")]
    [TestCase("<div><span style='position:relative;left:2pt'>A<div>B</div></span></div>", "FPDF1201")]
    public void SplitsThatAreNotImplementedFailExplicitly(string html, string code) => Reject(html, code);
}
