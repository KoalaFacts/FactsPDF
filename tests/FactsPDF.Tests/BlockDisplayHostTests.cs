using NUnit.Framework;

namespace FactsPDF.Tests;

/// <summary>
/// display:block, flex and grid on elements that are not report panels (paragraphs, headings, list items and
/// tables), and blocks inside paragraphs and headings. Each lays out as the same boxes written with div, which
/// is what Chrome 158 prints for them.
/// </summary>
[TestFixture]
public sealed class BlockDisplayHostTests
{
    private static readonly PdfFont Font = PdfFont.FromBytes(FontFixture.Create());
    private static readonly PdfOptions Page = new()
    {
        PageWidth = 300, PageHeight = 400, Margin = 20, FontSize = 10, Fonts = [Font],
    };
    private const string Reset = "<style>body,p,h2,ul,ol{margin:0;padding:0}h2{font-size:10pt;font-weight:400}th{font-weight:400}</style>";

    private static List<LayoutPage> Layout(string html)
        => TextLayout.Layout(HtmlDocumentReader.ReadTree(Reset + html, Page, default), Page, default);

    private static byte[] Pdf(string html)
    {
        using var output = new MemoryStream();
        PdfConverter.Convert(Reset + html, output, Page with { Tagged = false });
        return output.ToArray();
    }

    private static void Reject(string html, string code)
    {
        using var output = new MemoryStream();
        var error = Assert.Throws<FactsPdfException>(() => PdfConverter.Convert(Reset + html, output, Page))!;
        Assert.That(error.Code, Is.EqualTo(code), error.Message);
        Assert.That(output.Length, Is.Zero);
    }

    [TestCase("p", "display:flex;justify-content:space-between")]
    [TestCase("h2", "display:flex;justify-content:space-between")]
    [TestCase("p", "display:grid;grid-template-columns:1fr 2fr")]
    [TestCase("p", "display:flex;flex-wrap:wrap;align-content:flex-end;width:50pt;height:80pt")]
    public void AParagraphLaysItsItemsOutLikeADiv(string tag, string style)
    {
        const string Items = "<span style='width:40pt'>A</span><span style='width:40pt'>B</span>";
        Assert.That(Pdf($"<{tag} style='{style}'>{Items}</{tag}><div>A</div>"), Is.EqualTo(Pdf($"<div style='{style}'>{Items}</div><div>A</div>")));
    }

    [TestCase("p")]
    [TestCase("h2")]
    public void ABlockInAParagraphStandsOnLinesOfItsOwn(string tag)
        => Assert.That(Pdf($"<{tag} style='padding:3pt;background:red'>A<span style='display:block'>B</span>A</{tag}><div>B</div>"),
            Is.EqualTo(Pdf("<div style='padding:3pt;background:red'><div>A</div><div>B</div><div>A</div></div><div>B</div>")));

    // The paragraph's own margins, offset and page breaks belong to the box around its blocks.
    [TestCase("margin:7pt 0 9pt")]
    [TestCase("position:relative;left:2pt")]
    [TestCase("break-before:page")]
    [TestCase("column-count:2;break-before:page", false)]
    public void TheParagraphsBoxStyleStaysOnItsBox(string style, bool block = true)
    {
        var (inner, blocks) = block ? ("A<span style='display:block'>B</span>A", "<div>A</div><div>B</div><div>A</div>") : ("A", "A");
        Assert.That(Pdf($"<div>B</div><p style='{style}'>{inner}</p><div>B</div>"),
            Is.EqualTo(Pdf($"<div>B</div><div style='{style}'>{blocks}</div><div>B</div>")));
    }

    [Test]
    public void ABlockListItemHasNoMarker()
    {
        Assert.That(Layout("<ul><li style='display:block'>A</li></ul>")[0].Discs, Is.Empty);
        Assert.That(Layout("<ul><li style='display:block'>A</li><li>B</li></ul>")[0].Discs, Has.Count.EqualTo(1));
    }

    [Test]
    public void ABlockTableLaysItsPartsOutAsBlocks()
    {
        const string Rules = "<style>table,tbody,tr{display:block}thead{display:none}td{display:flex;justify-content:space-between;padding:0}"
            + "td::before{content:attr(data-label)}</style>";
        Assert.That(Pdf(Rules + "<table><thead><tr><th>B</th></tr></thead><tbody><tr><td data-label='A'>B</td><td data-label='B'>A</td></tr></tbody><tfoot></tfoot></table>"),
            Is.EqualTo(Pdf("<div style='display:flex;justify-content:space-between'><span>A</span><span>B</span></div>"
                + "<div style='display:flex;justify-content:space-between'><span>B</span><span>A</span></div>")));
    }

    // Any display rule that can reach a div (here .x) makes the reader look at the display of every div; the cells
    // of a block table are read as divs and must keep the decision made for them.
    [Test]
    public void AnUnrelatedDisplayRuleLeavesABlockTableAlone()
    {
        const string Table = "<style>table,tbody,tr{display:block}td{display:flex}</style><table><tbody><tr><td>A</td></tr></tbody></table>";
        Assert.That(Pdf("<style>.x{display:flex}</style>" + Table), Is.EqualTo(Pdf(Table)));
    }

    // Chrome counts every border box in the width a page is shrunk to, painted or not.
    [Test]
    public void AnUnpaintedFlexItemWiderThanThePageShrinksItLikeAPaintedOne()
    {
        static double[] Places(string paint) => [.. Layouts(paint).Select(run => run.X)];
        static IEnumerable<PlacedText> Layouts(string paint)
            => Layout($"<div style='display:flex'><div style='flex:none;width:300pt{paint}'>A</div></div>")[0].Runs;
        Assert.That(Places(""), Is.EqualTo(Places(";background:red")));
        Assert.That(TextLayout.OverflowRight(Layout("<div style='display:flex'><div style='flex:none;width:300pt'>A</div></div>")), Is.EqualTo(320).Within(0.01));
        Assert.That(TextLayout.OverflowRight(Layout("<div style='display:flex'><div style='width:200pt'>A</div></div>")), Is.LessThanOrEqualTo(280.01));
        Assert.That(TextLayout.OverflowRight(Layout("<div style='overflow:hidden'><div style='display:flex'><div style='flex:none;width:300pt'>A</div></div></div>")),
            Is.LessThanOrEqualTo(280.01));
    }

    // A block table with a part that keeps its table display needs anonymous table boxes.
    [TestCase("<table style='display:block'><tbody><tr><td>A</td></tr></tbody></table>", "FPDF1201")]
    [TestCase("<table><tbody><tr><td style='display:flex'>A</td></tr></tbody></table>", "FPDF1201")]
    [TestCase("<table><tbody><tr><td><p style='display:flex'>A</p></td></tr></tbody></table>", "FPDF1201")]
    [TestCase("<p style='column-count:2'>A<span style='display:block'>B</span></p>", "FPDF1101")]
    [TestCase("<style>p::first-letter{color:red}</style><p>A<span style='display:block'>B</span></p>", "FPDF1101")]
    [TestCase("<pre style='font-size:10pt'>A<span style='display:block'>B</span></pre>", "FPDF1101")]
    public void WhatIsNotLaidOutIsRefused(string html, string code) => Reject(html, code);
}
